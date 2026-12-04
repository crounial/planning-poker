import { Browser, BrowserContext, Page, expect, test } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';

const shotsDir = process.env['E2E_SHOTS_DIR'];

async function shot(page: Page, name: string): Promise<void> {
  if (shotsDir) {
    mkdirSync(shotsDir, { recursive: true });
    await page.screenshot({ path: join(shotsDir, `${name}.png`), fullPage: true });
  }
}

/** Each person is a separate browser context: its own cookies, as if on another computer. */
async function newPerson(browser: Browser): Promise<{ context: BrowserContext; page: Page }> {
  const context = await browser.newContext();
  return { context, page: await context.newPage() };
}

test('two people estimate a story: votes stay hidden until the facilitator reveals', async ({
  browser,
}) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);

  try {
    // Everything the server pushes to Ada over the hub, so we can prove no card travels before the reveal.
    const adaFrames: string[] = [];
    ada.page.on('websocket', (socket) =>
      socket.on('framereceived', (frame) => adaFrames.push(String(frame.payload))),
    );

    // Ada creates the room.
    await ada.page.goto('/');
    const create = ada.page.locator('app-create-room-form');
    await create.getByLabel('Room name').fill('Sprint 42');
    await create.getByLabel('Your name').fill('Ada');
    await create.getByRole('button', { name: 'Create room' }).click();
    await expect(ada.page.getByRole('heading', { level: 1, name: 'Sprint 42' })).toBeVisible();
    const code = (await ada.page.locator('.code-large').innerText()).trim();
    await ada.page.getByRole('button', { name: 'Dismiss' }).click();
    await expect(ada.page.getByText('Save your access token')).toBeHidden();
    await expect(ada.page.getByText('Live: changes appear here')).toBeVisible();

    // Grace joins with the code, from another browser.
    await grace.page.goto(`/r/${code}`);
    await grace.page.getByLabel('Your name').fill('Grace');
    await grace.page.getByRole('button', { name: 'Join room' }).click();
    await expect(
      grace.page.locator('app-board').getByRole('heading', { name: 'Story 1' }),
    ).toBeVisible();
    await expect(grace.page.getByText('Live: changes appear here')).toBeVisible();

    // Both appear for each other in real time.
    await expect(ada.page.locator('.participants')).toContainText('Grace');
    await expect(grace.page.locator('.participants')).toContainText('Ada');

    // Only the facilitator gets a Reveal button.
    await expect(ada.page.getByRole('button', { name: 'Flip cards' })).toBeVisible();
    await expect(grace.page.getByRole('button', { name: 'Flip cards' })).toHaveCount(0);

    // Votes: the card you pick is marked, and the other person only sees that you voted.
    await ada.page.getByRole('button', { name: '5', exact: true }).click();
    await expect(ada.page.getByRole('button', { name: '5', exact: true })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await expect(grace.page.locator('.participants li', { hasText: 'Ada' })).toContainText('Voted');
    await expect(grace.page.getByText('1 of 2 have voted')).toBeVisible();

    await grace.page.getByRole('button', { name: '8', exact: true }).click();
    await expect(ada.page.getByText('2 of 2 have voted')).toBeVisible();
    await expect(grace.page.getByText('2 of 2 have voted')).toBeVisible();

    // Hidden: no card on screen for anyone else, and none in anything the server pushed.
    await expect(ada.page.locator('.vote-card')).toHaveCount(0);
    await expect(grace.page.locator('.vote-card')).toHaveCount(0);
    expect(adaFrames.length).toBeGreaterThan(0);
    expect(adaFrames.filter((frame) => /"card"/i.test(frame))).toEqual([]);
    await shot(ada.page, 'voting-1-hidden-facilitator');
    await shot(grace.page, 'voting-2-hidden-voter');

    // Reveal.
    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    for (const { page } of [ada, grace]) {
      await expect(page.locator('.vote-card')).toHaveText(['5', '8']);
      await expect(page.locator('.stat-average')).toHaveText('6.5');
      await expect(page.locator('.stat-median')).toHaveText('6.5');
      await expect(page.locator('.consensus-near')).toContainText('5 and 8');
      await expect(page.getByRole('button', { name: 'Flip cards' })).toHaveCount(0);
      await expect(page.getByRole('group', { name: 'Your card' })).toHaveCount(0);
    }
    await shot(ada.page, 'voting-3-revealed');

    // The result is stored: it is still there after a refresh.
    await grace.page.reload();
    await expect(grace.page.locator('.vote-card')).toHaveText(['5', '8']);
    await expect(grace.page.locator('.stat-average')).toHaveText('6.5');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('a vote survives a refresh, and stays private to its owner', async ({ browser }) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);

  try {
    await ada.page.goto('/');
    const create = ada.page.locator('app-create-room-form');
    await create.getByLabel('Room name').fill('Refresh test');
    await create.getByLabel('Your name').fill('Ada');
    await create.getByRole('button', { name: 'Create room' }).click();
    const code = (await ada.page.locator('.code-large').innerText()).trim();

    await grace.page.goto(`/r/${code}`);
    await grace.page.getByLabel('Your name').fill('Grace');
    await grace.page.getByRole('button', { name: 'Join room' }).click();
    await expect(
      grace.page.locator('app-board').getByRole('heading', { name: 'Story 1' }),
    ).toBeVisible();

    await grace.page.getByRole('button', { name: '13', exact: true }).click();
    await expect(ada.page.getByText('1 of 2 have voted')).toBeVisible();

    await grace.page.reload();
    await expect(grace.page.getByRole('button', { name: '13', exact: true })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await ada.page.reload();
    await expect(ada.page.getByText('1 of 2 have voted')).toBeVisible();
    await expect(ada.page.getByRole('button', { name: '13', exact: true })).toHaveAttribute(
      'aria-pressed',
      'false',
    );
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});
