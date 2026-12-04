import { expect, test } from '@playwright/test';
import {
  addGitHubStory,
  createRoom,
  expectFakeGitHubApi,
  fakeGitHub,
  issueUrl,
  newPerson,
} from './support';

// Evaluation for the plan's "Trusted Types" item: the app, with a GitHub description on screen, must run with
// `require-trusted-types-for 'script'` enforced and report no violation. The dev server on :4200 sends no CSP of its
// own, so the policy is put in a <head><meta> before any of the page's scripts exist. (The production bundle was also
// checked once by hand against the API's real header, `Security:RequireTrustedTypes=true`.)
const POLICY = "require-trusted-types-for 'script'";
test('the board with a GitHub description runs under require-trusted-types-for', async ({
  browser,
  request,
}) => {
  await expectFakeGitHubApi(request);
  await fakeGitHub(request, 'reset');
  const ada = await newPerson(browser, 'light', { width: 1280, height: 900 });
  try {
    await ada.page.addInitScript((policy) => {
      const seen: string[] = [];
      (window as unknown as { __violations: string[] }).__violations = seen;
      document.addEventListener('securitypolicyviolation', (event) => {
        seen.push(`${event.violatedDirective}: ${event.sample}`);
      });
      // A <meta> policy only counts inside <head>, and the dev server sends no CSP header of its own, so put a head
      // with the policy in the new document before the page's own scripts exist.
      const addPolicy = (): void => {
        const head = document.createElement('head');
        const meta = document.createElement('meta');
        meta.httpEquiv = 'Content-Security-Policy';
        meta.content = policy;
        head.appendChild(meta);
        document.documentElement.appendChild(head);
      };
      if (document.documentElement) {
        addPolicy();
      } else {
        new MutationObserver((_, observer) => {
          if (document.documentElement) {
            observer.disconnect();
            addPolicy();
          }
        }).observe(document, { childList: true });
      }
    }, POLICY);
    const errors: string[] = [];
    ada.page.on('pageerror', (error) => errors.push(error.message));

    await createRoom(ada.page, 'Trusted types', 'Ada');
    await addGitHubStory(ada.page, issueUrl('app', 5));
    await ada.page
      .locator('.story-row', { hasText: 'Task list, table and image' })
      .locator('.story-row-main')
      .click();
    await ada.page.getByRole('button', { name: 'Estimate this story' }).click();
    await expect(ada.page.getByRole('region', { name: 'Issue description' })).toContainText('done');

    const violations = await ada.page.evaluate(
      () => (window as unknown as { __violations: string[] }).__violations,
    );
    expect(
      await ada.page.evaluate(() =>
        document.querySelector('meta[http-equiv]')?.getAttribute('content'),
      ),
    ).toContain('trusted-types');
    expect(violations).toEqual([]);
    // The policy really is enforced: a plain string cannot be assigned to innerHTML by anyone else.
    const plain = await ada.page.evaluate(() => {
      try {
        document.createElement('div').innerHTML = '<b>x</b>';
        return 'allowed';
      } catch {
        return 'blocked';
      }
    });
    expect(plain).toBe('blocked');

    expect(errors).toEqual([]);
  } finally {
    await ada.context.close();
  }
});
