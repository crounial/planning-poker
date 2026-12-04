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

test('the facilitator can change the deck until someone votes, and a custom deck can carry values', async ({
  browser,
}) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);

  try {
    await ada.page.goto('/');
    const create = ada.page.locator('app-create-room-form');
    await create.getByLabel('Room name').fill('Deck lab');
    await create.getByLabel('Your name').fill('Ada');
    await create.getByRole('button', { name: 'Create room' }).click();
    await expect(ada.page.getByRole('heading', { level: 1, name: 'Deck lab' })).toBeVisible();
    const code = (await ada.page.locator('.code-large').innerText()).trim();
    await dismissToken(ada.page);

    await grace.page.goto(`/r/${code}`);
    await grace.page.getByLabel('Your name').fill('Grace');
    await grace.page.getByRole('button', { name: 'Join room' }).click();
    await expect(grace.page.getByText('You are Grace (Voter)')).toBeVisible();
    await dismissToken(grace.page);

    // The deck lives in Settings, which only the facilitator has; everyone else only has History.
    await openSettings(ada.page);
    await expect(ada.page.getByRole('heading', { name: 'Card deck' })).toBeVisible();
    await expect(
      ada.page.getByText('blocked once anyone has voted, or while a result is showing'),
    ).toBeVisible();
    await openSettings(grace.page);
    await expect(grace.page.getByRole('heading', { name: 'Card deck' })).toHaveCount(0);
    await closeSettings(grace.page);
    await expect(grace.page.getByRole('button', { name: '5', exact: true })).toBeVisible();

    await ada.page.getByLabel('Deck', { exact: true }).selectOption('TShirt');
    await ada.page.getByRole('button', { name: 'Save deck' }).click();
    await expect(ada.page.getByText('Deck: T-shirt sizes')).toBeVisible();
    await expect(grace.page.getByText('Deck: T-shirt sizes')).toBeVisible();
    await closeSettings(ada.page);
    await expect(
      ada.page
        .getByRole('group', { name: 'Your card' })
        .getByRole('button', { name: 'M', exact: true }),
    ).toBeVisible();
    await expect(
      grace.page
        .getByRole('group', { name: 'Your card' })
        .getByRole('button', { name: 'M', exact: true }),
    ).toBeVisible();
    await expect(ada.page.getByRole('button', { name: '5', exact: true })).toHaveCount(0);
    await shot(ada.page, 'deck-1-switched-to-tshirt');

    await ada.page
      .getByRole('group', { name: 'Your card' })
      .getByRole('button', { name: 'M', exact: true })
      .click();
    await expect(grace.page.getByText('1 of 2 have voted')).toBeVisible();
    await openSettings(ada.page);
    await expect(ada.page.getByLabel('Deck', { exact: true })).toBeDisabled();
    await expect(ada.page.getByRole('button', { name: 'Save deck' })).toBeDisabled();
    await expect(ada.page.getByText('cannot change once anyone has voted')).toBeVisible();
    await shot(ada.page, 'deck-2-blocked-after-vote');
    await closeSettings(ada.page);

    await grace.page
      .getByRole('group', { name: 'Your card' })
      .getByRole('button', { name: 'M', exact: true })
      .click();
    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(ada.page.locator('.stat-average')).toHaveText('n/a');
    await expect(grace.page.locator('.stat-average')).toHaveText('n/a');
    await expect(
      ada.page.getByText('Average and median count only the numeric cards'),
    ).toBeVisible();
    await shot(ada.page, 'deck-3-tshirt-revealed');
    await openSettings(ada.page);
    await expect(ada.page.getByLabel('Deck', { exact: true })).toBeDisabled();
    await expect(ada.page.getByText('cannot change while a result is showing')).toBeVisible();
    await closeSettings(ada.page);

    await ada.page.getByRole('button', { name: 'Re-vote' }).click();
    await expect(ada.page.getByText('0 of 2 have voted')).toBeVisible();
    await openSettings(ada.page);
    await expect(ada.page.getByLabel('Deck', { exact: true })).toBeEnabled();

    await ada.page.getByLabel('Deck', { exact: true }).selectOption('Custom');
    await ada.page.getByLabel('Cards').fill('S=1, M=2, L=3, ?');
    await ada.page.getByRole('button', { name: 'Save deck' }).click();
    await expect(ada.page.getByText('Deck: Custom')).toBeVisible();
    await expect(grace.page.getByText('Deck: Custom')).toBeVisible();
    await closeSettings(ada.page);
    for (const card of ['S', 'M', 'L', '?']) {
      await expect(ada.page.getByRole('button', { name: card, exact: true })).toBeVisible();
      await expect(grace.page.getByRole('button', { name: card, exact: true })).toBeVisible();
    }
    await shot(ada.page, 'deck-4-custom-with-values');

    await ada.page
      .getByRole('group', { name: 'Your card' })
      .getByRole('button', { name: 'S', exact: true })
      .click();
    await grace.page
      .getByRole('group', { name: 'Your card' })
      .getByRole('button', { name: 'L', exact: true })
      .click();
    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(ada.page.locator('.stat-average')).toHaveText('2');
    await expect(grace.page.locator('.stat-average')).toHaveText('2');
    await expect(ada.page.locator('.stat-median')).toHaveText('2');
    await shot(ada.page, 'deck-5-custom-average');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});
