import AxeBuilder from '@axe-core/playwright';
import { Browser, BrowserContext, Page, expect, test } from '@playwright/test';
import { card, createRoom, dismissToken, joinRoom, newPerson, shot, type Scheme } from './support';

const desktop = { width: 1280, height: 900 };
const phone = { width: 390, height: 844 };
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

async function addStories(context: BrowserContext, code: string, titles: string[]): Promise<void> {
  for (const title of titles) {
    const response = await context.request.post(`/api/rooms/${code}/stories`, { data: { title } });
    expect(response.ok(), `adding ${title}`).toBe(true);
  }
}

const tab = (page: Page, name: string) => page.getByRole('tab', { name: new RegExp(`^${name}`) });
const deckCards = (page: Page) =>
  page.getByRole('group', { name: 'Your card' }).getByRole('button');

test('the deck, the controls and the delete confirmation work from the keyboard and keep focus', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    const page = ada.page;
    const code = await createRoom(page, 'Keys', 'Ada');
    await dismissToken(page);
    await addStories(ada.context, code, ['Second story']);
    await expect(page.locator('.story-row')).toHaveCount(2);

    // Arrow keys walk the deck (wrapping); every card is also still a tab stop.
    const cards = deckCards(page);
    const count = await cards.count();
    expect(count).toBeGreaterThan(3);
    await cards.first().focus();
    await page.keyboard.press('ArrowRight');
    await expect(cards.nth(1)).toBeFocused();
    await page.keyboard.press('End');
    await expect(cards.nth(count - 1)).toBeFocused();
    await page.keyboard.press('ArrowRight');
    await expect(cards.first()).toBeFocused();
    await page.keyboard.press('ArrowLeft');
    await expect(cards.nth(count - 1)).toBeFocused();
    await page.keyboard.press('Home');
    await page.keyboard.press('ArrowDown');
    await expect(cards.nth(1)).toBeFocused();
    await expect(page.locator('.deck button[aria-pressed="true"]')).toHaveCount(0);

    // Enter picks a card and focus stays on it while the vote is saved.
    await page.keyboard.press('Enter');
    await expect(cards.nth(1)).toHaveAttribute('aria-pressed', 'true');
    await expect(cards.nth(1)).toBeFocused();
    await audit(page, 'board after a keyboard vote');

    // Flip with the keyboard: the button turns into Re-vote, and focus stays in the button grid.
    await page.getByRole('button', { name: 'Flip cards' }).focus();
    await page.keyboard.press('Enter');
    await expect(page.getByRole('button', { name: 'Re-vote' })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page.getByRole('button', { name: 'Flip cards' })).toBeVisible();

    // Clear votes disables itself; focus moves to a button that is still available, not to the page.
    await cards.nth(1).focus();
    await page.keyboard.press('Enter');
    await expect(cards.nth(1)).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByRole('button', { name: 'Clear votes' })).toBeEnabled();
    await page.getByRole('button', { name: 'Clear votes' }).focus();
    await page.keyboard.press('Enter');
    await expect(page.getByRole('button', { name: 'Clear votes' })).toBeDisabled();
    await expect
      .poll(() => page.evaluate(() => document.activeElement?.closest('.action-grid') !== null))
      .toBe(true);

    // Escape backs out of the delete confirmation and puts focus back on Delete.
    await page.locator('.story-row-main', { hasText: 'Second story' }).click();
    const del = page.getByRole('button', { name: 'Delete', exact: true });
    // The button is briefly off while the vote count of the cleared round catches up, so retry the focus.
    await expect(async () => {
      await del.focus();
      await expect(del).toBeFocused({ timeout: 500 });
    }).toPass();
    await page.keyboard.press('Enter');
    const confirm = page.getByRole('group', { name: 'Delete Second story?' });
    await expect(confirm.getByRole('button', { name: 'Delete story' })).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(confirm).toBeHidden();
    await expect(del).toBeFocused();
    await expect(page.locator('.story-row')).toHaveCount(2);

    // Confirming from the keyboard leaves focus in the list rather than on a vanished button.
    await page.keyboard.press('Enter');
    await expect(confirm.getByRole('button', { name: 'Delete story' })).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page.locator('.story-row')).toHaveCount(1);
    await expect
      .poll(() => page.evaluate(() => document.activeElement?.closest('app-story-list') !== null))
      .toBe(true);
  } finally {
    await ada.context.close();
  }
});

