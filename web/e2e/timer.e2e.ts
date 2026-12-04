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

test('the facilitator starts, pauses, and expires a timer without revealing the cards', async ({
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

    const adaTimer = ada.page.locator('app-round-timer');
    const graceTimer = grace.page.locator('app-round-timer');
    await expect(graceTimer.getByRole('button', { name: 'Start' })).toHaveCount(0);
    await adaTimer.getByLabel('Seconds').fill('20');
    await adaTimer.getByRole('button', { name: 'Start' }).click();
    await expect(adaTimer.getByText('The countdown is running')).toBeVisible();
    await expect(graceTimer.getByText('The countdown is running')).toBeVisible();
    await expect(adaTimer.locator('.timer-display')).not.toHaveText('0:00');
    await expect(graceTimer.locator('.timer-display')).not.toHaveText('0:00');
    await shot(ada.page, 'timer-1-running');

    await adaTimer.getByRole('button', { name: 'Pause' }).click();
    await expect(adaTimer.getByText('The timer is paused.')).toBeVisible();
    await expect(graceTimer.getByText('The timer is paused.')).toBeVisible();
    await expect(adaTimer.getByRole('button', { name: 'Resume' })).toBeVisible();
    await shot(ada.page, 'timer-2-paused');

    await adaTimer.getByRole('button', { name: 'Reset' }).click();
    await expect(adaTimer.getByRole('button', { name: 'Start' })).toBeVisible();
    await adaTimer.getByLabel('Seconds').fill('2');
    await adaTimer.getByRole('button', { name: 'Start' }).click();
    await expect(adaTimer.getByText('Time is up. The cards have not been revealed.')).toBeVisible({
      timeout: 15000,
    });
    await expect(
      graceTimer.getByText('Time is up. The cards have not been revealed.'),
    ).toBeVisible();
    await expect(ada.page.locator('.vote-card')).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Reveal cards' })).toBeVisible();
    await shot(ada.page, 'timer-3-expired');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});
