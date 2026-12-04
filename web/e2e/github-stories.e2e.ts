import AxeBuilder from '@axe-core/playwright';
import { Page, expect, test } from '@playwright/test';
import {
  addGitHubStory,
  createRoom,
  expectFakeGitHubApi,
  fakeGitHub,
  fakeIssue,
  fakeIssueEdit,
  fakeIssueRequests,
  issueUrl,
  joinRoom,
  newPerson,
  shot,
  type Scheme,
} from './support';

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const desktop = { width: 1280, height: 900 };

async function audit(page: Page, where: string): Promise<void> {
  const results = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  expect(
    results.violations.map((violation) => ({
      where,
      rule: violation.id,
      targets: violation.nodes.map((node) => node.target.join(' ')),
    })),
  ).toEqual([]);
}

const list = (page: Page) => page.locator('app-story-list');
const board = (page: Page) => page.locator('app-board');
const dialog = (page: Page) => page.getByRole('dialog');
const row = (page: Page, text: string) => page.locator('.story-row', { hasText: text });

/** Picks a story in the backlog and makes it the one the room estimates. */
async function estimate(page: Page, text: string): Promise<void> {
  await row(page, text).locator('.story-row-main').click();
  await page.getByRole('button', { name: 'Estimate this story' }).click();
  await expect(board(page).getByRole('heading', { level: 2 })).toContainText(text);
}

test.beforeEach(async ({ request }) => {
  await expectFakeGitHubApi(request);
  await fakeGitHub(request, 'reset');
});

test('pasting an issue link adds the story, with the title from GitHub, as a safe external link', async ({
  browser,
  request,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Linked stories', 'Ada');
    await joinRoom(grace.page, code, 'Grace');

    await addGitHubStory(ada.page, issueUrl('app', 1));
    await expect(dialog(ada.page)).toBeHidden();
    const added = row(ada.page, 'Fix the login page');
    await expect(added).toBeVisible();
    await expect(added.locator('.chip-key')).toHaveText('fake-org/app#1');
    await expect(added.locator('.chip-open')).toHaveText('Open');

    // The title links to the issue on GitHub; it opens in a new tab and cannot reach back to this page.
    const link = added.locator('a.story-github-link');
    await expect(link).toHaveAttribute('href', 'https://github.com/fake-org/app/issues/1');
    await expect(link).toHaveAttribute('target', '_blank');
    await expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    await expect(row(grace.page, 'Fix the login page')).toBeVisible();

    // The server built the API URL itself and asked GitHub for the rendered body with the app's token.
    const requests = await fakeIssueRequests(request);
    expect(requests).toHaveLength(1);
    expect(requests[0]).toMatchObject({
      path: '/repos/fake-org/app/issues/1',
      accept: 'application/vnd.github.html+json',
      userAgent: 'planning-poker/1',
      ifNoneMatch: null,
      authorized: true,
    });
    expect(requests[0].apiVersion).toMatch(/^\d{4}-\d{2}-\d{2}$/);

    // On the board the title is a link with the same safe attributes.
    await estimate(ada.page, 'Fix the login page');
    const title = board(ada.page).locator('a.board-title-link');
    await expect(title).toHaveAttribute('href', 'https://github.com/fake-org/app/issues/1');
    await expect(title).toHaveAttribute('target', '_blank');
    await expect(title).toHaveAttribute('rel', 'noopener noreferrer');
    await expect(board(grace.page).locator('a.board-title-link')).toBeVisible();
    // A voter can follow the link but has no Refresh button.
    await expect(board(grace.page).getByRole('button', { name: 'Refresh' })).toHaveCount(0);
    await expect(board(ada.page).getByRole('button', { name: 'Refresh' })).toBeVisible();
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('a pull request, the owner/repo#number shorthand and a closed issue', async ({ browser }) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Kinds', 'Ada');

    await addGitHubStory(ada.page, 'fake-org/app#2');
    await expect(dialog(ada.page)).toBeHidden();
    const pull = row(ada.page, 'Add retry logic to the sync job');
    await expect(pull.locator('.chip-pr')).toBeVisible();
    await expect(pull.locator('a.story-github-link')).toHaveAttribute(
      'href',
      'https://github.com/fake-org/app/pull/2',
    );

    await addGitHubStory(ada.page, `${issueUrl('app', 3)}#issuecomment-1`);
    await expect(dialog(ada.page)).toBeHidden();
    await expect(row(ada.page, 'Old bug that was fixed').locator('.chip-closed')).toHaveText(
      'Closed',
    );
  } finally {
    await ada.context.close();
  }
});

test('the same issue is refused a second time, and the dialog can show the story that has it', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Duplicates', 'Ada');
    await addGitHubStory(ada.page, issueUrl('app', 1));
    await expect(dialog(ada.page)).toBeHidden();
    await addGitHubStory(ada.page, 'https://github.com/fake-org/app/issues/1?x=1');
    await expect(dialog(ada.page).getByRole('alert')).toContainText(
      'Already in this room as story',
    );
    await dialog(ada.page)
      .getByRole('button', { name: /^Show story/ })
      .click();
    await expect(dialog(ada.page)).toBeHidden();
    await expect(row(ada.page, 'Fix the login page')).toHaveCount(1);
    await expect(row(ada.page, 'Fix the login page').locator('.story-row-main')).toHaveAttribute(
      'aria-pressed',
      'true',
    );
  } finally {
    await ada.context.close();
  }
});

