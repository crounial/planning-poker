import AxeBuilder from '@axe-core/playwright';
import { Page, expect, test } from '@playwright/test';
import {
  card,
  closeSettings,
  contrast,
  createRoom,
  dismissToken,
  joinRoom,
  newPerson,
  openSettings,
  type Scheme,
} from './support';

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

async function audit(page: Page, where: string): Promise<void> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  const problems = results.violations.map((violation) => ({
    where,
    rule: violation.id,
    help: violation.help,
    targets: violation.nodes.map((node) => node.target.join(' ')),
  }));
  expect(problems).toEqual([]);
}

for (const scheme of ['light', 'dark'] as const) {
  test(`every screen passes the automated WCAG 2.2 AA checks in the ${scheme} theme`, async ({
    browser,
  }) => {
    const ada = await newPerson(browser, scheme);
    const grace = await newPerson(browser, scheme);
    const linus = await newPerson(browser, scheme);
    try {
      await ada.page.goto('/');
      await expect(ada.page.getByRole('heading', { level: 1 })).toBeVisible();
      await audit(ada.page, 'landing');

      await ada.page.goto('/r/ZZZZZZ');
      await expect(ada.page.getByText('Room not found')).toBeVisible();
      await audit(ada.page, 'room not found');

      const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
      await audit(ada.page, 'new room with the token notice');
      await dismissToken(ada.page);
      await audit(ada.page, 'board, voting');

      await grace.page.goto(`/r/${code}`);
      await expect(grace.page.getByRole('button', { name: 'Join room' })).toBeVisible();
      await audit(grace.page, 'join form');
      await grace.page.getByRole('button', { name: 'Join room' }).click();
      await expect(grace.page.getByText('Enter the name others will see')).toBeVisible();
      await audit(grace.page, 'join form with errors');
      await grace.page.getByLabel('Your name').fill('Grace');
      await grace.page.getByRole('button', { name: 'Join room' }).click();
      await expect(grace.page.getByText('You are Grace (Voter)')).toBeVisible();
      await dismissToken(grace.page);

      await linus.page.goto(`/r/${code}`);
      await linus.page.getByLabel('Your name').fill('Linus');
      await linus.page.getByLabel('Observer').check();
      await linus.page.getByRole('button', { name: 'Join room' }).click();
      await expect(linus.page.getByText('You are Linus (Observer)')).toBeVisible();
      await dismissToken(linus.page);

      await card(ada.page, '5').click();
      await card(grace.page, '8').click();
      await audit(grace.page, 'voter, card picked');
      await audit(linus.page, 'observer');
      await ada.page.getByRole('button', { name: 'Reset timer' }).click();
      await expect(ada.page.locator('.players-head .timer-clock')).toContainText(/00:0/);
      await audit(ada.page, 'timer running');
      await ada.page.getByRole('button', { name: 'Flip cards' }).click();
      await expect(ada.page.locator('.vote-card')).toHaveCount(2);
      await audit(ada.page, 'facilitator, revealed with history');
      await audit(grace.page, 'voter, revealed');

      await openSettings(ada.page);
      await expect(ada.page.getByRole('heading', { name: 'Settings' })).toBeVisible();
      await audit(ada.page, 'settings dialog with room history');
      await closeSettings(ada.page);
      await openSettings(grace.page);
      await expect(grace.page.getByRole('heading', { name: 'Room history' })).toBeVisible();
      await audit(grace.page, 'history dialog for a voter');
      await closeSettings(grace.page);

      await ada.page.getByRole('button', { name: 'Re-vote' }).click();
      await ada.page.getByRole('button', { name: '+ New' }).click();
      await audit(ada.page, 'new story dialog');
      await ada.page.getByLabel('Title', { exact: true }).fill('Login page');
      await ada.page.getByRole('button', { name: 'Add story' }).click();
      await expect(ada.page.getByRole('dialog')).toBeHidden();
      await expect(ada.page.locator('app-story-list').getByText('Login page')).toBeVisible();
      await audit(ada.page, 'backlog with two stories');

      await ada.page.getByRole('tab', { name: /^Completed/ }).click();
      await audit(ada.page, 'backlog, Completed tab');
      await ada.page.getByRole('tab', { name: /^All/ }).click();
      for (let i = 3; i <= 30; i++) {
        const added = await ada.context.request.post(`/api/rooms/${code}/stories`, {
          data: { title: `Story ${i}` },
        });
        expect(added.ok()).toBe(true);
      }
      await expect(ada.page.getByRole('tab', { name: /^All/ })).toContainText('30');
      await audit(ada.page, 'backlog with 30 stories');
      await ada.page
        .locator('.story-viewport')
        .evaluate((element) => element.scrollTo({ top: element.scrollHeight }));
      await expect(ada.page.locator('.story-viewport').getByText('Story 30')).toBeVisible();
      await audit(ada.page, 'backlog with 30 stories, scrolled to the end');
      await audit(grace.page, 'voter, backlog with 30 stories');

      await openSettings(ada.page);
      await ada.page.getByRole('button', { name: 'Close room' }).click();
      await closeSettings(ada.page);
      await expect(ada.page.getByText('The room was closed')).toBeVisible();
      await audit(ada.page, 'closed room');

      if (scheme === 'dark') {
        // An explicit Light choice on a dark system must pass too.
        await ada.page
          .getByRole('group', { name: 'Colour theme' })
          .getByRole('button', { name: 'Light' })
          .click();
        await expect(ada.page.locator('html')).toHaveAttribute('data-theme', 'light');
        await audit(ada.page, 'closed room, Light chosen on a dark system');
      }
    } finally {
      await ada.context.close();
      await grace.context.close();
      await linus.context.close();
    }
  });
}