test('empty states say what to do, and a page that fails to load can be retried', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const page = ada.page;
    const code = await createRoom(page, 'Quiet', 'Ada');
    await dismissToken(page);
    await joinRoom(grace.page, code, 'Grace');
    await dismissToken(grace.page);

    // Skip the only story: nothing is being estimated and nothing is left.
    await page.getByRole('button', { name: 'Skip story' }).click();
    await expect(
      page.getByText('Add one with + New, or pick one in the list below.'),
    ).toBeVisible();
    await expect(page.getByText('Nothing left to estimate. Add a story with + New.')).toBeVisible();
    await expect(grace.page.getByText('The facilitator will open one.')).toBeVisible();
    await expect(grace.page.getByText('Nothing left to estimate.')).toBeVisible();
    await expect(grace.page.getByText('Add a story')).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Flip cards' })).toBeDisabled();
    await audit(page, 'facilitator with nothing to estimate');
    await audit(grace.page, 'voter with nothing to estimate');

    // The Completed tab fails once (the network says no), shows why, and Try again loads it.
    let failures = 1;
    await page.route('**/api/rooms/*/stories?*tab=completed*', async (route) => {
      if (failures-- > 0) {
        await route.fulfill({
          status: 500,
          contentType: 'application/problem+json',
          body: JSON.stringify({ title: 'The stories could not be loaded.' }),
        });
      } else {
        await route.continue();
      }
    });
    await tab(page, 'Completed').click();
    await expect(page.getByRole('alert')).toContainText('could not be loaded');
    await audit(page, 'page load error');
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(page.getByRole('alert')).toHaveCount(0);
    await expect(page.locator('.story-row .story-title')).toHaveText(['Story 1']);
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

/** A room with enough going on to be worth a picture: three people, a backlog, votes coming in. */
async function richRoom(
  browser: Browser,
  scheme: Scheme,
  viewport: { width: number; height: number },
) {
  const ada = await newPerson(browser, scheme, viewport);
  const grace = await newPerson(browser, scheme, desktop);
  const linus = await newPerson(browser, scheme, desktop);
  const code = await createRoom(ada.page, 'Sprint 42 planning', 'Ada');
  await dismissToken(ada.page);
  await joinRoom(grace.page, code, 'Grace');
  await dismissToken(grace.page);
  await joinRoom(linus.page, code, 'Linus');
  await dismissToken(linus.page);
  await addStories(ada.context, code, [
    'Checkout flow redesign',
    'Rate limiting on the public API',
    'Dark mode for the dashboard',
    'Migrate the nightly export job',
  ]);
  await expect(ada.page.locator('.story-row')).toHaveCount(5);
  await card(grace.page, '8').click();
  await card(linus.page, '5').click();
  await expect(
    ada.page.locator('.participants li', { hasText: 'Linus' }).locator('.player-state'),
  ).toHaveText(/^Voted · \d+s$/);
  return { ada, grace, linus };
}

for (const scheme of ['light', 'dark'] as const satisfies readonly Scheme[]) {
  for (const [label, viewport] of [
    ['desktop', desktop],
    ['mobile', phone],
  ] as const) {
    test(`${scheme} ${label}: the whole room page, mid-vote and revealed`, async ({ browser }) => {
      const { ada, grace, linus } = await richRoom(browser, scheme, viewport);
      try {
        const page = ada.page;
        await audit(page, `${label} room mid-vote`);
        await shot(page, `redesign4-${scheme}-${label}-1-voting`);

        await card(page, '5').click();
        await page.getByRole('button', { name: 'Flip cards' }).click();
        await expect(page.locator('.vote-card')).toHaveCount(3);
        await audit(page, `${label} room revealed`);
        await shot(page, `redesign4-${scheme}-${label}-2-revealed`);
      } finally {
        await ada.context.close();
        await grace.context.close();
        await linus.context.close();
      }
    });
  }
}
