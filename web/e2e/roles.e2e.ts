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

test('an observer can watch but cannot vote, reveal, or start a re-vote', async ({ browser }) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);
  const linus = await newPerson(browser);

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

    await linus.page.goto(`/r/${code}`);
    await linus.page.getByLabel('Your name').fill('Linus');
    await linus.page.getByRole('radio', { name: 'Observer' }).check();
    await linus.page.getByRole('button', { name: 'Join room' }).click();
    await expect(linus.page.getByText('You are Linus (Observer)')).toBeVisible();
    await dismissToken(linus.page);
    await expect(linus.page.getByText('Live: changes appear here')).toBeVisible();
    await expect(ada.page.locator('.participants')).toContainText('Linus');

    await expect(linus.page.getByText('You are observing, so you cannot vote.')).toBeVisible();
    await expect(linus.page.locator('.poker-card')).toHaveCount(0);
    await expect(linus.page.getByRole('button', { name: 'Flip cards' })).toHaveCount(0);
    await expect(linus.page.getByRole('button', { name: 'Re-vote' })).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Flip cards' })).toBeVisible();
    await expect(grace.page.getByRole('button', { name: 'Flip cards' })).toHaveCount(0);

    await ada.page.getByRole('button', { name: '5', exact: true }).click();
    await grace.page.getByRole('button', { name: '5', exact: true }).click();
    await expect(linus.page.getByText('2 of 2 have voted')).toBeVisible();
    await expect(linus.page.locator('.vote-card')).toHaveCount(0);
    await expect(linus.page.locator('.participants li', { hasText: 'Linus' })).toContainText(
      'Observing',
    );
    await shot(linus.page, 'roles-1-observer-cannot-vote');

    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(linus.page.locator('.vote-card')).toHaveText(['5', '5']);
    await expect(linus.page.locator('.consensus-full')).toContainText('everyone chose 5');
    await expect(linus.page.getByRole('button', { name: 'Re-vote' })).toHaveCount(0);
    await expect(grace.page.getByRole('button', { name: 'Re-vote' })).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Re-vote' })).toBeVisible();
    await shot(linus.page, 'roles-2-observer-sees-result');
    await shot(ada.page, 'roles-3-facilitator-can-revote');

    await ada.page.getByRole('button', { name: 'Re-vote' }).click();
    await expect(ada.page.getByText('0 of 2 have voted')).toBeVisible();
    await expect(linus.page.getByText('0 of 2 have voted')).toBeVisible();
    await expect(linus.page.locator('.poker-card')).toHaveCount(0);
    await expect(linus.page.getByText('You are observing, so you cannot vote.')).toBeVisible();
    await expect(ada.page.getByRole('button', { name: '5', exact: true })).toBeVisible();
    await expect(grace.page.getByRole('button', { name: '5', exact: true })).toBeVisible();
  } finally {
    await ada.context.close();
    await grace.context.close();
    await linus.context.close();
  }
});
