import { Page, expect, test } from '@playwright/test';
import {
  card,
  closeSettings,
  createRoom,
  dismissToken,
  joinRoom,
  newPerson,
  openSettings,
  shot,
  type Scheme,
} from './support';

const phone = { width: 390, height: 844 };
const desktop = { width: 1280, height: 900 };

async function joinObserver(page: Page, code: string, name: string): Promise<void> {
  await page.goto(`/r/${code}`);
  await page.getByLabel('Your name').fill(name);
  await page.getByLabel('Observer').check();
  await page.getByRole('button', { name: 'Join room' }).click();
  await expect(page.getByText(`You are ${name} (Observer)`)).toBeVisible();
}

test('the room is a card board beside a status sidebar, with playing-card faces', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Sprint 42', 'Ada');
    await dismissToken(ada.page);
    const page = ada.page;

    // Header: round avatar and name, with the theme control at the right.
    await expect(page.locator('header .who-name')).toHaveText('Ada');
    await expect(page.locator('header .avatar')).toHaveText('A');
    const header = (await page.locator('header').boundingBox())!;
    const theme = (await page.getByRole('group', { name: 'Colour theme' }).boundingBox())!;
    expect(theme.x + theme.width).toBeGreaterThan(header.x + header.width - 80);

    // Main column: the heading, the story, then ten cards in rows of five, the last row centred.
    await expect(page.getByRole('heading', { level: 1, name: 'Sprint 42' })).toBeVisible();
    const cards = page.getByRole('group', { name: 'Your card' }).getByRole('button');
    await expect(cards).toHaveCount(10);
    const boxes = await cards.evaluateAll((nodes) =>
      nodes.map((node) => {
        const r = node.getBoundingClientRect();
        return { x: r.x, y: r.y, w: r.width, h: r.height };
      }),
    );
    const rows = [...new Set(boxes.map((b) => Math.round(b.y / 20)))]; // hover may lift a card a few px
    expect(rows).toHaveLength(2);
    expect(boxes.filter((b) => Math.round(b.y / 20) === rows[0])).toHaveLength(5);
    for (const b of boxes) expect(b.h).toBeGreaterThan(b.w); // portrait, like a playing card
    const grid = (await page.getByRole('group', { name: 'Your card' }).boundingBox())!;
    const last = boxes.filter((b) => Math.round(b.y / 20) === rows[1]);
    const middle =
      (Math.min(...last.map((b) => b.x)) + Math.max(...last.map((b) => b.x + b.w))) / 2;
    expect(Math.abs(middle - (grid.x + grid.width / 2))).toBeLessThan(3);

    // The coffee card is a cup icon labelled C.
    const coffee = card(page, 'Coffee break');
    await expect(coffee.locator('svg')).toHaveCount(1);
    await expect(coffee.locator('.pc-corner').first()).toHaveText('C');

    // Sidebar: about 310px wide and to the right of the cards.
    const side = (await page.locator('aside.room-side').boundingBox())!;
    expect(Math.round(side.width)).toBe(310);
    expect(side.x).toBeGreaterThan(grid.x + grid.width);

    // The banner, action grid and roster.
    const bar = page.locator('app-room-controls');
    await expect(bar.locator('.banner-title')).toHaveText('Waiting on 1 player to vote');
    await expect(bar.getByRole('button', { name: 'Flip cards' })).toBeDisabled();
    await expect(bar.getByRole('button', { name: 'Reset timer' })).toBeEnabled();
    await expect(bar.getByRole('button', { name: 'Skip story' })).toBeEnabled();
    await expect(page.locator('.participants li')).toHaveCount(1);
    await expect(page.locator('.participants .avatar-dot-pending')).toHaveCount(1);

    await card(page, '5').click();
    await expect(bar.locator('.banner-title')).toHaveText('Everyone has voted');
    await expect(page.locator('.participants .avatar-dot-voted')).toHaveCount(1);
    await expect(bar.getByRole('button', { name: 'Flip cards' })).toBeEnabled();
  } finally {
    await ada.context.close();
  }
});

test('the status dots follow who voted, who is waiting and who left', async ({ browser }) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  const linus = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Dots', 'Ada');
    await dismissToken(ada.page);
    await joinRoom(grace.page, code, 'Grace');
    await dismissToken(grace.page);
    await joinObserver(linus.page, code, 'Linus');
    await dismissToken(linus.page);

    const row = (name: string) => ada.page.locator('.participants li', { hasText: name });
    await expect(ada.page.locator('app-room-controls .banner-title')).toHaveText(
      'Waiting on 2 players to vote',
    );
    await expect(row('Ada').locator('.avatar-dot-pending')).toHaveCount(1);
    await expect(row('Ada')).toContainText('Waiting to vote');
    await expect(row('Linus').locator('.avatar-dot-online')).toHaveCount(1);
    await expect(row('Linus')).toContainText('Observing');

    await card(grace.page, '8').click();
    await expect(row('Grace').locator('.avatar-dot-voted')).toHaveCount(1);
    await expect(row('Grace')).toContainText('Voted');
    await expect(ada.page.locator('app-room-controls .banner-title')).toHaveText(
      'Waiting on 1 player to vote',
    );

    await grace.context.close();
    await expect(row('Grace').locator('.avatar-dot-offline')).toHaveCount(1, { timeout: 20_000 });
    await expect(row('Grace')).toContainText('Offline');
  } finally {
    await ada.context.close();
    await linus.context.close();
    await grace.context.close().catch(() => undefined);
  }
});

