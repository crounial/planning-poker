import { expect, test } from '@playwright/test';
import { card, createRoom, dismissToken, joinRoom, newPerson, shot } from './support';

const DARK_BACKGROUND = 'rgb(20, 22, 29)';
const LIGHT_BACKGROUND = 'rgb(246, 247, 251)';

const html = (page: import('@playwright/test').Page) => page.locator('html');
const background = (page: import('@playwright/test').Page) =>
  page.evaluate(() => getComputedStyle(document.body).backgroundColor);

test('the theme follows the system by default and reacts live while on System', async ({
  browser,
}) => {
  const person = await newPerson(browser, 'dark');
  try {
    const { page } = person;
    await page.goto('/');
    const toggle = page.getByRole('group', { name: 'Colour theme' });
    await expect(toggle).toBeVisible();
    await expect(toggle.getByRole('button', { name: 'System' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await expect(html(page)).toHaveAttribute('data-theme', 'dark');
    expect(await background(page)).toBe(DARK_BACKGROUND);

    await page.emulateMedia({ colorScheme: 'light' });
    await expect(html(page)).toHaveAttribute('data-theme', 'light');
    expect(await background(page)).toBe(LIGHT_BACKGROUND);

    await page.emulateMedia({ colorScheme: 'dark' });
    await expect(html(page)).toHaveAttribute('data-theme', 'dark');
    expect(await page.evaluate(() => window.localStorage.length)).toBe(0);
  } finally {
    await person.context.close();
  }
});

test('a chosen theme is remembered across reloads, stores only the preference, and can return to System', async ({
  browser,
}) => {
  const person = await newPerson(browser, 'light');
  try {
    const { page } = person;
    await page.goto('/');
    const toggle = page.getByRole('group', { name: 'Colour theme' });

    await toggle.getByRole('button', { name: 'Dark' }).click();
    await expect(html(page)).toHaveAttribute('data-theme', 'dark');
    await expect(toggle.getByRole('button', { name: 'Dark' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );

    await page.reload();
    await expect(html(page)).toHaveAttribute('data-theme', 'dark');
    await expect(html(page)).toHaveAttribute('data-theme-preference', 'dark');
    await expect(toggle.getByRole('button', { name: 'Dark' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    expect(await background(page)).toBe(DARK_BACKGROUND);
    const stored = await page.evaluate(() => ({ ...window.localStorage }));
    expect(stored).toEqual({ 'pp-theme': 'dark' });

    // The system disagrees, but an explicit choice wins.
    await page.emulateMedia({ colorScheme: 'light' });
    await expect(html(page)).toHaveAttribute('data-theme', 'dark');

    await toggle.getByRole('button', { name: 'Light' }).click();
    await expect(html(page)).toHaveAttribute('data-theme', 'light');
    await page.emulateMedia({ colorScheme: 'dark' });
    await expect(html(page)).toHaveAttribute('data-theme', 'light');

    await toggle.getByRole('button', { name: 'System' }).click();
    await expect(html(page)).toHaveAttribute('data-theme', 'dark');
    expect(await page.evaluate(() => window.localStorage.length)).toBe(0);
    await page.reload();
    await expect(html(page)).toHaveAttribute('data-theme-preference', 'system');
  } finally {
    await person.context.close();
  }
});

test('the saved theme is applied before Angular starts, so there is no flash', async ({
  browser,
}) => {
  const person = await newPerson(browser, 'light');
  try {
    const { page } = person;
    await page.addInitScript(() => window.localStorage.setItem('pp-theme', 'dark'));
    // Keep the app from booting: only theme-init.js and the stylesheet can have set the theme.
    await page.route(/\/main[^/]*\.js(\?.*)?$/, (route) => route.abort());
    await page.goto('/');

    await expect(html(page)).toHaveAttribute('data-theme', 'dark');
    await expect(page.locator('app-theme-toggle')).toHaveCount(0);
    expect(await background(page)).toBe(DARK_BACKGROUND);
  } finally {
    await person.context.close();
  }
});

for (const scheme of ['light', 'dark'] as const) {
  test(`${scheme} theme screenshots: landing, an error, the board, and history`, async ({
    browser,
  }) => {
    const ada = await newPerson(browser, scheme);
    const grace = await newPerson(browser, scheme);
    try {
      await ada.page.goto('/');
      await expect(html(ada.page)).toHaveAttribute('data-theme', scheme);
      await shot(ada.page, `theme-${scheme}-1-landing`);

      await ada.page.goto('/r/ZZZZZZ');
      await expect(ada.page.getByText('Room not found')).toBeVisible();
      await shot(ada.page, `theme-${scheme}-2-not-found`);

      const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
      await dismissToken(ada.page);
      await joinRoom(grace.page, code, 'Grace');
      await dismissToken(grace.page);

      await card(ada.page, '5').click();
      await card(grace.page, '8').click();
      await ada.page.getByRole('button', { name: 'Reveal cards' }).click();
      await expect(ada.page.locator('.vote-card')).toHaveCount(2);
      await ada.page.getByRole('button', { name: 'Start' }).click();
      await shot(ada.page, `theme-${scheme}-3-board`);
      await shot(grace.page, `theme-${scheme}-4-voter`);

      await grace.page.goto(`/r/${code}`);
      await expect(html(grace.page)).toHaveAttribute('data-theme', scheme);
    } finally {
      await ada.context.close();
      await grace.context.close();
    }
  });
}
