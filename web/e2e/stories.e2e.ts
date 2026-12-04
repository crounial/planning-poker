import { expect, test } from '@playwright/test';
import { shot, newPerson, signIn } from './support';

test('the facilitator can add two stories and the room estimates both', async ({ browser }) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);

  try {
    await signIn(ada.page, 'Ada');
    const create = ada.page.locator('app-create-room-form');
    await create.getByLabel('Room name').fill('Backlog lab');
    await create.getByRole('button', { name: 'Create room' }).click();
    await expect(ada.page.getByRole('heading', { level: 1, name: 'Backlog lab' })).toBeVisible();
    const code = (await ada.page.locator('.code-large').innerText()).trim();

    await signIn(grace.page, 'Grace', `/r/${code}`);
    await grace.page.getByRole('button', { name: 'Join room' }).click();
    await expect(grace.page.getByText('You are Grace (Voter)')).toBeVisible();

    await ada.page.getByRole('button', { name: '+ New' }).click();
    await ada.page.getByLabel('Title', { exact: true }).fill('Login page');
    await ada.page.getByRole('button', { name: 'Add story' }).click();
    await expect(ada.page.getByRole('dialog')).toBeHidden();
    await expect(ada.page.locator('app-story-list').getByText('Login page')).toBeVisible();
    await expect(grace.page.locator('app-story-list').getByText('Login page')).toBeVisible();
    await expect(grace.page.getByRole('button', { name: '+ New' })).toHaveCount(0);
    await expect(
      ada.page.locator('app-board').getByRole('heading', { name: 'Story 1' }),
    ).toBeVisible();
    await shot(ada.page, 'stories-1-backlog');

    await ada.page.getByRole('button', { name: '5', exact: true }).click();
    await grace.page.getByRole('button', { name: '5', exact: true }).click();
    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(ada.page.getByText('Consensus: everyone chose 5.')).toBeVisible();
    await expect(ada.page.locator('.story-row .story-estimate').first()).toContainText('5');
    await shot(ada.page, 'stories-2-first-estimated');

    await ada.page.locator('.story-row-main', { hasText: 'Login page' }).click();
    await ada.page.getByRole('button', { name: 'Estimate this story' }).click();
    await expect(
      ada.page.locator('app-board').getByRole('heading', { name: 'Login page' }),
    ).toBeVisible();
    await expect(
      grace.page.locator('app-board').getByRole('heading', { name: 'Login page' }),
    ).toBeVisible();
    await expect(ada.page.getByRole('button', { name: '5', exact: true })).toBeVisible();
    await expect(ada.page.getByText('0 of 2 have voted')).toBeVisible();
    // The finished story moves to Completed and still shows its estimate there.
    await expect(ada.page.locator('.story-row')).toHaveCount(1);
    await ada.page.getByRole('tab', { name: /^Completed/ }).click();
    await expect(ada.page.locator('.story-row').first()).toContainText('Story 1');
    await expect(ada.page.locator('.story-row').first()).toContainText('5');
    await ada.page.getByRole('tab', { name: /^Active/ }).click();
    await shot(ada.page, 'stories-3-second-current');

    await ada.page.getByRole('button', { name: '8', exact: true }).click();
    await grace.page.getByRole('button', { name: '8', exact: true }).click();
    await ada.page.getByRole('button', { name: 'Flip cards' }).click();
    await expect(ada.page.getByText('Consensus: everyone chose 8.')).toBeVisible();
    await expect(grace.page.getByText('Consensus: everyone chose 8.')).toBeVisible();
    await ada.page.getByRole('tab', { name: /^All/ }).click();
    await expect(ada.page.locator('.story-row').first()).toContainText('5');
    await expect(ada.page.locator('.story-row').nth(1)).toContainText('8');
    await shot(ada.page, 'stories-4-both-estimated');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});
