import AxeBuilder from '@axe-core/playwright';
import { Page, expect, test } from '@playwright/test';
import {
  addGitHubStory,
  createRoom,
  expectFakeGitHubApi,
  fakeGitHub,
  fakeIssueEdit,
  issueUrl,
  joinRoom,
  newPerson,
  shot,
  type Scheme,
} from './support';

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const desktop = { width: 1280, height: 900 };
const phone = { width: 390, height: 844 };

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

const board = (page: Page) => page.locator('app-board');
const region = (page: Page) => board(page).getByRole('region', { name: 'Issue description' });
const toggle = (page: Page) => board(page).locator('.issue-toggle');
const dialog = (page: Page) => page.getByRole('dialog');

/** Adds the fixture issue as a story and makes it the one on the board. */
async function openIssue(page: Page, repo: string, number: number, title: string): Promise<void> {
  await addGitHubStory(page, issueUrl(repo, number));
  await expect(dialog(page)).toBeHidden();
  const row = page.locator('.story-row', { hasText: title });
  await row.locator('.story-row-main').click();
  await page.getByRole('button', { name: 'Estimate this story' }).click();
  await expect(board(page).getByRole('heading', { level: 2 })).toContainText(title);
}

test.beforeEach(async ({ request }) => {
  await expectFakeGitHubApi(request);
  await fakeGitHub(request, 'reset');
});

test('everyone in the room sees the same description under the linked title', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  const linus = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Shared body', 'Ada');
    await joinRoom(grace.page, code, 'Grace');
    await joinRoom(linus.page, code, 'Linus');

    await openIssue(ada.page, 'app', 1, 'Fix the login page');

    for (const person of [ada, grace, linus]) {
      const text = region(person.page);
      await expect(text.getByRole('heading', { name: 'Goal' })).toBeVisible();
      await expect(text).toContainText('Make the login page work on phones.');
      // Links inside the description open elsewhere and cannot reach back to the room.
      const spec = text.getByRole('link', { name: 'the spec' });
      await expect(spec).toHaveAttribute('href', 'https://example.com/spec');
      await expect(spec).toHaveAttribute('target', '_blank');
      await expect(spec).toHaveAttribute('rel', /noopener/);
      await expect(spec).toHaveAttribute('rel', /noreferrer/);
      await expect(
        board(person.page).getByRole('link', { name: /View on GitHub/ }),
      ).toHaveAttribute('href', 'https://github.com/fake-org/app/issues/1');
    }
    // Only the facilitator may refresh.
    await expect(board(ada.page).getByRole('button', { name: 'Refresh' })).toBeVisible();
    await expect(board(grace.page).getByRole('button', { name: 'Refresh' })).toHaveCount(0);
    await expect(board(linus.page).getByRole('button', { name: 'Refresh' })).toHaveCount(0);

    // Reading is the server's own copy: the room never asked GitHub again for it.
    const requests = await ada.page.request.get('http://127.0.0.1:5090/__control/issue-requests');
    expect(await requests.json()).toHaveLength(1);
  } finally {
    await ada.context.close();
    await grace.context.close();
    await linus.context.close();
  }
});

