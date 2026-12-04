import AxeBuilder from '@axe-core/playwright';
import { Page, expect, test } from '@playwright/test';
import {
  expectFakeGitHubApi,
  fakeGitHub,
  fakeGitHubState,
  newMember,
  shot,
  signInAs,
  type Scheme,
} from './support';

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

async function audit(page: Page, where: string): Promise<void> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  expect(
    results.violations.map((violation) => ({
      where,
      rule: violation.id,
      targets: violation.nodes.map((node) => node.target.join(' ')),
    })),
  ).toEqual([]);
}

const chip = (page: Page) => page.locator('app-account-chip');

test.beforeEach(async ({ request }) => {
  await expectFakeGitHubApi(request);
  await fakeGitHub(request, 'reset');
});

test('a member signs in through GitHub, comes back to the page they wanted and stays signed in', async ({
  browser,
}) => {
  const { context, page } = await newMember(browser);
  try {
    await signInAs(page, 'ada', '/r/ZZZZZZ');

    await expect(page).toHaveURL('/r/ZZZZZZ');
    await expect(chip(page).locator('.who-name')).toHaveText('Ada Lovelace');
    await expect(chip(page).locator('img.avatar-photo')).toBeVisible();
    expect(
      await chip(page)
        .locator('img')
        .evaluate((img: HTMLImageElement) => img.naturalWidth),
    ).toBeGreaterThan(0);
    await page.reload();
    await expect(chip(page).locator('.who-name')).toHaveText('Ada Lovelace');

    // Spike: GitHub is told the browser-facing callback (the dev server's port, through the proxy), and the
    // authorize request carries PKCE.
    const state = await fakeGitHubState(page.request);
    expect(state.lastRedirectUri).toBe('http://localhost:4200/api/auth/github/callback');
    expect(state.lastAuthorizeQuery?.['code_challenge_method']).toBe('S256');
    expect(state.lastAuthorizeQuery?.['code_challenge']).toHaveLength(43);
    // The user's GitHub token was used once and revoked, and nothing the page can read holds a token.
    expect(state.revokedUserTokens).toBe(1);
    const readable = await page.evaluate(() => ({
      cookie: document.cookie,
      local: JSON.stringify({ ...localStorage }),
      session: JSON.stringify({ ...sessionStorage }),
    }));
    expect(JSON.stringify(readable)).not.toMatch(/ghu_|ghs_|pp_session/);
  } finally {
    await context.close();
  }
});

test('an organization admin without a profile name shows their login', async ({ browser }) => {
  const { context, page } = await newMember(browser);
  try {
    await signInAs(page, 'amy');

    await expect(chip(page).locator('.who-name')).toHaveText('amy');
  } finally {
    await context.close();
  }
});

test('signing out ends the session for good', async ({ browser }) => {
  const { context, page } = await newMember(browser);
  try {
    await signInAs(page, 'ada');
    await expect(chip(page)).toBeVisible();

    await chip(page).getByRole('button', { name: 'Sign out' }).click();

    await expect(chip(page)).toBeHidden();
    await expect(page.getByRole('link', { name: 'Sign in', exact: true })).toBeVisible();
    await page.reload();
    await expect(page.getByRole('link', { name: 'Sign in', exact: true })).toBeVisible();
    expect((await page.request.get('/api/auth/me')).status()).toBe(200);
    expect(
      ((await (await page.request.get('/api/auth/me')).json()) as { signedIn: boolean }).signedIn,
    ).toBe(false);
  } finally {
    await context.close();
  }
});

test('someone outside the organization sees the 403 page and gets no session', async ({
  browser,
  request,
}) => {
  const { context, page } = await newMember(browser);
  try {
    await signInAs(page, 'nora');

    await expect(page).toHaveURL(/\/access-denied\?reason=not-member&login=nora$/);
    await expect(
      page.getByRole('heading', { level: 1, name: 'You are not a member of fake-org' }),
    ).toBeVisible();
    await expect(page.getByText('You signed in as nora.')).toBeVisible();
    await expect(chip(page)).toBeHidden();
    await page.goto('/');
    await expect(page.getByRole('link', { name: 'Sign in', exact: true })).toBeVisible();

    // The server itself answers 403 for this route (the dev server on 4200 serves the same page with 200).
    const direct = await request.get('http://localhost:5080/access-denied?reason=not-member');
    expect(direct.status()).toBe(403);
  } finally {
    await context.close();
  }
});