test('buttons follow the role, and the Settings dialog is keyboard friendly', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  const linus = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Roles', 'Ada');
    await dismissToken(ada.page);
    await joinRoom(grace.page, code, 'Grace');
    await dismissToken(grace.page);
    await joinObserver(linus.page, code, 'Linus');
    await dismissToken(linus.page);

    for (const person of [grace, linus]) {
      for (const name of ['Flip cards', 'Reset timer', 'Skip story']) {
        await expect(person.page.getByRole('button', { name })).toHaveCount(0);
      }
    }
    await expect(grace.page.getByRole('group', { name: 'Your card' })).toBeVisible();
    await expect(linus.page.getByRole('group', { name: 'Your card' })).toHaveCount(0);
    await expect(linus.page.getByText('You are observing, so you cannot vote.')).toBeVisible();

    // A card works from the keyboard.
    await card(grace.page, '3').focus();
    await grace.page.keyboard.press('Enter');
    await expect(card(grace.page, '3')).toHaveAttribute('aria-pressed', 'true');

    // Escape closes Settings and returns focus to the button that opened it.
    await openSettings(ada.page);
    await ada.page.keyboard.press('Escape');
    await expect(ada.page.getByRole('dialog')).toBeHidden();
    await expect(ada.page.locator('.settings-button')).toBeFocused();
    await openSettings(ada.page);
    await closeSettings(ada.page);

    // The invite panel collapses and expands.
    const invite = ada.page.locator('details.invite');
    await expect(invite).toHaveAttribute('open', '');
    await invite.locator('summary').click();
    await expect(ada.page.locator('.code-large')).toBeHidden();
    await invite.locator('summary').click();
    await expect(ada.page.locator('.code-large')).toBeVisible();

    // Skip story with nothing queued is harmless; flipping shows the result summary.
    await card(ada.page, '5').click();
    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(ada.page.locator('app-room-controls .banner-title')).toHaveText('Cards flipped');
    await expect(ada.page.getByRole('button', { name: 'Skip story' })).toBeDisabled();
    await expect(ada.page.getByRole('button', { name: 'Re-vote' })).toBeVisible();
    await expect(ada.page.locator('.stat-average')).toBeVisible();
  } finally {
    await ada.context.close();
    await grace.context.close();
    await linus.context.close();
  }
});

test('on a phone the page stacks and nothing scrolls sideways', async ({ browser }) => {
  const ada = await newPerson(browser, 'light', phone);
  try {
    await createRoom(ada.page, 'Phone', 'Ada');
    await dismissToken(ada.page);
    const page = ada.page;
    const overflow = () =>
      page.evaluate(
        () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
      );
    expect(await overflow()).toBeLessThanOrEqual(0);

    const grid = (await page.getByRole('group', { name: 'Your card' }).boundingBox())!;
    const side = (await page.locator('aside.room-side').boundingBox())!;
    expect(side.y).toBeGreaterThanOrEqual(grid.y + grid.height - 1); // stacked below the cards
    expect(side.width).toBeLessThanOrEqual(phone.width);

    const rows = await page
      .getByRole('group', { name: 'Your card' })
      .getByRole('button')
      .evaluateAll((nodes) => [
        ...new Set(nodes.map((n) => Math.round(n.getBoundingClientRect().y))),
      ]);
    expect(rows.length).toBeGreaterThanOrEqual(3); // 3 across on a phone

    await card(page, '5').click();
    await page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(page.locator('.deck-results')).toBeVisible();
    expect(await overflow()).toBeLessThanOrEqual(0);
  } finally {
    await ada.context.close();
  }
});

for (const scheme of ['light', 'dark'] as const satisfies readonly Scheme[]) {
  test(`${scheme} redesign screenshots: voting, revealed, voter, observer, phone, settings`, async ({
    browser,
  }) => {
    const ada = await newPerson(browser, scheme, desktop);
    const grace = await newPerson(browser, scheme, desktop);
    const linus = await newPerson(browser, scheme, desktop);
    const mobile = await newPerson(browser, scheme, phone);
    try {
      const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
      await dismissToken(ada.page);
      await joinRoom(grace.page, code, 'Grace');
      await dismissToken(grace.page);
      await joinObserver(linus.page, code, 'Linus');
      await dismissToken(linus.page);
      await joinRoom(mobile.page, code, 'Margaret');
      await dismissToken(mobile.page);

      await card(ada.page, '5').click();
      await card(grace.page, '8').click();
      await expect(ada.page.locator('.participants .avatar-dot-voted')).toHaveCount(2);
      await shot(ada.page, `redesign-${scheme}-1-board-voting`);
      await shot(grace.page, `redesign-${scheme}-3-voter`);
      await shot(linus.page, `redesign-${scheme}-4-observer`);
      await shot(mobile.page, `redesign-${scheme}-5-mobile-voting`);

      await card(mobile.page, '8').click();
      await ada.page.getByRole('button', { name: 'Flip cards' }).click();
      await expect(ada.page.locator('.vote-card')).toHaveCount(3);
      await expect(mobile.page.locator('.deck-results')).toBeVisible();
      await shot(ada.page, `redesign-${scheme}-2-board-revealed`);
      await shot(mobile.page, `redesign-${scheme}-6-mobile-revealed`);

      await openSettings(ada.page);
      await shot(ada.page, `redesign-${scheme}-7-settings`);
    } finally {
      await ada.context.close();
      await grace.context.close();
      await linus.context.close();
      await mobile.context.close();
    }
  });
}
