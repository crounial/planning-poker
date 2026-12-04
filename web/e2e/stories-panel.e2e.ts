import { BrowserContext, Locator, Page, expect, test } from '@playwright/test';
import { card, createRoom, dismissToken, joinRoom, newPerson, shot, type Scheme } from './support';

const desktop = { width: 1280, height: 900 };
const phone = { width: 390, height: 844 };

/** Adds stories through the API, as the facilitator's browser would (it shares the session cookie). */
async function addStories(context: BrowserContext, code: string, titles: string[]): Promise<void> {
  for (const title of titles) {
    const response = await context.request.post(`/api/rooms/${code}/stories`, { data: { title } });
    expect(response.ok(), `adding ${title}`).toBe(true);
  }
}

const rows = (page: Page): Locator => page.locator('.story-row');
const titles = (page: Page): Promise<string[]> =>
  page.locator('.story-row .story-title').allInnerTexts();
const tab = (page: Page, name: string): Locator =>
  page.getByRole('tab', { name: new RegExp(`^${name}`) });

/** Drags with the real mouse in small steps, so the CDK sees a pointer drag. */
async function dragRow(
  page: Page,
  from: Locator,
  to: Locator,
  where: 'above' | 'below',
  release = true,
): Promise<void> {
  // The mouse can only reach what is on screen; the middle keeps clear of the page's own edge scrolling.
  await page
    .locator('.story-viewport')
    .evaluate((element) => element.scrollIntoView({ block: 'center' }));
  const a = (await from.boundingBox())!;
  const b = (await to.boundingBox())!;
  const startX = a.x + a.width / 2;
  const startY = a.y + a.height / 2;
  await page.mouse.move(startX, startY);
  await page.mouse.down();
  await page.mouse.move(startX, startY + (where === 'above' ? -6 : 6), { steps: 4 });
  await page.mouse.move(startX, where === 'above' ? b.y + 6 : b.y + b.height - 6, { steps: 20 });
  if (release) {
    await page.mouse.up();
  }
}