for (const [login, heading] of [
  ['pat', 'Your invitation is still pending'],
  ['bill', 'Billing managers cannot use this app'],
  ['blake', 'fake-org did not allow this sign-in'],
] as const) {
  test(`${login} is refused with the right explanation`, async ({ browser }) => {
    const { context, page } = await newMember(browser);
    try {
      await signInAs(page, login);

      await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
      await expect(chip(page)).toBeHidden();
    } finally {
      await context.close();
    }
  });
}

test('pressing Cancel at GitHub ends at a "cancelled" page without a session', async ({
  browser,
}) => {
  const { context, page } = await newMember(browser);
  try {
    await signInAs(page, '__cancel');

    await expect(page.getByRole('heading', { level: 1, name: 'Sign-in cancelled' })).toBeVisible();
    await expect(chip(page)).toBeHidden();
  } finally {
    await context.close();
  }
});

test('"Sign in with a different account" shows the account picker', async ({ browser }) => {
  const { context, page } = await newMember(browser);
  try {
    await signInAs(page, 'nora');
    await page.getByRole('link', { name: 'Sign in with a different account' }).click();

    await expect(page.getByRole('heading', { name: 'Choose an account' })).toBeVisible();
    expect((await fakeGitHubState(page.request)).lastAuthorizeQuery?.['prompt']).toBe(
      'select_account',
    );
    await page.getByRole('link', { name: 'ada', exact: true }).click();

    await expect(page).toHaveURL('/');
    await expect(chip(page).locator('.who-name')).toHaveText('Ada Lovelace');
  } finally {
    await context.close();
  }
});

test('a return address that points off-site is ignored', async ({ browser }) => {
  const { context, page } = await newMember(browser);
  try {
    await fakeGitHub(page.request, 'next-user', 'ada');
    await page.goto('/api/auth/github/login?returnUrl=https%3A%2F%2Fevil.example%2Fphish');

    await expect(page).toHaveURL('/');
    await expect(chip(page).locator('.who-name')).toHaveText('Ada Lovelace');
  } finally {
    await context.close();
  }
});

test('a member who is removed from the organization loses access within a re-check', async ({
  browser,
  request,
}) => {
  const { context, page } = await newMember(browser);
  try {
    await signInAs(page, 'remy');
    await expect(chip(page)).toBeVisible();

    await fakeGitHub(request, 'remove-member', 'remy');

    // The API re-checks every 2 seconds in this setup. Once it has, loading the app shows the 403 page.
    await expect(async () => {
      await page.reload();
      await expect(page).toHaveURL(/\/access-denied\?reason=not-member/, { timeout: 2_000 });
    }).toPass({ timeout: 25_000 });
    await expect(
      page.getByRole('heading', { level: 1, name: 'You are not a member of fake-org' }),
    ).toBeVisible();
    await expect(chip(page)).toBeHidden();

    // Signing in again does not work either.
    await signInAs(page, 'remy');
    await expect(page).toHaveURL(/\/access-denied\?reason=not-member&login=remy$/);
  } finally {
    await context.close();
  }
});

test("the letter avatar shows when GitHub's picture cannot be loaded", async ({ browser }) => {
  const { context, page } = await newMember(browser, 'light', 'broken');
  try {
    await signInAs(page, 'ada');

    await expect(chip(page).locator('.who-name')).toHaveText('Ada Lovelace');
    await expect(chip(page).locator('img')).toHaveCount(0);
    await expect(chip(page).locator('app-avatar')).toContainText('A');
  } finally {
    await context.close();
  }
});

for (const scheme of ['light', 'dark'] as const satisfies readonly Scheme[]) {
  test(`the sign-in screens pass the automated WCAG 2.2 AA checks in the ${scheme} theme`, async ({
    browser,
  }) => {
    const { context, page } = await newMember(browser, scheme);
    try {
      await page.goto('/login');
      await expect(page.getByRole('link', { name: 'Sign in with GitHub' })).toBeVisible();
      await audit(page, 'login');
      await shot(page, `signin-login-${scheme}`);

      for (const [login, name] of [
        ['nora', 'not-member'],
        ['pat', 'pending'],
        ['bill', 'billing-manager'],
        ['blake', 'blocked'],
      ] as const) {
        await signInAs(page, login);
        await expect(page).toHaveURL(new RegExp(`reason=${name}`));
        await audit(page, `access denied: ${name}`);
        if (name === 'not-member') {
          await shot(page, `signin-access-denied-${scheme}`);
        }
      }

      await signInAs(page, 'ada');
      await expect(chip(page)).toBeVisible();
      await audit(page, 'landing, signed in');
      await shot(page, `signin-signed-in-${scheme}`);
      await page.goto('/login');
      await expect(page.getByText('You are signed in as Ada Lovelace.')).toBeVisible();
      await audit(page, 'login, already signed in');
    } finally {
      await context.close();
    }
  });
}
