import AxeBuilder from '@axe-core/playwright';
import { BrowserContext, Page, expect, test } from '@playwright/test';
import { card, createRoom, dismissToken, joinRoom, newPerson, shot, type Scheme } from './support';

const desktop = { width: 1280, height: 900 };
const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

interface Story {
  id: string;
  title: string;
}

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

/** Adds stories through the API, as the facilitator's browser would (it shares the session cookie). */
async function addStories(context: BrowserContext, code: string, titles: string[]): Promise<void> {
  for (const title of titles) {
    const response = await context.request.post(`/api/rooms/${code}/stories`, { data: { title } });
    expect(response.ok(), `adding ${title}`).toBe(true);
  }
}

async function allStories(context: BrowserContext, code: string): Promise<Story[]> {
  const found: Story[] = [];
  for (;;) {
    const response = await context.request.get(
      `/api/rooms/${code}/stories?tab=all&offset=${found.length}&limit=100`,
    );
    expect(response.ok()).toBe(true);
    const page = (await response.json()) as { items: Story[]; total: number };
    found.push(...page.items);
    if (page.items.length === 0 || found.length >= page.total) {
      return found;
    }
  }
}

const rows = (page: Page) => page.locator('.story-row');
const titles = (page: Page): Promise<string[]> =>
  page.locator('.story-row .story-title').allInnerTexts();
const tab = (page: Page, name: string) => page.getByRole('tab', { name: new RegExp(`^${name}`) });
const playerState = (page: Page, name: string) =>
  page.locator('.participants li', { hasText: name }).locator('.player-state');

for (const scheme of ['light', 'dark'] as const satisfies readonly Scheme[]) {
  test(`${scheme}: Clear votes wipes the hidden cards, and each vote shows how long it took`, async ({
    browser,
  }) => {
    const ada = await newPerson(browser, scheme, desktop);
    const grace = await newPerson(browser, scheme, desktop);
    try {
      const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
      await dismissToken(ada.page);
      await joinRoom(grace.page, code, 'Grace');
      await dismissToken(grace.page);
      const page = ada.page;
      const clear = page.getByRole('button', { name: 'Clear votes' });

      // The sidebar grid, in the mockup's order. Nothing to clear yet.
      await expect(page.locator('.action-grid button')).toHaveText([
        'Reset timer',
        'Flip cards',
        'Clear votes',
        'Skip story',
      ]);
      await expect(clear).toBeDisabled();
      await expect(grace.page.getByRole('button', { name: 'Clear votes' })).toHaveCount(0);

      // A vote shows the time it took, to everyone, and never the card.
      await card(grace.page, '8').click();
      await expect(playerState(page, 'Grace')).toHaveText(/^Voted · \d+s$/);
      await expect(playerState(grace.page, 'Grace')).toHaveText(/^Voted · \d+s$/);
      await expect(page.locator('.vote-card')).toHaveCount(0);
      await card(page, '5').click();
      await expect(playerState(page, 'Ada')).toHaveText(/^Voted · \d+s$/);
      await expect(clear).toBeEnabled();
      await expect(page.getByRole('button', { name: 'Flip cards' })).toBeEnabled();
      await audit(page, 'board with votes in');
      await shot(page, `redesign3-${scheme}-1-votes-with-latency`);

      // Clear votes wipes them in place: same story, everyone can vote again, the clock restarts.
      await clear.click();
      await expect(page.getByText('0 of 2 have voted')).toBeVisible();
      await expect(grace.page.getByText('0 of 2 have voted')).toBeVisible();
      await expect(playerState(page, 'Grace')).toHaveText('Waiting to vote');
      await expect(card(grace.page, '8')).toHaveAttribute('aria-pressed', 'false');
      await expect(clear).toBeDisabled();
      await expect(page.locator('.story-row.is-current')).toContainText('Story 1');
      await shot(page, `redesign3-${scheme}-2-after-clear-votes`);

      // The round works as usual afterwards; Clear is off once the cards are showing, Re-vote takes over.
      await card(grace.page, '8').click();
      await card(page, '5').click();
      await expect(playerState(page, 'Grace')).toHaveText(/^Voted · \d+s$/);
      await page.getByRole('button', { name: 'Flip cards' }).click();
      await expect(page.locator('.vote-card')).toHaveText(['5', '8']);
      await expect(playerState(page, 'Grace')).toHaveText(/^Voted · \d+s$/);
      await expect(page.getByRole('button', { name: 'Re-vote' })).toBeEnabled();
      await expect(clear).toBeDisabled();
      await expect(page.locator('.action-grid button')).toHaveText([
        'Reset timer',
        'Re-vote',
        'Clear votes',
        'Skip story',
      ]);
      await audit(page, 'board after the flip');
      await shot(page, `redesign3-${scheme}-3-flipped-with-revote`);

      // A re-vote still opens a new round and clears the times.
      await page.getByRole('button', { name: 'Re-vote' }).click();
      await expect(page.getByText('0 of 2 have voted')).toBeVisible();
      await expect(playerState(page, 'Grace')).toHaveText('Waiting to vote');
    } finally {
      await ada.context.close();
      await grace.context.close();
    }
  });
}

