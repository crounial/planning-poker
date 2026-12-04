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

async function newPerson(browser: Browser): Promise<{ context: BrowserContext; page: Page }> {
  const context = await browser.newContext();
  return { context, page: await context.newPage() };
}

async function dismissToken(page: Page): Promise<void> {
  const dismiss = page.getByRole('button', { name: 'Dismiss' });
  if (await dismiss.isVisible()) {
    await dismiss.click();
    await expect(page.getByText('Save your access token')).toBeHidden();
  }
}

function card(page: Page, label: string) {
  return page
    .getByRole('group', { name: 'Your card' })
    .getByRole('button', { name: label, exact: true });
}

test('a re-vote starts a new round and keeps the first estimate off the board until the next reveal', async ({
  browser,
}) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);

  try {
    await ada.page.goto('/');
    const create = ada.page.locator('app-create-room-form');
    await create.getByLabel('Room name').fill('Sprint 42');
    await create.getByLabel('Your name').fill('Ada');
    await create.getByRole('button', { name: 'Create room' }).click();
    await expect(ada.page.getByRole('heading', { level: 1, name: 'Sprint 42' })).toBeVisible();
    const code = (await ada.page.locator('.code-large').innerText()).trim();
    await dismissToken(ada.page);

    await grace.page.goto(`/r/${code}`);
    await grace.page.getByLabel('Your name').fill('Grace');
    await grace.page.getByRole('button', { name: 'Join room' }).click();
    await expect(grace.page.getByText('You are Grace (Voter)')).toBeVisible();
    await dismissToken(grace.page);

    await card(ada.page, '5').click();
    await card(grace.page, '8').click();
    await ada.page.getByRole('button', { name: 'Reveal cards' }).click();
    await expect(ada.page.locator('.vote-card')).toHaveText(['5', '8']);
    await expect(grace.page.locator('.vote-card')).toHaveText(['5', '8']);
    await expect(ada.page.getByRole('button', { name: 'Re-vote' })).toBeVisible();
    await expect(grace.page.getByRole('button', { name: 'Re-vote' })).toHaveCount(0);
    await shot(ada.page, 'revote-1-revealed');

    await ada.page.getByRole('button', { name: 'Re-vote' }).click();
    await expect(ada.page.getByText('0 of 2 have voted')).toBeVisible();
    await expect(grace.page.getByText('0 of 2 have voted')).toBeVisible();
    await expect(ada.page.locator('.vote-card')).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Re-vote' })).toHaveCount(0);
    await shot(ada.page, 'revote-2-new-round');

    await card(ada.page, '5').click();
    await card(grace.page, '5').click();
    await ada.page.getByRole('button', { name: 'Reveal cards' }).click();
    await expect(ada.page.locator('.vote-card')).toHaveText(['5', '5']);
    await expect(ada.page.locator('.consensus-full')).toContainText('everyone chose 5');
    await expect(grace.page.locator('.consensus-full')).toContainText('everyone chose 5');
    await shot(ada.page, 'revote-3-second-reveal');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});