test('a refresh that changes the description reaches every browser, and an unchanged one costs no download', async ({
  browser,
  request,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Body refresh', 'Ada');
    await joinRoom(grace.page, code, 'Grace');
    await openIssue(ada.page, 'app', 11, 'Refresh me');
    await expect(region(grace.page)).toContainText('First version of the description.');

    const bodyRequests: string[] = [];
    grace.page.on('request', (r) => {
      if (r.url().endsWith('/body')) bodyRequests.push(r.url());
    });

    // Nothing changed on GitHub: the description is not downloaded again.
    await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
    await expect(board(ada.page).getByRole('status')).toHaveText('Checked GitHub just now.');
    await grace.page.waitForTimeout(500);
    expect(bodyRequests).toEqual([]);

    await fakeIssueEdit(request, 'app', 11, {
      bodyHtml: '<p>Second version, with <em>more</em>.</p>',
    });
    await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
    await expect(region(ada.page)).toContainText('Second version, with more.');
    await expect(region(grace.page)).toContainText('Second version, with more.');
    await expect(region(grace.page)).not.toContainText('First version');
    expect(bodyRequests).toHaveLength(1);

    // The answer carries the body version as its ETag, and may be kept privately but must be revalidated. (xUnit
    // covers If-None-Match: these browser contexts intercept requests, which switches the HTTP cache off.)
    const answer = grace.page.waitForResponse((r) => r.url().endsWith('/body'));
    await grace.page.reload();
    const headers = (await answer).headers();
    expect(headers['etag']).toBe('"2"');
    expect(headers['cache-control']).toMatch(/no-cache/);
    expect(headers['cache-control']).toMatch(/private/);
    await expect(region(grace.page)).toContainText('Second version');

    // The issue is deleted: the description goes for everyone, the title stays.
    await fakeIssueEdit(request, 'app', 11, { mode: 'gone' });
    await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
    await expect(region(grace.page)).toContainText('deleted on GitHub');
    await expect(region(grace.page)).not.toContainText('Second version');
    await expect(board(grace.page).getByRole('heading', { level: 2 })).toContainText('Refresh me');

    // It comes back.
    await fakeIssueEdit(request, 'app', 11, { mode: 'normal' });
    await board(ada.page).getByRole('button', { name: 'Refresh' }).click();
    await expect(region(grace.page)).toContainText('Second version');
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('a hostile description cannot run anything, and images are links to GitHub', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Hostile body', 'Ada');
    const errors: string[] = [];
    ada.page.on('pageerror', (error) => errors.push(error.message));
    ada.page.on('dialog', (d) => {
      errors.push(`dialog: ${d.message()}`);
      void d.dismiss();
    });

    await openIssue(ada.page, 'app', 4, 'Hostile body');
    await expect(region(ada.page)).toContainText('Hello');
    await expect(region(ada.page)).toContainText('styled');
    expect(
      await region(ada.page).evaluate(
        (el) => el.querySelectorAll('script,iframe,svg,img,form,input').length,
      ),
    ).toBe(0);
    expect(
      await ada.page.evaluate(() => (window as unknown as { __pwned?: boolean }).__pwned),
    ).toBeUndefined();
    expect(
      await region(ada.page).evaluate(
        (el) => el.querySelectorAll('[onclick],[onerror],[style]').length,
      ),
    ).toBe(0);
    expect(errors).toEqual([]);

    // Images are placeholders: a link to the issue, with the picture's description.
    await addGitHubStory(ada.page, issueUrl('app', 5));
    await expect(dialog(ada.page)).toBeHidden();
    await ada.page
      .locator('.story-row', { hasText: 'Task list, table and image' })
      .locator('.story-row-main')
      .click();
    await ada.page.getByRole('button', { name: 'Estimate this story' }).click();
    const image = region(ada.page).getByRole('link', {
      name: /Image \(Login screen\): open on GitHub/,
    });
    await expect(image).toHaveAttribute('href', 'https://github.com/fake-org/app/issues/5');
    await expect(image).toHaveAttribute('target', '_blank');
    expect(await region(ada.page).locator('img').count()).toBe(0);

    // Task-list boxes are text with a name, and wide tables scroll inside the panel.
    await expect(region(ada.page).getByRole('img', { name: 'Done', exact: true })).toHaveCount(1);
    await expect(region(ada.page).getByRole('img', { name: 'Not done' })).toHaveCount(1);
    await expect(region(ada.page).getByRole('table')).toBeVisible();
  } finally {
    await ada.context.close();
  }
});

test('the description can be scrolled and collapsed from the keyboard, and a long one says it was cut', async ({
  browser,
}) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Keyboard body', 'Ada');
    await openIssue(ada.page, 'app', 6, 'A very long issue');
    await expect(region(ada.page)).toContainText('Paragraph 1 of');
    await expect(region(ada.page)).toContainText('only the first part is shown');

    // The panel is a focus stop of its own, so the keyboard can scroll it.
    const panel = region(ada.page);
    const box = await panel.boundingBox();
    expect(box!.height).toBeLessThanOrEqual(desktop.height * 0.4 + 40);
    await panel.focus();
    await expect(panel).toBeFocused();
    expect(await panel.evaluate((el) => el.scrollTop)).toBe(0);
    await ada.page.keyboard.press('PageDown');
    await expect.poll(() => panel.evaluate((el) => el.scrollTop)).toBeGreaterThan(0);

    // Collapse and expand with Enter on the toggle.
    await toggle(ada.page).focus();
    await expect(toggle(ada.page)).toHaveAttribute('aria-expanded', 'true');
    await ada.page.keyboard.press('Enter');
    await expect(toggle(ada.page)).toHaveAttribute('aria-expanded', 'false');
    await expect(toggle(ada.page)).toHaveAccessibleName('Expand description');
    expect((await panel.boundingBox())!.height).toBeLessThan(170);
    // The choice is remembered by the browser.
    await ada.page.reload();
    await expect(toggle(ada.page)).toHaveAttribute('aria-expanded', 'false');
    await ada.page.keyboard.press('Tab');
    await toggle(ada.page).focus();
    await ada.page.keyboard.press('Space');
    await expect(toggle(ada.page)).toHaveAttribute('aria-expanded', 'true');
  } finally {
    await ada.context.close();
  }
});

