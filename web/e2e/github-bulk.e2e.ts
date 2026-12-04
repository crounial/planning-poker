import AxeBuilder from '@axe-core/playwright';
import { Page, expect, test } from '@playwright/test';
import { readFileSync } from 'node:fs';
import {
  closeSettings,
  createRoom,
  expectFakeGitHubApi,
  fakeGitHub,
  fakeIssue,
  fakeIssueEdit,
  fakeIssueRequests,
  joinRoom,
  newPerson,
  openSettings,
  shot,
  type Scheme,
} from './support';

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const desktop = { width: 1280, height: 900 };
const phone = { width: 390, height: 800 };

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

const dialog = (page: Page) => page.getByRole('dialog');
const linksField = (page: Page) => page.getByLabel('Issue or pull request links');
const summary = (page: Page) => dialog(page).locator('.bulk-summary');
const results = (page: Page) => dialog(page).locator('.bulk-item');
const url = (n: number) => `https://github.com/fake-org/bulk/issues/${n}`;

/** Fixture issues bulk#1 to bulk#count on the fake GitHub; `broken` maps a number to a failure mode. */
async function seed(
  request: Parameters<typeof fakeIssue>[0],
  count: number,
  broken: Record<number, 'notfound' | 'gone'> = {},
): Promise<void> {
  for (let n = 1; n <= count; n++) {
    await fakeIssue(request, {
      repo: 'bulk',
      number: n,
      title: `Bulk issue ${n}`,
      bodyHtml: `<p>Description of issue ${n}.</p>`,
      mode: broken[n] ?? 'normal',
    });
  }
}

/** Opens the dialog and pastes text the way a person would (one paste, not typing). */
async function paste(page: Page, text: string): Promise<void> {
  await page.getByRole('button', { name: '+ New' }).click();
  await expect(dialog(page)).toBeVisible();
  await linksField(page).fill(text);
}

test.beforeEach(async ({ request }) => {
  await expectFakeGitHubApi(request);
  await fakeGitHub(request, 'reset');
});

test('a paste of thirty links keeps its order, reports each link, and retries the failures', async ({
  browser,
  request,
}) => {
  test.setTimeout(120_000);
  await seed(request, 30, { 7: 'notfound', 13: 'gone', 21: 'notfound' });
  const ada = await newPerson(browser, 'light', desktop);
  const grace = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Thirty stories', 'Ada');
    await joinRoom(grace.page, code, 'Grace');

    // A scrambled order, written three ways: bullet with a markdown link, owner/repo#n, and a plain address.
    const order = Array.from({ length: 30 }, (_, i) => ((i * 7) % 30) + 1);
    const lines = order.map((n, i) =>
      i % 3 === 0
        ? `- [Bulk issue ${n}](${url(n)})`
        : i % 3 === 1
          ? `fake-org/bulk#${n}`
          : `${url(n)}#issuecomment-1`,
    );
    lines.push(`fake-org/bulk#${order[0]}`, 'TODO', 'https://gitlab.com/o/r/issues/1');
    await paste(ada.page, lines.join('\n'));

    // Before anything is sent: what was found.
    await expect(dialog(ada.page).locator('.paste-summary')).toHaveText(
      '33 links found, 2 not recognised, 1 repeated',
    );
    await expect(dialog(ada.page).locator('.paste-preview li')).toHaveCount(33);
    await expect(ada.page.getByRole('button', { name: 'Add 30 stories' })).toBeEnabled();
    expect(await fakeIssueRequests(request)).toHaveLength(0);

    await ada.page.getByRole('button', { name: 'Add 30 stories' }).click();
    await expect(summary(ada.page)).toHaveText('Added 27 of 30');
    await expect(results(ada.page)).toHaveCount(30);
    await expect(dialog(ada.page).locator('[data-status="Added"]')).toHaveCount(27);
    await expect(dialog(ada.page).locator('[data-status="NotFound"]')).toHaveCount(2);
    await expect(dialog(ada.page).locator('[data-status="Gone"]')).toHaveCount(1);
    await expect(dialog(ada.page).locator('[data-status="Gone"]')).toContainText('deleted');
    await expect(dialog(ada.page).locator('[data-status="NotFound"]').first()).toContainText(
      'the app is not installed on fake-org/bulk',
    );

    // Retry offers only what may work later: the two not-found links, not the deleted one.
    const retry = ada.page.getByRole('button', { name: /Retry failed/ });
    await expect(retry).toHaveText('Retry failed (2)');
    await fakeIssueEdit(request, 'bulk', 7, { mode: 'normal' });
    await retry.click();
    await expect(summary(ada.page)).toHaveText('Added 28 of 30');
    await expect(ada.page.getByRole('button', { name: /Retry failed/ })).toHaveText(
      'Retry failed (1)',
    );
    await ada.page.getByRole('button', { name: 'Done', exact: true }).click();
    await expect(dialog(ada.page)).toBeHidden();

    // Thirty fetches, then only the two failed links again, and nothing for the repeated or unreadable lines.
    expect(await fakeIssueRequests(request)).toHaveLength(32);

    // The room has them in the pasted order (the failed #7 came later, with the retry); everyone sees the same.
    const expected = [
      'Story 1',
      ...order.filter((n) => ![7, 13, 21].includes(n)).map((n) => `Bulk issue ${n}`),
      'Bulk issue 7',
    ];
    for (const person of [ada, grace]) {
      await openSettings(person.page);
      await expect(person.page.locator('app-room-history .history-story-title')).toHaveText(
        expected,
      );
      await closeSettings(person.page);
    }
  } finally {
    await ada.context.close();
    await grace.context.close();
  }
});