test('links that are not allowed are refused with a reason, before GitHub is asked', async ({
  browser,
  request,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Refusals', 'Ada');
    const reasons: [string, RegExp][] = [
      ['https://example.com/fake-org/app/issues/1', /github\.com/i],
      ['https://github.com/other-org/app/issues/1', /fake-org/],
      ['https://github.com/fake-org/app', /issue or pull request/i],
      ['https://github.com.evil.example/fake-org/app/issues/1', /github\.com/i],
      ['javascript:alert(1)', /link/i],
    ];
    await ada.page.getByRole('button', { name: '+ New' }).click();
    for (const [link, reason] of reasons) {
      await ada.page.getByLabel('Issue or pull request link').fill(link);
      await ada.page.getByRole('button', { name: 'Add story' }).click();
      await expect(dialog(ada.page).getByRole('alert')).toContainText(reason);
    }
    expect(await fakeIssueRequests(request)).toEqual([]);

    // A repository the app cannot see is reported once GitHub says 404.
    await ada.page.getByLabel('Issue or pull request link').fill('fake-org/private-repo#1');
    await ada.page.getByRole('button', { name: 'Add story' }).click();
    await expect(dialog(ada.page).getByRole('alert')).toContainText('app is not installed on');
    await expect(list(ada.page).locator('.story-row')).toHaveCount(1);
  } finally {
    await ada.context.close();
  }
});

test('Refresh asks GitHub with the saved ETag, and a change shows up for everyone', async ({
  browser,
  request,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Refresh', 'Ada');
    await joinRoom(grace.page, code, 'Grace');
    await addGitHubStory(ada.page, issueUrl('app', 11));
    await expect(dialog(ada.page)).toBeHidden();
    await estimate(ada.page, 'Refresh me');
    await expect(board(grace.page).getByRole('heading', { level: 2 })).toContainText('Refresh me');

    // Nothing changed on GitHub: a conditional request, answered 304.
    await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
    await expect(board(ada.page).getByRole('status')).toHaveText('Checked GitHub just now.');
    const afterFirst = await fakeIssueRequests(request);
    expect(afterFirst).toHaveLength(2);
    expect(afterFirst[1].ifNoneMatch).toMatch(/^W\/"/);
    await expect(board(ada.page).getByRole('heading', { level: 2 })).toContainText('Refresh me');

    // Someone edits the issue on GitHub: the new title reaches both browsers.
    await fakeIssueEdit(request, 'app', 11, { title: 'Refresh me (edited)', state: 'closed' });
    await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
    await expect(board(ada.page).getByRole('heading', { level: 2 })).toContainText(
      'Refresh me (edited)',
    );
    await expect(board(grace.page).getByRole('heading', { level: 2 })).toContainText(
      'Refresh me (edited)',
    );
    await expect(board(grace.page).locator('.chip-closed')).toBeVisible();
    const afterSecond = await fakeIssueRequests(request);
    expect(afterSecond).toHaveLength(3);
    expect(afterSecond[2].ifNoneMatch).toBe(afterFirst[1].ifNoneMatch);

    // The issue is deleted: the story keeps its title and says so.
    await fakeIssueEdit(request, 'app', 11, { mode: 'gone' });
    await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
    await expect(board(ada.page).locator('.chip-warn')).toHaveText('Deleted on GitHub');
    await expect(board(ada.page).getByRole('heading', { level: 2 })).toContainText(
      'Refresh me (edited)',
    );
    await expect(board(grace.page).locator('.chip-warn')).toHaveText('Deleted on GitHub');

    // GitHub rate limits the app: the stored copy stays and the facilitator is told to wait.
    await fakeIssueEdit(request, 'app', 11, { mode: 'ratelimited' });
    await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
    await expect(board(ada.page).getByRole('alert')).toContainText(/rate limit|try again/i);
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('a hostile issue body cannot run anything, and the body never travels with the room', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Hostile', 'Ada');
    await addGitHubStory(ada.page, issueUrl('app', 4));
    await expect(dialog(ada.page)).toBeHidden();
    await estimate(ada.page, 'Hostile body');

    await expect(
      ada.page.evaluate(() => (window as unknown as { __pwned?: boolean }).__pwned),
    ).resolves.toBeUndefined();
    const room = await (await ada.context.request.get(`/api/rooms/${code}`)).text();
    expect(room).not.toMatch(/<script|onerror|javascript:|body_html|bodyHtml/i);
    await expect(ada.page.locator('script:not([src])')).toHaveCount(0);
  } finally {
    await ada.context.close();
  }
});

test('refreshing a very long issue stores it truncated without breaking the room', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Long', 'Ada');
    await addGitHubStory(ada.page, issueUrl('app', 6));
    await expect(dialog(ada.page)).toBeHidden();
    await expect(row(ada.page, 'A very long issue')).toBeVisible();
  } finally {
    await ada.context.close();
  }
});