for (const scheme of ['light', 'dark'] as Scheme[]) {
  test(`on a phone the description starts collapsed to a few lines and fits the screen (${scheme})`, async ({
    browser,
  }) => {
    const ada = await newPerson(browser, scheme, phone);
    try {
      await createRoom(ada.page, 'Phone body', 'Ada');
      await openIssue(ada.page, 'app', 1, 'Fix the login page');
      await expect(toggle(ada.page)).toHaveAttribute('aria-expanded', 'false');
      expect((await region(ada.page).boundingBox())!.height).toBeLessThan(170);
      await board(ada.page).getByRole('heading', { level: 2 }).scrollIntoViewIfNeeded();
      await shot(ada.page, `github-g5-${scheme}-phone-1-collapsed`, false);

      await toggle(ada.page).click();
      await expect(toggle(ada.page)).toHaveAttribute('aria-expanded', 'true');
      await expect(region(ada.page).getByRole('list')).toBeVisible();
      const overflow = await ada.page.evaluate(
        () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
      );
      expect(overflow).toBeLessThanOrEqual(0);
      await board(ada.page).getByRole('heading', { level: 2 }).scrollIntoViewIfNeeded();
      await shot(ada.page, `github-g5-${scheme}-phone-2-expanded`, false);
    } finally {
      await ada.context.close();
    }
  });
}

for (const scheme of ['light', 'dark'] as Scheme[]) {
  test(`the description passes the accessibility audit and looks right in ${scheme}`, async ({
    browser,
  }) => {
    const ada = await newPerson(browser, scheme, desktop);
    try {
      await createRoom(ada.page, `Body ${scheme}`, 'Ada');
      await openIssue(ada.page, 'app', 1, 'Fix the login page');
      await expect(region(ada.page)).toContainText('Make the login page work on phones.');
      await audit(ada.page, `${scheme}: board with a description`);
      await shot(ada.page, `github-g5-${scheme}-1-board-description`);

      await toggle(ada.page).click();
      await audit(ada.page, `${scheme}: collapsed description`);
      await toggle(ada.page).click();

      await addGitHubStory(ada.page, issueUrl('app', 5));
      await expect(dialog(ada.page)).toBeHidden();
      await ada.page
        .locator('.story-row', { hasText: 'Task list, table and image' })
        .locator('.story-row-main')
        .click();
      await ada.page.getByRole('button', { name: 'Estimate this story' }).click();
      await expect(region(ada.page).getByRole('table')).toBeVisible();
      await audit(ada.page, `${scheme}: task list, table and image placeholder`);
      await shot(ada.page, `github-g5-${scheme}-2-rich-description`);

      await addGitHubStory(ada.page, issueUrl('app', 9));
      await expect(dialog(ada.page)).toContainText(/deleted|Deleted/);
      await ada.page.getByRole('button', { name: 'Cancel' }).click();
      await audit(ada.page, `${scheme}: dialog error over a description`);
    } finally {
      await ada.context.close();
    }
  });
}