test('a bare #number means the room default repository, and the key and link reach history and export', async ({
  browser,
  request,
}) => {
  await seed(request, 6);
  const ada = await newPerson(browser, 'light', desktop);
  try {
    const code = await createRoom(ada.page, 'Shorthand', 'Ada');

    await ada.page.getByRole('button', { name: '+ New' }).click();
    // Without a default repository a bare number is refused, and says how to fix it.
    await linksField(ada.page).fill('#1');
    await ada.page.getByRole('button', { name: 'Add story' }).click();
    await expect(dialog(ada.page).locator('#story-dialog-error')).toContainText(
      'default repository',
    );

    // Another organization is refused, with the reason beside the field.
    const repository = ada.page.getByLabel('Default repository for #123');
    await repository.fill('other-org/bulk');
    await ada.page.getByRole('button', { name: 'Set', exact: true }).click();
    await expect(dialog(ada.page).locator('.default-repo [role="alert"]')).toContainText(
      'Only issues in fake-org can be added.',
    );

    // The repository's bare name is enough; the app settles on owner/repo.
    await repository.fill('bulk');
    await ada.page.getByRole('button', { name: 'Set', exact: true }).click();
    await expect(repository).toHaveValue('fake-org/bulk');
    await expect(dialog(ada.page).locator('#story-default-repo-hint')).toContainText(
      '#123 means fake-org/bulk#123',
    );

    await linksField(ada.page).fill('#1');
    await ada.page.getByRole('button', { name: 'Add story' }).click();
    await expect(dialog(ada.page)).toBeHidden();
    await expect(ada.page.locator('.story-row', { hasText: 'Bulk issue 1' })).toBeVisible();

    await paste(ada.page, '#2\n3\n#2\nfake-org/bulk#4');
    await expect(dialog(ada.page).locator('.paste-summary')).toHaveText(
      '4 links found, 1 repeated',
    );
    await ada.page.getByRole('button', { name: 'Add 3 stories' }).click();
    await expect(summary(ada.page)).toHaveText('Added 3 of 3');
    await ada.page.getByRole('button', { name: 'Done', exact: true }).click();

    // The key and the link are in History...
    await openSettings(ada.page);
    const history = ada.page.locator('app-room-history');
    await expect(history.locator('.history-story-title')).toHaveText([
      'Story 1',
      'Bulk issue 1',
      'Bulk issue 2',
      'Bulk issue 3',
      'Bulk issue 4',
    ]);
    const link = history.getByRole('link', { name: 'View fake-org/bulk#2 on GitHub' });
    await expect(link).toHaveAttribute('href', url(2));
    await expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    await expect(history.locator('.history-source')).toHaveCount(4);

    // ...and in both exports.
    const csvDownload = ada.page.waitForEvent('download');
    await ada.page.getByRole('button', { name: 'Download CSV' }).click();
    const csvText = readFileSync((await (await csvDownload).path())!, 'utf8');
    expect(csvText).toContain('StoryTitle,StoryKey,StoryUrl,StoryDescription');
    expect(csvText).toContain(`Bulk issue 2,fake-org/bulk#2,${url(2)},`);
    const jsonDownload = ada.page.waitForEvent('download');
    await ada.page.getByRole('button', { name: 'Download JSON' }).click();
    const exported = JSON.parse(readFileSync((await (await jsonDownload).path())!, 'utf8')) as {
      stories: { title: string; externalKey?: string; externalUrl?: string }[];
    };
    expect(exported.stories.find((s) => s.title === 'Bulk issue 3')).toMatchObject({
      externalKey: 'fake-org/bulk#3',
      externalUrl: url(3),
    });
    expect(exported.stories[0].externalKey ?? null).toBeNull();
    expect(code).toBeTruthy();
  } finally {
    await ada.context.close();
  }
});

