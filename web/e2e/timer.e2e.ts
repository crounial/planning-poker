import { Browser, BrowserContext, Page, expect, test } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { closeSettings, openSettings } from './support';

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

    // Everyone sees the clock in the players header and the notice; only the facilitator has the buttons.
    const adaClock = ada.page.locator('.players-head .timer-clock');
    const graceClock = grace.page.locator('.players-head .timer-clock');
    await expect(adaClock).toContainText('00:00:00');
    await expect(grace.page.getByRole('button', { name: 'Reset timer' })).toHaveCount(0);
    await expect(grace.page.locator('.settings-button')).toContainText('History');

    // Pause and the length are in Settings.
    await openSettings(ada.page);
    const adaTimer = ada.page.locator('app-round-timer');
    await adaTimer.getByLabel('Seconds').fill('20');
    await adaTimer.getByRole('button', { name: 'Start' }).click();
    await expect(adaTimer.getByText('The countdown is running')).toBeVisible();
    await expect(adaClock).not.toContainText('00:00:00');
    await expect(graceClock).not.toContainText('00:00:00');
    await shot(ada.page, 'timer-1-running');

    await adaTimer.getByRole('button', { name: 'Pause' }).click();
    await expect(adaTimer.getByText('The timer is paused.')).toBeVisible();
    await expect(graceClock).toContainText('(paused)');
    await expect(adaTimer.getByRole('button', { name: 'Resume' })).toBeVisible();
    await shot(ada.page, 'timer-2-paused');
    await adaTimer.getByRole('button', { name: 'Reset' }).click();
    await expect(adaTimer.getByRole('button', { name: 'Start' })).toBeVisible();
    await closeSettings(ada.page);

    // Reset timer in the sidebar restarts the countdown (the room has no default, so 60 seconds).
    await ada.page.getByRole('button', { name: 'Reset timer' }).click();
    await expect(adaClock).not.toContainText('00:00:00');
    await expect(graceClock).not.toContainText('00:00:00');
    // Nothing was running, so it restarts with the 60-second fallback.
    await expect(adaClock).toContainText(/00:01:00|00:00:5\d/);

    // A short countdown runs out: everyone is told, and nothing is revealed.
    await openSettings(ada.page);
    await adaTimer.getByRole('button', { name: 'Reset' }).click();
    await adaTimer.getByLabel('Seconds').fill('2');
    await adaTimer.getByRole('button', { name: 'Start' }).click();
    await closeSettings(ada.page);
    await expect(ada.page.getByText('Time is up. The cards have not been revealed.')).toBeVisible({
      timeout: 15000,
    });
    await expect(
      grace.page.getByText('Time is up. The cards have not been revealed.'),
    ).toBeVisible();
    await expect(ada.page.locator('.vote-card')).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Flip cards' })).toBeVisible();
    await shot(ada.page, 'timer-3-expired');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});
