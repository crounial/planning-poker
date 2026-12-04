import AxeBuilder from '@axe-core/playwright';
import { Page, expect, test } from '@playwright/test';
import {
  fakeGitHub,
  keepOffline,
  newMember,
  newPerson,
  shot,
  signIn,
  type Scheme,
  createRoom,
  joinRoom,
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

const flip = (page: Page) => page.getByRole('button', { name: 'Flip cards' });
const announcement = (page: Page) => page.locator('[role="status"][aria-live="polite"]');
const activity = (page: Page) => page.locator('.activity');
const you = (page: Page) => page.locator('p.you');

test.beforeEach(async ({ request }) => {
  await fakeGitHub(request, 'reset');
});

test('a player takes over as facilitator with the keyboard, and the other browser switches without a reload', async ({
  browser,
}) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);
  try {
    const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
    await joinRoom(grace.page, code, 'Grace');
    await expect(flip(ada.page)).toBeVisible();
    await expect(flip(grace.page)).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Take over as facilitator' })).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Make facilitator Grace' })).toBeVisible();

    // Keyboard only: Tab to the button, Enter.
    const takeOver = grace.page.getByRole('button', { name: 'Take over as facilitator' });
    await takeOver.focus();
    await expect(takeOver).toBeFocused();
    await grace.page.keyboard.press('Enter');

    await expect(you(grace.page)).toContainText('Facilitator');
    await expect(flip(grace.page)).toBeVisible();
    await expect(announcement(grace.page)).toHaveText('You are now the facilitator');
    // Focus lands on the new facilitator's own row, not on a button that has just disappeared.
    await expect(grace.page.locator('li[data-participant]:focus')).toContainText('Grace');

    // The other browser, no reload: Ada lost the facilitator controls and gained the take-over one.
    await expect(you(ada.page)).toContainText('Voter');
    await expect(flip(ada.page)).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Take over as facilitator' })).toBeVisible();
    await expect(announcement(ada.page)).toHaveText('Grace is now the facilitator');
    await expect(activity(ada.page)).toContainText('Grace took over from Ada');
    await expect(activity(grace.page)).toContainText('Grace took over from Ada');
    await expect(activity(grace.page)).toContainText('Ada created the room as the facilitator');

    // A reload keeps it: the server, not the page, knows who the facilitator is.
    await ada.page.reload();
    await expect(you(ada.page)).toContainText('Voter');
    await expect(flip(ada.page)).toHaveCount(0);
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('the facilitator hands the role to another player, who gets the controls at once', async ({
  browser,
}) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);
  try {
    const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
    await joinRoom(grace.page, code, 'Grace');

    await ada.page.getByRole('button', { name: 'Make facilitator Grace' }).click();

    await expect(you(ada.page)).toContainText('Voter');
    await expect(flip(ada.page)).toHaveCount(0);
    await expect(flip(grace.page)).toBeVisible();
    await expect(you(grace.page)).toContainText('Facilitator');
    await expect(announcement(grace.page)).toHaveText('Ada made you the facilitator');
    await expect(activity(ada.page)).toContainText('Ada made Grace the facilitator');
    await expect(activity(grace.page)).toContainText('Ada made Grace the facilitator');
    await expect(grace.page.locator('.participants li', { hasText: 'Ada' })).toBeVisible();
    await expect(grace.page.getByRole('button', { name: 'Make facilitator Ada' })).toBeVisible();
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('when the facilitator is offline the others are told, and one of them can take over', async ({
  browser,
}) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);
  try {
    const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
    await joinRoom(grace.page, code, 'Grace');
    await expect(grace.page.locator('.facilitator-offline')).toHaveCount(0);

    await ada.context.close();

    await expect(grace.page.locator('.facilitator-offline')).toHaveText('Ada is offline.');
    const takeOver = grace.page.getByRole('button', {
      name: 'Facilitator is offline. Take over',
    });
    await expect(takeOver).toBeVisible();
    await takeOver.click();
    await expect(you(grace.page)).toContainText('Facilitator');
    await expect(flip(grace.page)).toBeVisible();
    await expect(grace.page.locator('.facilitator-offline')).toHaveCount(0);
  } finally {
    await grace.context.close();
  }
});