test('a story with no votes can be deleted after a confirmation, and one with votes cannot', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Cleanup', 'Ada');
    await dismissToken(ada.page);
    await joinRoom(grace.page, code, 'Grace');
    await dismissToken(grace.page);
    const page = ada.page;
    await addStories(ada.context, code, ['Typo story', 'Keeper', 'Third']);
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Typo story', 'Keeper', 'Third']);

    // Delete asks first, and Cancel backs out.
    await page.locator('.story-row-main', { hasText: 'Typo story' }).click();
    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    const confirm = page.getByRole('group', { name: 'Delete Typo story?' });
    await expect(confirm).toBeVisible();
    await expect(confirm.getByRole('button', { name: 'Delete story' })).toBeFocused();
    await confirm.getByRole('button', { name: 'Cancel' }).click();
    await expect(confirm).toBeHidden();
    await expect(page.getByRole('button', { name: 'Delete', exact: true })).toBeFocused();
    await expect(rows(page)).toHaveCount(4);

    // Confirming removes it for everyone and updates the counts.
    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    await page.getByRole('button', { name: 'Delete story' }).click();
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Keeper', 'Third']);
    await expect.poll(() => titles(grace.page)).toEqual(['Story 1', 'Keeper', 'Third']);
    await expect(tab(page, 'All')).toContainText('3');
    await expect(tab(grace.page, 'Active')).toContainText('3');
    await expect(grace.page.getByRole('button', { name: 'Delete', exact: true })).toHaveCount(0);

    // Once someone votes, the story on the board can no longer be deleted.
    await expect(page.getByRole('button', { name: 'Delete', exact: true })).toBeEnabled();
    await card(grace.page, '3').click();
    await expect(page.getByRole('button', { name: 'Delete', exact: true })).toBeDisabled();

    // Skip it (it is kept, with its vote) and it is still not deletable from Completed.
    await page.getByRole('button', { name: 'Skip story' }).click();
    await tab(page, 'Completed').click();
    await expect.poll(() => titles(page)).toEqual(['Story 1']);
    await page.locator('.story-row-main', { hasText: 'Story 1' }).click();
    await expect(page.getByRole('button', { name: 'Delete', exact: true })).toBeDisabled();
    await expect(page.getByText('has votes, so it can be skipped but not deleted')).toBeVisible();

    // Deleting the story on the board moves the board on.
    await tab(page, 'Active').click();
    await expect(page.locator('.story-row.is-current')).toContainText('Keeper');
    await page.getByRole('button', { name: 'Delete', exact: true }).click();
    await page.getByRole('button', { name: 'Delete story' }).click();
    await expect(page.locator('.story-row.is-current')).toContainText('Third');
    await expect(grace.page.locator('.story-row.is-current')).toContainText('Third');
    await audit(page, 'stories panel after deleting');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

for (const scheme of ['light', 'dark'] as const satisfies readonly Scheme[]) {
  test(`${scheme}: Completed and All load a page at a time and fetch more as the list scrolls`, async ({
    browser,
  }) => {
    const ada = await newPerson(browser, scheme, desktop);
    const grace = await newPerson(browser, scheme, desktop);
    try {
      const code = await createRoom(ada.page, 'Big backlog', 'Ada');
      await dismissToken(ada.page);
      await joinRoom(grace.page, code, 'Grace');
      await dismissToken(grace.page);
      const page = ada.page;

      // 70 stories to skip, plus 3 still to do (and Story 1 on the board).
      await addStories(
        ada.context,
        code,
        Array.from({ length: 73 }, (_, i) => `Story ${i + 2}`),
      );
      const stories = await allStories(ada.context, code);
      expect(stories).toHaveLength(74);
      for (const story of stories.slice(1, 71)) {
        const response = await ada.context.request.post(
          `/api/rooms/${code}/stories/${story.id}/skip`,
        );
        expect(response.ok(), `skipping ${story.title}`).toBe(true);
      }

      await expect(tab(page, 'Active')).toContainText('4');
      await expect(tab(page, 'Completed')).toContainText('70');
      await expect(tab(page, 'All')).toContainText('74');
      await expect(rows(page)).toHaveCount(4);

      // Completed: the first page of 50, then the rest as the list scrolls.
      await tab(page, 'Completed').click();
      await expect(page.getByText('Showing 50 of 70.')).toBeVisible();
      await expect(rows(page).first()).toContainText('Story 2');
      const viewport = page.locator('.story-viewport');
      await expect(viewport).toHaveAttribute('role', 'list');
      await expect(page.locator('.story-row').first()).toHaveAttribute('aria-setsize', '50');
      await viewport.evaluate((element) => element.scrollTo({ top: element.scrollHeight }));
      await expect(page.getByText('Showing 70 of 70.')).toBeVisible();
      await expect(page.locator('.story-row').first()).toHaveAttribute('aria-setsize', '70');
      await expect(page.getByRole('button', { name: 'Load more' })).toHaveCount(0);
      await viewport.evaluate((element) => element.scrollTo({ top: element.scrollHeight }));
      await expect(page.getByText('Story 71', { exact: true })).toBeVisible();
      await page.locator('.story-row-main', { hasText: 'Story 71' }).click();
      await viewport.evaluate((element) => element.scrollIntoView({ block: 'center' }));
      await shot(page, `redesign3-${scheme}-4-completed-paged`, false);

      // The voter sees the same, loaded for them.
      await tab(grace.page, 'All').click();
      await expect(grace.page.getByText('Showing 50 of 74.')).toBeVisible();
      await grace.page.getByRole('button', { name: 'Load more' }).click();
      await expect(grace.page.getByText('Showing 74 of 74.')).toBeVisible();

      // Reordering inside Completed moves only what it shows and leaves the rest of the backlog where it is.
      await tab(page, 'Active').click();
      await tab(page, 'Completed').click();
      await expect(page.getByText('Showing 50 of 70.')).toBeVisible();
      await page.locator('.story-row-main', { hasText: 'Story 2' }).click();
      await page.getByRole('button', { name: 'Move down' }).click();
      await expect
        .poll(async () => (await titles(page)).slice(0, 2))
        .toEqual(['Story 3', 'Story 2']);
      await tab(page, 'Active').click();
      await expect
        .poll(() => titles(page))
        .toEqual(['Story 1', 'Story 72', 'Story 73', 'Story 74']);
      await tab(page, 'All').click();
      await expect(page.getByText('Showing 50 of 74.')).toBeVisible();
      await expect
        .poll(async () => (await titles(page)).slice(0, 3))
        .toEqual(['Story 1', 'Story 3', 'Story 2']);

      // A change elsewhere refreshes the loaded pages: the voter's list gains a story at once.
      await addStories(ada.context, code, ['Late arrival']);
      await expect(tab(grace.page, 'All')).toContainText('75');
      await expect(grace.page.getByText('Showing 74 of 75.')).toBeVisible();
      await audit(page, 'a paged story list');
    } finally {
      await ada.context.close();
      await grace.context.close();
    }
  });
}