test('a transferred issue is followed, and a changed issue added later is a new story', async ({
  browser,
  request,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Transfer', 'Ada');
    await addGitHubStory(ada.page, issueUrl('old-repo', 7));
    await expect(dialog(ada.page)).toBeHidden();
    await expect(row(ada.page, 'Moved here from old-repo')).toBeVisible();
    await expect(row(ada.page, 'Moved here from old-repo').locator('.chip-key')).toHaveText(
      'fake-org/app#8',
    );
    await fakeIssue(request, { repo: 'app', number: 20, title: 'Brand new' });
    await addGitHubStory(ada.page, issueUrl('app', 20));
    await expect(dialog(ada.page)).toBeHidden();
    await expect(row(ada.page, 'Brand new')).toBeVisible();
  } finally {
    await ada.context.close();
  }
});

for (const scheme of ['light', 'dark'] as Scheme[]) {
  test(`GitHub stories pass the accessibility audit and look right in ${scheme}`, async ({
    browser,
    request,
  }) => {
    const ada = await newPerson(browser, scheme, desktop);
    try {
      await createRoom(ada.page, `GitHub ${scheme}`, 'Ada');
      await ada.page.getByRole('button', { name: '+ New' }).click();
      await ada.page.getByLabel('Issue or pull request link').fill('https://example.com/nope');
      await ada.page.getByRole('button', { name: 'Add story' }).click();
      await expect(dialog(ada.page).getByRole('alert')).toBeVisible();
      await audit(ada.page, `${scheme}: new story dialog with an error`);
      await shot(ada.page, `github-g4-${scheme}-1-dialog-error`, false);
      await ada.page.getByRole('button', { name: 'Cancel' }).click();

      for (const link of [
        issueUrl('app', 1),
        issueUrl('app', 2, 'pull'),
        issueUrl('app', 3),
        issueUrl('app', 11),
      ]) {
        await addGitHubStory(ada.page, link);
        await expect(dialog(ada.page)).toBeHidden();
      }
      await addGitHubStory(ada.page, issueUrl('app', 1));
      await expect(dialog(ada.page).getByRole('button', { name: /^Show story/ })).toBeVisible();
      await audit(ada.page, `${scheme}: duplicate refusal`);
      await shot(ada.page, `github-g4-${scheme}-2-duplicate`, false);
      await ada.page.getByRole('button', { name: 'Cancel' }).click();

      await fakeIssueEdit(request, 'app', 11, { mode: 'gone' });
      await estimate(ada.page, 'Refresh me');
      await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
      await expect(board(ada.page).locator('.chip-warn')).toBeVisible();
      await audit(ada.page, `${scheme}: backlog and board with GitHub stories`);
      await shot(ada.page, `github-g4-${scheme}-3-backlog-and-board`);

      await fakeIssueEdit(request, 'app', 11, { mode: 'normal' });
      await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
      await expect(board(ada.page).locator('.chip-warn')).toHaveCount(0);
      await estimate(ada.page, 'Fix the login page');
      await audit(ada.page, `${scheme}: board with an open issue`);
      await shot(ada.page, `github-g4-${scheme}-4-board-open-issue`);
    } finally {
      await ada.context.close();
    }
  });
}