test('someone who is removed from the organization loses the room and the open connection', async ({
  browser,
  request,
}) => {
  const ada = await newPerson(browser);
  const remy = await newMember(browser);
  try {
    const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
    await signIn(remy.page, 'Remy', `/r/${code}`);
    await remy.page.getByRole('button', { name: 'Join room' }).click();
    await expect(you(remy.page)).toContainText('Remy');
    await expect(ada.page.locator('.participants')).toContainText('Remy');

    await fakeGitHub(request, 'remove-member', 'remy');

    await expect(remy.page).toHaveURL(/\/access-denied\?reason=not-member/, { timeout: 20_000 });
    // Back in the room, Ada sees Remy offline, and Remy cannot get back in.
    await expect(ada.page.locator('.participants li', { hasText: 'Remy' })).toHaveClass(
      /player-offline/,
    );
    // The refusal ended the session itself, so the room answers 401 now (a signed-in non-member would get 403).
    const again = await remy.page.request.get(`/api/rooms/${code}`);
    expect(again.status()).toBe(401);
  } finally {
    await ada.context.close();
    await remy.context.close();
  }
});

test('the swap states pass the automated WCAG 2.2 AA checks in both themes, and nothing leaves the machine', async ({
  browser,
}) => {
  for (const scheme of ['light', 'dark'] as const satisfies readonly Scheme[]) {
    const ada = await newPerson(browser, scheme);
    const grace = await newPerson(browser, scheme);
    const requested = new Set<string>();
    for (const person of [ada, grace]) {
      person.page.on('request', (request) => requested.add(new URL(request.url()).hostname));
    }
    try {
      const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
      await joinRoom(grace.page, code, 'Grace');
      await expect(ada.page.getByRole('button', { name: 'Make facilitator Grace' })).toBeVisible();
      await audit(ada.page, `facilitator with assign controls (${scheme})`);
      await expect(
        grace.page.getByRole('button', { name: 'Take over as facilitator' }),
      ).toBeVisible();
      await audit(grace.page, `player with take-over control (${scheme})`);

      await grace.page.getByRole('button', { name: 'Take over as facilitator' }).click();
      await expect(activity(grace.page)).toContainText('Grace took over from Ada');
      await expect(
        ada.page.getByRole('button', { name: 'Take over as facilitator' }),
      ).toBeVisible();
      await audit(grace.page, `new facilitator with the activity list (${scheme})`);
      await audit(ada.page, `former facilitator (${scheme})`);
      await shot(grace.page, `facilitator-swap-${scheme}`);
      await shot(ada.page, `facilitator-swap-former-${scheme}`);
    } finally {
      await ada.context.close();
      await grace.context.close();
    }
    // Guard: the pages only ever asked localhost (the API, through the dev server) or the avatar host, which
    // the helpers answer with a made-up picture.
    expect(
      [...requested].filter(
        (host) => !['localhost', '127.0.0.1', 'avatars.githubusercontent.com'].includes(host),
      ),
    ).toEqual([]);
  }
});

test('the offline guard refuses requests to any other host and fails the test that made them', async ({
  browser,
}) => {
  const context = await browser.newContext();
  const refused: string[] = [];
  await keepOffline(context, 'picture', (url) => refused.push(url));
  const page = await context.newPage();
  try {
    await page.goto('http://localhost:4200/login');
    const outcome = await page.evaluate(() =>
      fetch('https://example.com/ping').then(
        () => 'reached',
        () => 'refused',
      ),
    );
    expect(outcome).toBe('refused');
    expect(refused).toEqual(['https://example.com/ping']);
  } finally {
    await context.close();
  }
});