for (const scheme of ['light', 'dark'] as const) {
  test(`the narrow (phone) layout passes the automated checks in the ${scheme} theme`, async ({
    browser,
  }) => {
    const phone = { width: 390, height: 844 };
    const ada = await newPerson(browser, scheme, phone);
    const grace = await newPerson(browser, scheme, phone);
    try {
      const code = await createRoom(ada.page, 'Sprint 42', 'Ada');
      await dismissToken(ada.page);
      await joinRoom(grace.page, code, 'Grace');
      await dismissToken(grace.page);
      await card(grace.page, '8').click();
      await audit(ada.page, 'phone, facilitator voting');
      await audit(grace.page, 'phone, voter');
      await card(ada.page, '5').click();
      await ada.page.getByRole('button', { name: 'Flip cards' }).click();
      await expect(ada.page.locator('.vote-card')).toHaveCount(2);
      await audit(ada.page, 'phone, revealed');
      await openSettings(ada.page);
      await audit(ada.page, 'phone, settings dialog');
    } finally {
      await ada.context.close();
      await grace.context.close();
    }
  });
}

// The colours axe cannot judge: borders of controls, status dots, and focus rings need 3:1 (WCAG 1.4.11).
for (const scheme of ['light', 'dark'] as const satisfies readonly Scheme[]) {
  test(`the ${scheme} palette meets AA for text and 3:1 for control borders`, async ({
    browser,
  }) => {
    const person = await newPerson(browser, scheme);
    try {
      await person.page.goto('/');
      const token = (name: string) =>
        person.page.evaluate(
          (variable) =>
            getComputedStyle(document.documentElement).getPropertyValue(variable).trim(),
          `--${name}`,
        );
      const text: [string, string][] = [
        ['text', 'bg'],
        ['text', 'surface'],
        ['muted', 'bg'],
        ['muted', 'surface'],
        ['muted', 'ok-bg'],
        ['accent', 'bg'],
        ['accent', 'surface'],
        ['accent-text', 'accent'],
        ['danger-text', 'danger-bg'],
        ['danger-text', 'surface'],
        ['text', 'ok-bg'],
        ['text', 'danger-bg'],
      ];
      const graphics: [string, string][] = [
        ['control-border', 'bg'],
        ['control-border', 'surface'],
        ['online', 'bg'],
        ['online', 'surface'],
        ['online', 'ok-bg'],
        ['danger-border', 'danger-bg'],
        ['danger-border', 'bg'],
        ['danger-border', 'surface'],
        ['accent', 'bg'],
      ];
      // Avatars carry white initials on one of eight tones.
      const tones = await person.page.evaluate(() =>
        Array.from({ length: 8 }, (_, tone) => {
          const probe = document.createElement('span');
          probe.className = `avatar avatar-tone-${tone}`;
          document.body.append(probe);
          const style = getComputedStyle(probe);
          const toHex = (rgb: string) =>
            '#' +
            (rgb.match(/\d+/g) ?? [])
              .slice(0, 3)
              .map((n) => Number(n).toString(16).padStart(2, '0'))
              .join('');
          const result = { back: toHex(style.backgroundColor), fore: toHex(style.color) };
          probe.remove();
          return result;
        }),
      );
      for (const [index, tone] of tones.entries()) {
        expect(contrast(tone.fore, tone.back), `avatar tone ${index}`).toBeGreaterThanOrEqual(4.5);
      }
      for (const [foreground, back] of text) {
        expect(
          contrast(await token(foreground), await token(back)),
          `${foreground} on ${back}`,
        ).toBeGreaterThanOrEqual(4.5);
      }
      for (const [foreground, back] of graphics) {
        expect(
          contrast(await token(foreground), await token(back)),
          `${foreground} on ${back}`,
        ).toBeGreaterThanOrEqual(3);
      }
    } finally {
      await person.context.close();
    }
  });
}