test('tabs, the New and Edit dialogs, and what a voter sees', async ({ browser }) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Backlog', 'Ada');
    await dismissToken(ada.page);
    await joinRoom(grace.page, code, 'Grace');
    await dismissToken(grace.page);
    const page = ada.page;

    await expect(tab(page, 'Active')).toContainText('1');
    await expect(tab(page, 'Completed')).toContainText('0');
    await expect(tab(page, 'All')).toContainText('1');
    await expect(page.getByText('Nothing left to estimate.')).toHaveCount(0);

    // "+ New" opens a dialog; Escape cancels it and focus returns to the button.
    const create = page.getByRole('button', { name: '+ New' });
    await create.click();
    await expect(page.getByRole('dialog', { name: 'New story' })).toBeVisible();
    await expect(page.getByLabel('Title', { exact: true })).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(page.getByRole('dialog')).toBeHidden();
    await expect(create).toBeFocused();

    // An empty title is refused inside the dialog.
    await create.click();
    await page.getByRole('button', { name: 'Add story' }).click();
    await expect(page.getByRole('dialog').getByRole('alert')).toContainText('Title is required');
    await page.getByLabel('Title', { exact: true }).fill('Login page');
    await page.getByLabel('Description (optional)').fill('Email and password');
    await page.getByRole('button', { name: 'Add story' }).click();
    await expect(page.getByRole('dialog')).toBeHidden();
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Login page']);
    await expect(tab(page, 'Active')).toContainText('2');
    await expect(rows(page).nth(1)).toContainText('Email and password');

    // Edit uses the same dialog, starting from the story's text.
    await page.locator('.story-row-main', { hasText: 'Login page' }).click();
    await page.getByRole('button', { name: 'Edit' }).click();
    await expect(page.getByRole('dialog', { name: 'Edit story' })).toBeVisible();
    await expect(page.getByLabel('Title', { exact: true })).toHaveValue('Login page');
    await page.getByLabel('Title', { exact: true }).fill('Sign-in page');
    await page.getByRole('button', { name: 'Save story' }).click();
    await expect(page.getByRole('dialog')).toBeHidden();
    await expect(rows(page).nth(1)).toContainText('Sign-in page');

    // A voter sees the list, the tabs, and the accent on the current story, with no controls, and it is live.
    const voter = grace.page;
    await expect(rows(voter)).toHaveCount(2);
    await expect(voter.locator('.story-row.is-current')).toContainText('Story 1');
    await expect(rows(voter).nth(1)).toContainText('Sign-in page');
    await expect(voter.getByRole('button', { name: '+ New' })).toHaveCount(0);
    await expect(voter.locator('.story-handle')).toHaveCount(0);
    await expect(voter.locator('.story-toolbar')).toHaveCount(0);
    await expect(tab(voter, 'Active')).toContainText('2');

    // Finish the first story: it moves to Completed, and the badges follow.
    await card(page, '5').click();
    await card(voter, '5').click();
    await page.getByRole('button', { name: 'Flip cards' }).click();
    await page.locator('.story-row-main', { hasText: 'Sign-in page' }).click();
    await page.getByRole('button', { name: 'Estimate this story' }).click();
    await expect(tab(page, 'Active')).toContainText('1');
    await expect(tab(page, 'Completed')).toContainText('1');
    await expect(tab(voter, 'Completed')).toContainText('1');
    await expect.poll(() => titles(page)).toEqual(['Sign-in page']);
    await tab(page, 'Completed').click();
    await expect.poll(() => titles(page)).toEqual(['Story 1']);
    await expect(rows(page).first()).toContainText('5');
    await expect(page.locator('.story-row.is-current')).toHaveCount(0);

    // Tabs follow the arrow keys and keep a single tab stop.
    await tab(page, 'Completed').focus();
    await page.keyboard.press('ArrowRight');
    await expect(tab(page, 'All')).toBeFocused();
    await expect(tab(page, 'All')).toHaveAttribute('aria-selected', 'true');
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Sign-in page']);
    await page.keyboard.press('Home');
    await expect(tab(page, 'Active')).toBeFocused();
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('stories reorder by dragging, with the Move buttons, and from the keyboard', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Reorder', 'Ada');
    await dismissToken(ada.page);
    await joinRoom(grace.page, code, 'Grace');
    await dismissToken(grace.page);
    await addStories(ada.context, code, ['Alpha', 'Bravo', 'Charlie']);
    const page = ada.page;
    await expect(rows(page)).toHaveCount(4);
    expect(await titles(page)).toEqual(['Story 1', 'Alpha', 'Bravo', 'Charlie']);

    // Drag Charlie above Alpha. The voter's list follows live.
    await dragRow(page, page.locator('.story-handle').nth(3), rows(page).nth(1), 'above');
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Charlie', 'Alpha', 'Bravo']);
    await expect.poll(() => titles(grace.page)).toEqual(['Story 1', 'Charlie', 'Alpha', 'Bravo']);

    // The order is the server's: it survives a reload.
    await page.reload();
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Charlie', 'Alpha', 'Bravo']);

    // The Move buttons are the alternative to dragging.
    await page.locator('.story-row-main', { hasText: 'Bravo' }).click();
    await page.getByRole('button', { name: 'Move up' }).click();
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Charlie', 'Bravo', 'Alpha']);
    await expect(page.getByRole('status').filter({ hasText: 'Moved Bravo' })).toHaveText(
      'Moved Bravo to position 3 of 4.',
    );

    // So are the arrow keys on a row's handle, and focus stays on the handle.
    const handle = page.getByRole('button', { name: /^Reorder Alpha/ });
    await handle.focus();
    await page.keyboard.press('ArrowUp');
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Charlie', 'Alpha', 'Bravo']);
    await expect(handle).toBeFocused();
    await page.keyboard.press('ArrowUp');
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Alpha', 'Charlie', 'Bravo']);
    await expect.poll(() => titles(grace.page)).toEqual(['Story 1', 'Alpha', 'Charlie', 'Bravo']);

    // The ends of the list are edges, not errors.
    await page.locator('.story-row-main', { hasText: 'Story 1' }).click();
    await expect(page.getByRole('button', { name: 'Move up' })).toBeDisabled();
    await page.locator('.story-row-main', { hasText: 'Bravo' }).click();
    await expect(page.getByRole('button', { name: 'Move down' })).toBeDisabled();

    // Dragging inside a tab leaves the hidden stories where they were.
    await page.locator('.story-row-main', { hasText: 'Story 1' }).click();
    await card(page, '5').click();
    await card(grace.page, '5').click();
    await page.getByRole('button', { name: 'Flip cards' }).click();
    await page.locator('.story-row-main', { hasText: 'Alpha' }).click();
    await page.getByRole('button', { name: 'Estimate this story' }).click();
    await expect(tab(page, 'Completed')).toContainText('1'); // Story 1
    await expect.poll(() => titles(page)).toEqual(['Alpha', 'Charlie', 'Bravo']);
    await dragRow(page, page.locator('.story-handle').nth(2), rows(page).nth(1), 'above');
    await expect.poll(() => titles(page)).toEqual(['Alpha', 'Bravo', 'Charlie']);
    await tab(page, 'All').click();
    await expect.poll(() => titles(page)).toEqual(['Story 1', 'Alpha', 'Bravo', 'Charlie']);
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('a 30-story backlog scrolls without rendering every row, and reordering still works', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Big backlog', 'Ada');
    await dismissToken(ada.page);
    await joinRoom(grace.page, code, 'Grace');
    await dismissToken(grace.page);
    // Story 1 exists already, so 29 more make 30.
    await addStories(
      ada.context,
      code,
      Array.from({ length: 29 }, (_, i) => `Story ${i + 2}`),
    );

    for (const person of [ada, grace]) {
      const page = person.page;
      await expect(tab(page, 'All')).toContainText('30');
      await expect(tab(page, 'Active')).toContainText('30');
      const viewport = page.locator('.story-viewport');
      await expect(viewport).toBeVisible();

      // Seven rows tall, however many stories there are.
      const box = (await viewport.boundingBox())!;
      expect(Math.round(box.height)).toBe(7 * 56 + 2);

      // Only the rows near the top are in the page, and the list knows its size.
      await expect.poll(() => rows(page).count()).toBeGreaterThanOrEqual(7);
      expect(await rows(page).count()).toBeLessThan(30);
      await expect(rows(page).first()).toHaveAttribute('aria-setsize', '30');
      await expect(rows(page).first()).toHaveAttribute('aria-posinset', '1');
      await expect(
        page.locator('.story-viewport').getByText('Story 30', { exact: true }),
      ).toHaveCount(0);

      // Scroll to the bottom: the last story renders, the first one is gone.
      await viewport.evaluate((element) => element.scrollTo({ top: element.scrollHeight }));
      await expect(
        page.locator('.story-viewport').getByText('Story 30', { exact: true }),
      ).toBeVisible();
      await expect(
        page.locator('.story-viewport').getByText('Story 1', { exact: true }),
      ).toHaveCount(0);
      await expect(rows(page).last()).toHaveAttribute('aria-posinset', '30');
      expect(await rows(page).count()).toBeLessThan(30);

      // The list scrolls from the keyboard too.
      await viewport.evaluate((element) => element.scrollTo({ top: 0 }));
      await expect(
        page.locator('.story-viewport').getByText('Story 1', { exact: true }),
      ).toBeVisible();
      await viewport.focus();
      await page.keyboard.press('PageDown');
      await expect.poll(() => viewport.evaluate((element) => element.scrollTop)).toBeGreaterThan(0);
      await viewport.evaluate((element) => element.scrollTo({ top: 0 }));

      // Nothing makes the page itself scroll sideways.
      expect(
        await page.evaluate(
          () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
        ),
      ).toBeLessThanOrEqual(0);
    }

    // Reorder a story far down the list; it moves for everyone and stays in view for the facilitator.
    const page = ada.page;
    const viewport = page.locator('.story-viewport');
    await viewport.evaluate((element) => element.scrollTo({ top: element.scrollHeight }));
    await page.locator('.story-row-main', { hasText: /^\s*Story 30/ }).click();
    await page.getByRole('button', { name: 'Move up' }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Moved Story 30' })).toHaveText(
      'Moved Story 30 to position 29 of 30.',
    );
    await expect(rows(page).last()).toContainText('Story 29');
    await expect(rows(page).last()).toBeInViewport();
    await expect(rows(page).filter({ hasText: 'Story 30' }).first()).toBeInViewport();

    // And it is live for the voter, who scrolls to see it.
    const voter = grace.page;
    await voter
      .locator('.story-viewport')
      .evaluate((element) => element.scrollTo({ top: element.scrollHeight }));
    await expect(rows(voter).last()).toContainText('Story 29');
    await expect(rows(voter).nth((await rows(voter).count()) - 2)).toContainText('Story 30');

    // Dragging a row from the top of the list works with a long list behind it.
    await viewport.evaluate((element) => element.scrollTo({ top: 0 }));
    await expect(
      page.locator('.story-viewport').getByText('Story 1', { exact: true }),
    ).toBeVisible();
    await dragRow(page, page.locator('.story-handle').nth(2), rows(page).first(), 'above');
    await expect
      .poll(async () => (await titles(page)).slice(0, 3))
      .toEqual(['Story 3', 'Story 1', 'Story 2']);
    await voter.locator('.story-viewport').evaluate((element) => element.scrollTo({ top: 0 }));
    await expect
      .poll(async () => (await titles(voter)).slice(0, 3))
      .toEqual(['Story 3', 'Story 1', 'Story 2']);
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('on a phone the stories panel fits, and the dialog does too', async ({ browser }) => {
  const ada = await newPerson(browser, 'light', phone);
  try {
    const code = await createRoom(ada.page, 'Phone backlog', 'Ada');
    await dismissToken(ada.page);
    await addStories(ada.context, code, ['A fairly long story title that cannot fit on one line']);
    const page = ada.page;
    await expect(rows(page)).toHaveCount(2);
    const overflow = (): Promise<number> =>
      page.evaluate(
        () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
      );
    expect(await overflow()).toBeLessThanOrEqual(0);
    const row = (await rows(page).nth(1).boundingBox())!;
    expect(row.x + row.width).toBeLessThanOrEqual(phone.width);

    await page.getByRole('button', { name: '+ New' }).click();
    const dialog = (await page.getByRole('dialog').boundingBox())!;
    expect(dialog.x).toBeGreaterThanOrEqual(0);
    expect(dialog.x + dialog.width).toBeLessThanOrEqual(phone.width);
    expect(await overflow()).toBeLessThanOrEqual(0);
  } finally {
    await ada.context.close();
  }
});

for (const scheme of ['light', 'dark'] as const satisfies readonly Scheme[]) {
  test(`${scheme} stories panel screenshots: tabs, a 30-story backlog, dragging, the dialog, a phone`, async ({
    browser,
  }) => {
    const ada = await newPerson(browser, scheme, desktop);
    const grace = await newPerson(browser, scheme, desktop);
    const mobile = await newPerson(browser, scheme, phone);
    try {
      const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
      await dismissToken(ada.page);
      await joinRoom(grace.page, code, 'Grace');
      await dismissToken(grace.page);
      await joinRoom(mobile.page, code, 'Margaret');
      await dismissToken(mobile.page);
      const page = ada.page;

      await addStories(ada.context, code, [
        'Login page',
        'Password reset',
        'Export to CSV',
        'Dark mode',
      ]);
      await expect(rows(page)).toHaveCount(5);
      await card(page, '5').click();
      await card(grace.page, '5').click();
      await page.getByRole('button', { name: 'Flip cards' }).click();
      await page.locator('.story-row-main', { hasText: 'Login page' }).click();
      await page.getByRole('button', { name: 'Estimate this story' }).click();
      await expect(tab(page, 'Completed')).toContainText('1');
      await page.locator('.story-row-main', { hasText: 'Export to CSV' }).click();
      await shot(page, `redesign2-${scheme}-1-stories-active`);
      await tab(page, 'Completed').click();
      await expect(rows(page)).toHaveCount(1);
      await shot(page, `redesign2-${scheme}-2-stories-completed`);
      await tab(page, 'Active').click();

      // Drag in progress, with the preview following the pointer.
      await dragRow(page, page.locator('.story-handle').nth(2), rows(page).nth(0), 'above', false);
      await expect(page.locator('.cdk-drag-preview')).toBeVisible();
      await shot(page, `redesign2-${scheme}-3-drag-in-progress`, false);
      await page.mouse.up();
      await expect.poll(async () => (await titles(page))[0]).toBe('Export to CSV');

      // The New dialog.
      await page.getByRole('button', { name: '+ New' }).click();
      await page.getByLabel('Title', { exact: true }).fill('Single sign-on');
      await page.getByLabel('Description (optional)').fill('SAML and OIDC for the enterprise plan');
      await shot(page, `redesign2-${scheme}-4-new-dialog`);
      await page.getByRole('button', { name: 'Cancel' }).click();

      // A voter's read-only list.
      await shot(grace.page, `redesign2-${scheme}-5-voter-stories`);

      // A 30-story backlog, scrolled partway.
      await addStories(
        ada.context,
        code,
        Array.from({ length: 25 }, (_, i) => `Backlog item ${i + 1}`),
      );
      await expect(tab(page, 'All')).toContainText('30');
      const viewport = page.locator('.story-viewport');
      await viewport.evaluate((element) => element.scrollTo({ top: 56 * 6 }));
      await expect.poll(() => viewport.evaluate((element) => element.scrollTop)).toBe(56 * 6);
      await expect(rows(page).first()).not.toContainText('Export to CSV');
      await expect(page.getByText('Backlog item 4', { exact: true })).toBeVisible();
      await page.locator('.story-row-main', { hasText: 'Backlog item 4' }).click();
      // Not a full-page capture: that resizes the window, which would reset the list's scroll.
      await viewport.evaluate((element) => element.scrollIntoView({ block: 'center' }));
      await shot(page, `redesign2-${scheme}-6-backlog-30`, false);

      // A phone.
      await expect(tab(mobile.page, 'All')).toContainText('30');
      await shot(mobile.page, `redesign2-${scheme}-7-mobile-backlog`);
      await page.getByRole('tab', { name: /^All/ }).click();
    } finally {
      await ada.context.close();
      await grace.context.close();
      await mobile.context.close();
    }
  });
}
