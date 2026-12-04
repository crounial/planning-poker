import { expect, test } from '@playwright/test';
import { shot, newPerson, signIn } from './support';

test('an observer can watch but cannot vote, reveal, or start a re-vote', async ({ browser }) => {
  const ada = await newPerson(browser);
  const grace = await newPerson(browser);
  const linus = await newPerson(browser);

  try {
    await signIn(ada.page, 'Ada');
    const create = ada.page.locator('app-create-room-form');
    await create.getByLabel('Room name').fill('Sprint 42');
    await create.getByRole('button', { name: 'Create room' }).click();
    await expect(ada.page.getByRole('heading', { level: 1, name: 'Sprint 42' })).toBeVisible();
    const code = (await ada.page.locator('.code-large').innerText()).trim();

    await signIn(grace.page, 'Grace', `/r/${code}`);
    await grace.page.getByRole('button', { name: 'Join room' }).click();
    await expect(grace.page.getByText('You are Grace (Voter)')).toBeVisible();

    await signIn(linus.page, 'Linus', `/r/${code}`);
    await linus.page.getByRole('radio', { name: 'Observer' }).check();
    await linus.page.getByRole('button', { name: 'Join room' }).click();
    await expect(linus.page.getByText('You are Linus (Observer)')).toBeVisible();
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
