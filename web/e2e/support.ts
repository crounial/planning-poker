import { APIRequestContext, Browser, BrowserContext, Page, expect } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';

const shotsDir = process.env['E2E_SHOTS_DIR'];

export type Scheme = 'light' | 'dark';

export async function shot(page: Page, name: string, fullPage = true): Promise<void> {
  if (shotsDir) {
    mkdirSync(shotsDir, { recursive: true });
    await page.screenshot({ path: join(shotsDir, `${name}.png`), fullPage });
  }
}

export async function newPerson(
  browser: Browser,
  colorScheme: Scheme = 'light',
  viewport?: { width: number; height: number },
): Promise<{ context: BrowserContext; page: Page }> {
  const context = await browser.newContext({ colorScheme, ...(viewport ? { viewport } : {}) });
  await keepOffline(context);
  return { context, page: await context.newPage() };
}

/** Makes an API call the way the app's own code does: with the session cookie and the anti-forgery header. */
export async function apiSend(
  context: BrowserContext,
  method: 'POST' | 'PUT' | 'PATCH' | 'DELETE',
  path: string,
  data?: unknown,
) {
  const cookies = await context.cookies('http://localhost:4200');
  const xsrf = cookies.find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  return context.request.fetch(path, {
    method,
    headers: { 'X-XSRF-TOKEN': decodeURIComponent(xsrf) },
    ...(data === undefined ? {} : { data }),
  });
}

/** Opens the Settings dialog (the facilitator) or the History dialog (everyone else). */
export async function openSettings(page: Page): Promise<void> {
  await page.locator('.settings-button').click();
  await expect(page.getByRole('dialog')).toBeVisible();
}

/** Closes the dialog from its Done button. Page content behind an open dialog is inert, so close it first. */
export async function closeSettings(page: Page): Promise<void> {
  await page.getByRole('dialog').getByRole('button', { name: 'Done', exact: true }).click();
  await expect(page.getByRole('dialog')).toBeHidden();
}

export function card(page: Page, label: string) {
  return page
    .getByRole('group', { name: 'Your card' })
    .getByRole('button', { name: label, exact: true });
}

/** The GitHub login the fake gives a person called `name`: "Ada" is `ada`, "Grace Hopper" is `gracehopper`. */
export function loginFor(name: string): string {
  return name.toLowerCase().replace(/[^a-z0-9]/g, '');
}

/**
 * Signs `name` in through the real flow (login page, the fake GitHub, the callback) and ends on `returnUrl`.
 * The fake creates the account on the spot: login from the name, display name exactly as given.
 */
export async function signIn(page: Page, name: string, returnUrl = '/'): Promise<void> {
  // Already signed in (a test that uses a person twice): just go where they were headed.
  const me = (await (await page.request.get('/api/auth/me')).json()) as {
    signedIn: boolean;
    account: { login: string } | null;
  };
  if (me.signedIn && me.account?.login === loginFor(name)) {
    await page.goto(returnUrl);
    return;
  }
  await signInAs(page, loginFor(name), returnUrl, name);
  await page.waitForURL((url) => url.pathname + url.search === returnUrl);
}

export async function createRoom(page: Page, room: string, name: string): Promise<string> {
  await signIn(page, name);
  const create = page.locator('app-create-room-form');
  await create.getByLabel('Room name').fill(room);
  await create.getByRole('button', { name: 'Create room' }).click();
  await expect(page.getByRole('heading', { level: 1, name: room })).toBeVisible();
  return (await page.locator('.code-large').innerText()).trim();
}

/** Adds a typed-in story: "+ New", the Text only tab, the title (and description), Add story. */
export async function addTextStory(page: Page, title: string, description?: string): Promise<void> {
  await page.getByRole('button', { name: '+ New' }).click();
  await page.getByRole('tab', { name: 'Text only' }).click();
  await page.getByLabel('Title', { exact: true }).fill(title);
  if (description !== undefined) {
    await page.getByLabel('Description (optional)').fill(description);
  }
  await page.getByRole('button', { name: 'Add story' }).click();
  await expect(page.getByRole('dialog')).toBeHidden();
}

export async function joinRoom(page: Page, code: string, name: string): Promise<void> {
  await signIn(page, name, `/r/${code}`);
  await page.getByRole('button', { name: 'Join room' }).click();
  await expect(page.getByText(`You are ${name} (Voter)`)).toBeVisible();
}

/** WCAG 2 relative luminance and contrast ratio for #rrggbb colours. */
export function contrast(foreground: string, background: string): number {
  const luminance = (hex: string): number => {
    const value = hex.replace('#', '');
    const [r, g, b] = [0, 2, 4].map((i) => {
      const channel = parseInt(value.slice(i, i + 2), 16) / 255;
      return channel <= 0.03928 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
    });
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  };
  const [lighter, darker] = [luminance(foreground), luminance(background)].sort((a, b) => b - a);
  return (lighter + 0.05) / (darker + 0.05);
}

// --- GitHub sign-in against the fake GitHub (e2e/fake-github/server.mjs) ------------------------------------

export const FAKE_GITHUB = 'http://127.0.0.1:5090';

/** Steers the fake GitHub: `reset`, `next-user?login=&name=`, `remove-member?login=` (all POST). */
export async function fakeGitHub(
  request: APIRequestContext,
  action: 'reset' | 'next-user' | 'remove-member',
  login?: string,
  name?: string,
): Promise<void> {
  const query = login
    ? `?login=${encodeURIComponent(login)}${name ? `&name=${encodeURIComponent(name)}` : ''}`
    : '';
  const response = await request.post(`${FAKE_GITHUB}/__control/${action}${query}`);
  expect(response.ok()).toBe(true);
}

