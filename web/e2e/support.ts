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
  return { context, page: await context.newPage() };
}

/** Hides the one-time token panel so no token ends up in a screenshot. */
export async function dismissToken(page: Page): Promise<void> {
  const dismiss = page.getByRole('button', { name: 'Dismiss' });
  if (await dismiss.isVisible()) {
    await dismiss.click();
    await expect(page.getByText('Save your access token')).toBeHidden();
  }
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

export async function createRoom(page: Page, room: string, name: string): Promise<string> {
  await page.goto('/');
  const create = page.locator('app-create-room-form');
  await create.getByLabel('Room name').fill(room);
  await create.getByLabel('Your name').fill(name);
  await create.getByRole('button', { name: 'Create room' }).click();
  await expect(page.getByRole('heading', { level: 1, name: room })).toBeVisible();
  return (await page.locator('.code-large').innerText()).trim();
}

export async function joinRoom(page: Page, code: string, name: string): Promise<void> {
  await page.goto(`/r/${code}`);
  await page.getByLabel('Your name').fill(name);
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

/** Steers the fake GitHub: `reset`, `next-user?login=`, `remove-member?login=` (all POST). */
export async function fakeGitHub(
  request: APIRequestContext,
  action: 'reset' | 'next-user' | 'remove-member',
  login?: string,
): Promise<void> {
  const query = login ? `?login=${encodeURIComponent(login)}` : '';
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
 * Nothing leaves the machine: requests to any host other than localhost / 127.0.0.1 are refused, except GitHub's
 * avatar host, which gets a made-up picture (the app is allowed to show avatars from there).
 */
export async function keepOffline(
  context: BrowserContext,
  avatars: 'picture' | 'broken' = 'picture',
) {
  await context.route(
    (url) => !['localhost', '127.0.0.1'].includes(url.hostname),
    (route) => {
      if (new URL(route.request().url()).hostname === 'avatars.githubusercontent.com') {
        return avatars === 'picture'
          ? route.fulfill({ contentType: 'image/svg+xml', body: AVATAR_SVG })
          : route.abort();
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
export async function signInAs(page: Page, login: string, returnUrl = '/'): Promise<void> {
  await fakeGitHub(page.request, 'next-user', login);
  await page.goto(`/login?returnUrl=${encodeURIComponent(returnUrl)}`);
  await page.getByRole('link', { name: 'Sign in with GitHub' }).click();
}
