import { Browser, BrowserContext, Page, expect } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';

const shotsDir = process.env['E2E_SHOTS_DIR'];

export type Scheme = 'light' | 'dark';

export async function shot(page: Page, name: string, fullPage = true): Promise<void> {
  if (shotsDir) {
    mkdirSync(shotsDir, { recursive: true });
    await page.screenshot({ path: join(shotsDir, `${name}.png`), fullPage });
  }
}

export async function newPerson(
  browser: Browser,
  colorScheme: Scheme = 'light',
  viewport?: { width: number; height: number },
): Promise<{ context: BrowserContext; page: Page }> {
  const context = await browser.newContext({ colorScheme, ...(viewport ? { viewport } : {}) });
  return { context, page: await context.newPage() };
}

/** Hides the one-time token panel so no token ends up in a screenshot. */
export async function dismissToken(page: Page): Promise<void> {
  const dismiss = page.getByRole('button', { name: 'Dismiss' });
  if (await dismiss.isVisible()) {
    await dismiss.click();
    await expect(page.getByText('Save your access token')).toBeHidden();
  }
}

/** Opens the Settings dialog (the facilitator) or the History dialog (everyone else). */
export async function openSettings(page: Page): Promise<void> {
  await page.locator('.settings-button').click();
  await expect(page.getByRole('dialog')).toBeVisible();
}

/** Closes the dialog from its Done button. Page content behind an open dialog is inert, so close it first. */
export async function closeSettings(page: Page): Promise<void> {
  await page.getByRole('dialog').getByRole('button', { name: 'Done', exact: true }).click();
  await expect(page.getByRole('dialog')).toBeHidden();
}

export function card(page: Page, label: string) {
  return page
    .getByRole('group', { name: 'Your card' })
    .getByRole('button', { name: label, exact: true });
}

export async function createRoom(page: Page, room: string, name: string): Promise<string> {
  await page.goto('/');
  const create = page.locator('app-create-room-form');
  await create.getByLabel('Room name').fill(room);
  await create.getByLabel('Your name').fill(name);
  await create.getByRole('button', { name: 'Create room' }).click();
  await expect(page.getByRole('heading', { level: 1, name: room })).toBeVisible();
  return (await page.locator('.code-large').innerText()).trim();
}

export async function joinRoom(page: Page, code: string, name: string): Promise<void> {
  await page.goto(`/r/${code}`);
  await page.getByLabel('Your name').fill(name);
  await page.getByRole('button', { name: 'Join room' }).click();
  await expect(page.getByText(`You are ${name} (Voter)`)).toBeVisible();
}

/** WCAG 2 relative luminance and contrast ratio for #rrggbb colours. */
export function contrast(foreground: string, background: string): number {
  const luminance = (hex: string): number => {
    const value = hex.replace('#', '');
    const [r, g, b] = [0, 2, 4].map((i) => {
      const channel = parseInt(value.slice(i, i + 2), 16) / 255;
      return channel <= 0.03928 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
    });
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  };
  const [lighter, darker] = [luminance(foreground), luminance(background)].sort((a, b) => b - a);
  return (lighter + 0.05) / (darker + 0.05);
}
