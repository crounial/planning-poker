import { Browser, BrowserContext, Page, expect, test } from '@playwright/test';
import { mkdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { openSettings } from './support';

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

test('history keeps both rounds, and a closed room stays readable and exportable', async ({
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
    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(ada.page.locator('.vote-card')).toHaveText(['5', '8']);

    await ada.page.getByRole('button', { name: 'Re-vote' }).click();
    await expect(ada.page.getByText('0 of 2 have voted')).toBeVisible();
    await card(ada.page, '5').click();
    await card(grace.page, '5').click();
    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(ada.page.locator('.consensus-full')).toContainText('everyone chose 5');

    // History, export and Close room are in the dialog behind Settings (History for everyone else).
    await openSettings(ada.page);
    await openSettings(grace.page);
    const adaHistory = ada.page.locator('app-room-history');
    const graceHistory = grace.page.locator('app-room-history');
    await expect(adaHistory.getByRole('heading', { name: 'Round 1' })).toBeVisible();
    await expect(adaHistory.getByRole('heading', { name: 'Round 2' })).toBeVisible();
    await expect(adaHistory.getByRole('region', { name: 'Round 1' })).toContainText('5');
    await expect(adaHistory.getByRole('region', { name: 'Round 1' })).toContainText('8');
    await expect(adaHistory.getByRole('region', { name: 'Round 2' })).toContainText('Agreed: 5');
    await expect(graceHistory.getByRole('heading', { name: 'Round 2' })).toBeVisible();
    await expect(grace.page.getByRole('button', { name: 'Download CSV' })).toHaveCount(0);
    await expect(grace.page.getByRole('button', { name: 'Close room' })).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Download CSV' })).toBeVisible();
    await shot(ada.page, 'history-1-rounds');

    const csvDownload = ada.page.waitForEvent('download');
    await ada.page.getByRole('button', { name: 'Download CSV' }).click();
    const csv = await csvDownload;
    expect(csv.suggestedFilename()).toBe(`planning-poker-${code}.csv`);
    const csvPath = await csv.path();
    expect(csvPath).toBeTruthy();
    const csvBytes = readFileSync(csvPath!);
    expect(csvBytes[0]).toBe(0xef);
    expect(csvBytes[1]).toBe(0xbb);
    expect(csvBytes[2]).toBe(0xbf);
    const csvText = csvBytes.toString('utf8');
    expect(csvText).toContain('RoomCode');
    expect(csvText).toContain(code);
    expect(csvText).toContain('Story 1');
    expect(csvText).toContain('\r\n');

    const jsonDownload = ada.page.waitForEvent('download');
    await ada.page.getByRole('button', { name: 'Download JSON' }).click();
    const json = await jsonDownload;
    expect(json.suggestedFilename()).toBe(`planning-poker-${code}.json`);
    const jsonText = readFileSync((await json.path())!, 'utf8');
    const exported = JSON.parse(jsonText) as { stories: unknown[] };
    expect(exported.stories.length).toBeGreaterThan(0);

    await ada.page.getByRole('button', { name: 'Close room' }).click();
    await expect(ada.page.getByText('The room was closed')).toBeVisible();
    await expect(ada.page.locator('.badge')).toContainText('Closed');
    await expect(grace.page.locator('.badge')).toContainText('Closed');
    await expect(adaHistory.getByRole('heading', { name: 'Round 2' })).toBeVisible();
    await expect(ada.page.getByRole('button', { name: 'Close room' })).toHaveCount(0);
    await expect(ada.page.getByRole('button', { name: 'Download CSV' })).toBeVisible();

    const afterClose = ada.page.waitForEvent('download');
    await ada.page.getByRole('button', { name: 'Download CSV' }).click();
    const closedCsv = await afterClose;
    expect(closedCsv.suggestedFilename()).toBe(`planning-poker-${code}.csv`);
    await shot(ada.page, 'history-2-closed');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});
