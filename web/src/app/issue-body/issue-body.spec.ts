import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { githubStory, settle } from '../../testing/test-helpers';
import { StoryBody, StoryInfo } from '../rooms/models';
import { ISSUE_BODY_STORAGE_KEY, IssueBody } from './issue-body';

const URL = '/api/rooms/ABC234/stories/s-gh/body';

const words = (element: Element): string => element.textContent ?? '';

function body(html: string, overrides: Partial<StoryBody> = {}): StoryBody {
  return { storyId: 's-gh', bodyVersion: 1, html, truncated: false, ...overrides };
}

describe('IssueBody', () => {
  let fixture: ComponentFixture<IssueBody>;
  let root: HTMLElement;
  let http: HttpTestingController;

  const region = (): HTMLElement => root.querySelector<HTMLElement>('.issue-body')!;
  const toggle = (): HTMLButtonElement => root.querySelector<HTMLButtonElement>('.issue-toggle')!;

  async function show(story: StoryInfo = githubStory()): Promise<void> {
    fixture = TestBed.createComponent(IssueBody);
    fixture.componentRef.setInput('code', 'ABC234');
    fixture.componentRef.setInput('story', story);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  async function change(story: StoryInfo): Promise<void> {
    fixture.componentRef.setInput('story', story);
    await settle(fixture);
  }

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
    delete (window as { matchMedia?: unknown }).matchMedia;
  });

  it('shows a loading state, then the description in a labelled, focusable, scrollable region', async () => {
    await show();
    expect(words(region())).toContain('Loading the description');
    expect(region().getAttribute('aria-busy')).toBe('true');

    http.expectOne(URL).flush(body('<h2>Goal</h2><p>Make the <strong>login</strong> work.</p>'));
    await settle(fixture);

    expect(region().getAttribute('role')).toBe('region');
    expect(region().getAttribute('aria-label')).toBe('Issue description');
    expect(region().getAttribute('tabindex')).toBe('0');
    expect(region().getAttribute('aria-busy')).toBeNull();
    expect(region().querySelector('h2')?.textContent).toBe('Goal');
    expect(region().querySelector('strong')?.textContent).toBe('login');
  });

  it('links to the issue on GitHub from a safe address only', async () => {
    await show();
    http.expectOne(URL).flush(body('<p>x</p>'));
    await settle(fixture);
    const link = root.querySelector<HTMLAnchorElement>('.issue-view-link')!;
    expect(link.getAttribute('href')).toBe('https://github.com/acme/app/issues/12');
    expect(link.getAttribute('rel')).toBe('noopener noreferrer');
    expect(link.getAttribute('target')).toBe('_blank');

    await change(githubStory({ externalUrl: 'javascript:alert(1)' }));
    expect(root.querySelector('.issue-view-link')).toBeNull();
  });

  it('keeps Angular’s own sanitizer in the way, whatever the server sends', async () => {
    await show();
    http
      .expectOne(URL)
      .flush(
        body(
          '<p>Hello</p><script>window.__pwned = 1</script><b onmouseover="window.__pwned = 1">hover</b>' +
            '<a href="javascript:window.__pwned=1" onclick="window.__pwned=1">bad</a>' +
            '<a href="https://example.com/ok" target="_blank" rel="noopener noreferrer nofollow">ok</a>' +
            '<iframe src="https://evil.example"></iframe><form action="https://evil.example"><input name="x"></form>',
        ),
      );
    await settle(fixture);

    const html = region().innerHTML;
    expect(html).not.toMatch(/<script|onmouseover|onclick|<iframe|<form|<input/i);
    // A script address is made inert ("unsafe:" in front), never left as a working link.
    expect(html).not.toMatch(/href="javascript:/i);
    expect((window as unknown as { __pwned?: number }).__pwned).toBeUndefined();
    const ok = Array.from(region().querySelectorAll('a')).find((a) => a.textContent === 'ok')!;
    expect(ok.getAttribute('href')).toBe('https://example.com/ok');
    expect(ok.getAttribute('target')).toBe('_blank');
    expect(ok.getAttribute('rel')).toContain('noopener');
  });

  it('loads the description again only when its version changes, and keeps the old text meanwhile', async () => {
    await show(githubStory({ bodyVersion: 1 }));
    http.expectOne(URL).flush(body('<p>First</p>'));
    await settle(fixture);

    // Something else about the story changed (a vote count): nothing to load.
    await change(githubStory({ bodyVersion: 1, voteCount: 3 }));
    http.expectNone(URL);

    await change(githubStory({ bodyVersion: 2 }));
    expect(words(region())).toContain('First');
    http.expectOne(URL).flush(body('<p>Second</p>', { bodyVersion: 2 }));
    await settle(fixture);
    expect(words(region())).toContain('Second');
    expect(words(region())).not.toContain('First');
  });

  it('does not show one story’s text while another story loads', async () => {
    await show();
    http.expectOne(URL).flush(body('<p>First story text</p>'));
    await settle(fixture);

    await change(githubStory({ id: 's-other', bodyVersion: 4 }));
    expect(words(region())).not.toContain('First story text');
    http.expectOne('/api/rooms/ABC234/stories/s-other/body').flush(body('<p>Other</p>'));
    await settle(fixture);
    expect(words(region())).toContain('Other');
  });

  it('drops a late answer for a story that is no longer shown', async () => {
    await show();
    const stale = http.expectOne(URL);
    await change(githubStory({ id: 's-other' }));
    expect(stale.cancelled).toBe(true);
    http.expectOne('/api/rooms/ABC234/stories/s-other/body').flush(body('<p>Other</p>'));
    await settle(fixture);
    expect(words(region())).toContain('Other');
  });

  it('says so, without asking the server, when there is no description', async () => {
    await show(githubStory({ hasBody: false, bodyVersion: 0 }));
    http.expectNone(URL);
    expect(words(region())).toContain('No description provided.');
  });

  it('says what happened and what to do when the issue is gone or not visible', async () => {
    await show(githubStory({ hasBody: false, fetchStatus: 'Gone' }));
    expect(words(region())).toContain('deleted on GitHub');

    await change(githubStory({ hasBody: false, fetchStatus: 'NotFound' }));
    expect(words(region())).toContain('Ask an org owner to add its repository');
  });

  it('reports a failed load and tries again on request', async () => {
    await show();
    http.expectOne(URL).flush({ title: 'Boom' }, { status: 500, statusText: 'Server Error' });
    await settle(fixture);
    expect(region().querySelector('[role="alert"]')?.textContent).toContain('could not be loaded');

    region().querySelector<HTMLButtonElement>('.issue-retry')!.click();
    await settle(fixture);
    http.expectOne(URL).flush(body('<p>Back</p>'));
    await settle(fixture);
    expect(words(region())).toContain('Back');
  });

  it('tells people when the description was cut short', async () => {
    await show(githubStory({ bodyTruncated: true }));
    http.expectOne(URL).flush(body('<p>Long</p>', { truncated: true }));
    await settle(fixture);
    expect(words(region())).toContain('only the first part is shown');
  });

  it('collapses and expands, and remembers the choice', async () => {
    await show();
    http.expectOne(URL).flush(body('<p>x</p>'));
    await settle(fixture);
    expect(toggle().getAttribute('aria-expanded')).toBe('true');
    expect(toggle().getAttribute('aria-controls')).toBe(region().id);
    expect(words(toggle())).toContain('Collapse');

    toggle().click();
    await settle(fixture);
    expect(toggle().getAttribute('aria-expanded')).toBe('false');
    expect(region().classList).toContain('issue-body-collapsed');
    expect(words(toggle())).toContain('Expand');
    expect(localStorage.getItem(ISSUE_BODY_STORAGE_KEY)).toBe('collapsed');

    toggle().click();
    await settle(fixture);
    expect(localStorage.getItem(ISSUE_BODY_STORAGE_KEY)).toBe('expanded');
  });

  it('starts collapsed on a phone, unless the person chose otherwise', async () => {
    Object.defineProperty(window, 'matchMedia', {
      configurable: true,
      value: (query: string) => ({ matches: query.includes('640px') }) as MediaQueryList,
    });
    await show();
    http.expectOne(URL).flush(body('<p>x</p>'));
    await settle(fixture);
    expect(region().classList).toContain('issue-body-collapsed');
    fixture.destroy();

    localStorage.setItem(ISSUE_BODY_STORAGE_KEY, 'expanded');
    await show();
    http.expectOne(URL).flush(body('<p>x</p>'));
    await settle(fixture);
    expect(region().classList).not.toContain('issue-body-collapsed');
  });
});