test('more than fifty links are refused before anything is sent', async ({ browser, request }) => {
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Too many', 'Ada');
    const lines = Array.from({ length: 51 }, (_, i) => `fake-org/bulk#${i + 1}`);
    await paste(ada.page, lines.join('\n'));

    await expect(dialog(ada.page).locator('.paste-summary')).toHaveText('51 links found');
    await expect(dialog(ada.page).getByRole('alert')).toContainText('Add at most 50 at a time');
    await expect(ada.page.getByRole('button', { name: 'Add 51 stories' })).toBeDisabled();
    expect(await fakeIssueRequests(request)).toHaveLength(0);
  } finally {
    await ada.context.close();
  }
});

test('the room can be told a limit was reached mid-paste and the rest tried again later', async ({
  browser,
  request,
}) => {
  await seed(request, 3, { 2: 'notfound' });
  await fakeIssue(request, { repo: 'bulk', number: 4, title: 'Rate limited', mode: 'ratelimited' });
  await fakeIssue(request, { repo: 'bulk', number: 5, title: 'Never asked' });
  const ada = await newPerson(browser, 'light', desktop);
  try {
    await createRoom(ada.page, 'Limits', 'Ada');
    await paste(ada.page, [1, 2, 3, 4, 5].map((n) => `fake-org/bulk#${n}`).join('\n'));
    await ada.page.getByRole('button', { name: 'Add 5 stories' }).click();

    await expect(summary(ada.page)).toHaveText('Added 2 of 5');
    await expect(dialog(ada.page).locator('[data-status="NotFound"]')).toHaveCount(1);
    await expect(dialog(ada.page).locator('[data-status="RateLimited"]')).toHaveCount(2);
    await expect(dialog(ada.page).locator('[data-status="RateLimited"]').last()).toContainText(
      'Not tried yet',
    );
    // GitHub was asked about four of them: the fifth was held back once its limit was hit.
    expect(await fakeIssueRequests(request)).toHaveLength(4);
    await expect(ada.page.getByRole('button', { name: 'Retry failed (3)' })).toBeVisible();
  } finally {
    await ada.context.close();
  }
});

for (const scheme of ['light', 'dark'] as Scheme[]) {
  test(`the paste preview, the results and the default repository pass the audit in ${scheme}`, async ({
    browser,
    request,
  }) => {
    await seed(request, 8, { 3: 'notfound', 6: 'gone' });
    const ada = await newPerson(browser, scheme, desktop);
    try {
      await createRoom(ada.page, `Bulk ${scheme}`, 'Ada');
      await paste(
        ada.page,
        [
          '- [Fix the login page](' + url(1) + ')',
          url(2),
          'fake-org/bulk#3',
          'fake-org/bulk#4, fake-org/bulk#5',
          'fake-org/bulk#2',
          url(6),
          url(7),
          'not-a-link',
        ].join('\n'),
      );
      await expect(dialog(ada.page).locator('.paste-summary')).toHaveText(
        '9 links found, 1 not recognised, 1 repeated',
      );
      await audit(ada.page, `${scheme}: paste preview`);
      await shot(ada.page, `github-g6-${scheme}-1-preview`);

      await ada.page.getByRole('button', { name: 'Add 7 stories' }).click();
      await expect(summary(ada.page)).toHaveText('Added 5 of 7');
      await audit(ada.page, `${scheme}: results`);
      await shot(ada.page, `github-g6-${scheme}-2-results`);
    } finally {
      await ada.context.close();
    }
  });

  test(`on a phone the dialog fits the screen with a long paste and its results (${scheme})`, async ({
    browser,
    request,
  }) => {
    await seed(request, 8, { 3: 'notfound' });
    const ada = await newPerson(browser, scheme, phone);
    try {
      await createRoom(ada.page, `Phone bulk ${scheme}`, 'Ada');
      await paste(
        ada.page,
        [1, 2, 3, 4, 5, 6, 7, 8].map((n) => `fake-org/bulk#${n}`).join('\n') + '\nnot-a-link',
      );
      const noOverflow = async () =>
        expect(
          await ada.page.evaluate(
            () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
          ),
        ).toBeLessThanOrEqual(0);
      await noOverflow();
      await shot(ada.page, `github-g6-${scheme}-phone-1-preview`, false);

      await ada.page.getByRole('button', { name: 'Add 8 stories' }).click();
      await expect(summary(ada.page)).toHaveText('Added 7 of 8');
      await noOverflow();
      const box = await dialog(ada.page).boundingBox();
      expect(box!.x).toBeGreaterThanOrEqual(0);
      expect(box!.x + box!.width).toBeLessThanOrEqual(phone.width);
      await shot(ada.page, `github-g6-${scheme}-phone-2-results`, false);
    } finally {
      await ada.context.close();
    }
  });
}