export interface FakeGitHubState {
  lastRedirectUri: string | null;
  lastAuthorizeQuery: Record<string, string> | null;
  revokedUserTokens: number;
  calls: string[];
}

export async function fakeGitHubState(request: APIRequestContext): Promise<FakeGitHubState> {
  const response = await request.get(`${FAKE_GITHUB}/__control/state`);
  return (await response.json()) as FakeGitHubState;
}

/** A picture to stand in for the real avatar host, so no test ever reaches the internet for one. */
const AVATAR_SVG =
  '<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64"><rect width="64" height="64" fill="#2f9e6e"/><circle cx="32" cy="26" r="11" fill="#fff"/><rect x="14" y="42" width="36" height="22" rx="11" fill="#fff"/></svg>';

/**
 * Nothing leaves the machine: requests to any host other than localhost / 127.0.0.1 are refused (and fail the test),
 * except GitHub's avatar host, which gets a made-up picture (the app is allowed to show avatars from there).
 */
export async function keepOffline(
  context: BrowserContext,
  avatars: 'picture' | 'broken' = 'picture',
  onRefused?: (url: string) => void,
) {
  await context.route(
    (url) => !['localhost', '127.0.0.1'].includes(url.hostname),
    (route) => {
      const url = route.request().url();
      if (new URL(url).hostname === 'avatars.githubusercontent.com') {
        return avatars === 'picture'
          ? route.fulfill({ contentType: 'image/svg+xml', body: AVATAR_SVG })
          : route.abort();
      }
      // The guard: a page that reaches for any other host fails the test that opened it (unless the test is
      // the one checking the guard, which passes its own `onRefused`).
      if (onRefused) {
        onRefused(url);
      } else {
        expect.soft(url, 'a request left for a non-local host').toBe('local only');
      }
      return route.abort();
    },
  );
}

/** A browser that can only talk to the local app and the fake GitHub. */
export async function newMember(
  browser: Browser,
  colorScheme: Scheme = 'light',
  avatars: 'picture' | 'broken' = 'picture',
): Promise<{ context: BrowserContext; page: Page }> {
  const person = await newPerson(browser, colorScheme);
  await keepOffline(person.context, avatars);
  return person;
}

/** Fails clearly when the API on :5080 is not the one Playwright starts (it must be using the fake GitHub). */
export async function expectFakeGitHubApi(request: APIRequestContext): Promise<void> {
  const response = await request.get('http://localhost:5080/api/auth/me');
  const me = (await response.json()) as { enabled: boolean; organization: string | null };
  expect(
    me.enabled && me.organization === 'fake-org',
    'The API on :5080 is not using the fake GitHub (organization fake-org). Stop it and let Playwright start the API, or start yours with the GitHub__* settings from playwright.config.ts.',
  ).toBe(true);
}

/** Goes through the real sign-in: the login page, the fake GitHub, the callback, back to the app. */
export async function signInAs(
  page: Page,
  login: string,
  returnUrl = '/',
  name?: string,
): Promise<void> {
  await fakeGitHub(page.request, 'next-user', login, name);
  await page.goto(`/login?returnUrl=${encodeURIComponent(returnUrl)}`);
  await page.getByRole('link', { name: 'Sign in with GitHub' }).click();
}

// --- GitHub issues against the fake GitHub -----------------------------------------------------------------

export interface FakeIssueSpec {
  repo: string;
  number: number;
  title?: string;
  state?: 'open' | 'closed';
  pullRequest?: boolean;
  bodyHtml?: string;
  owner?: string;
  mode?: 'normal' | 'notfound' | 'gone' | 'ratelimited';
}

export interface FakeIssueRequest {
  path: string;
  accept: string;
  apiVersion: string | null;
  userAgent: string | null;
  ifNoneMatch: string | null;
  authorized: boolean;
}

/** Adds or replaces an issue on the fake GitHub. (`fakeGitHub(request, 'reset')` restores the fixtures.) */
export async function fakeIssue(request: APIRequestContext, spec: FakeIssueSpec): Promise<void> {
  const response = await request.post(`${FAKE_GITHUB}/__control/issue`, { data: spec });
  expect(response.ok()).toBe(true);
}

/** Edits an issue like a person on GitHub would (new ETag), or switches its mode (`gone`, `notfound`, ...). */
export async function fakeIssueEdit(
  request: APIRequestContext,
  repo: string,
  number: number,
  changes: Partial<Omit<FakeIssueSpec, 'repo' | 'number' | 'owner'>>,
): Promise<void> {
  const response = await request.post(
    `${FAKE_GITHUB}/__control/issue-edit?repo=${repo}&number=${number}`,
    { data: changes },
  );
  expect(response.ok()).toBe(true);
}

export async function fakeIssueRequests(request: APIRequestContext): Promise<FakeIssueRequest[]> {
  const response = await request.get(`${FAKE_GITHUB}/__control/issue-requests`);
  return (await response.json()) as FakeIssueRequest[];
}

/** The URL people paste for a fixture issue of the organization the fake runs. */
export const issueUrl = (
  repo: string,
  number: number,
  kind: 'issues' | 'pull' = 'issues',
): string => `https://github.com/fake-org/${repo}/${kind}/${number}`;

/** "+ New", the GitHub issue tab, the link, Add story. Leaves the dialog for the caller to check. */
export async function addGitHubStory(page: Page, link: string): Promise<void> {
  await page.getByRole('button', { name: '+ New' }).click();
  await page.getByLabel('Issue or pull request link').fill(link);
  await page.getByRole('button', { name: 'Add story' }).click();
}
