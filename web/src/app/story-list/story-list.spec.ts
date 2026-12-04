import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  MANUAL_STORY,
  countsFor,
  githubStory,
  person,
  settle,
  snapshot,
  text,
  typeInto,
} from '../../testing/test-helpers';
import { RoomSnapshot, StoryInfo } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { CdkDropList } from '@angular/cdk/drag-drop';
import { By } from '@angular/platform-browser';
import { StoryList } from './story-list';

describe('StoryList', () => {
  let fixture: ComponentFixture<StoryList>;
  let root: HTMLElement;
  let http: HttpTestingController;
  let live: RoomLive;

  const login: StoryInfo = {
    id: 's-2',
    title: 'Login page',
    description: null,
    status: 'Pending',
    sortOrder: 2,
    currentRound: 1,
    finalEstimate: null,
    voteCount: 0,
    roundStartedAt: null,
    ...MANUAL_STORY,
  };

  const ada: RoomSnapshot = {
    ...snapshot,
    you: {
      participantId: 'p-1',
      displayName: 'Ada',
      role: 'Facilitator',
      vote: null,
      login: null,
      avatarUrl: null,
    },
    participants: [
      { ...person('p-1', 'Ada', true), role: 'Facilitator' },
      person('p-2', 'Grace', true),
    ],
    stories: [...snapshot.stories, login],
  };

  async function show(overrides: Partial<RoomSnapshot> = {}): Promise<void> {
    const stories = overrides.stories ?? ada.stories;
    const currentStoryId =
      overrides.currentStoryId === undefined ? ada.currentStoryId : overrides.currentStoryId;
    const room: RoomSnapshot = {
      ...ada,
      ...overrides,
      room: { ...ada.room, ...overrides.room },
      you: overrides.you ?? ada.you,
      stories,
      storyCounts: overrides.storyCounts ?? countsFor(stories, currentStoryId),
      participants: overrides.participants ?? ada.participants,
    };
    live.start('ABC234', room);
    fixture = TestBed.createComponent(StoryList);
    fixture.componentRef.setInput('snapshot', live.snapshot() ?? room);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  function refreshFromLive(): void {
    const room = live.snapshot();
    if (room) {
      fixture.componentRef.setInput('snapshot', room);
    }
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        RoomLive,
        {
          provide: HUB_CONNECTION_FACTORY,
          useValue: () => ({
            on: () => undefined,
            onreconnecting: () => undefined,
            onreconnected: () => undefined,
            onclose: () => undefined,
            start: () => Promise.resolve(),
            stop: () => Promise.resolve(),
          }),
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    live = TestBed.inject(RoomLive);
    // jsdom has no layout. Give the scrolling list the height its style asks for, as a browser would.
    Object.defineProperty(HTMLElement.prototype, 'clientHeight', {
      configurable: true,
      get(this: HTMLElement) {
        return this.classList.contains('story-viewport') ? parseInt(this.style.height, 10) || 0 : 0;
      },
    });
  });

  afterEach(() => {
    http.verify();
    delete (HTMLElement.prototype as { clientHeight?: number }).clientHeight;
  });

  const pending = (id: string, title: string, order: number): StoryInfo => ({
    ...login,
    id,
    title,
    sortOrder: order,
  });

  const button = (label: string): HTMLButtonElement | undefined =>
    Array.from(root.querySelectorAll('button')).find((b) => b.textContent?.trim() === label);
  const rowTitles = (): string[] =>
    Array.from(root.querySelectorAll('.story-row .story-title')).map(
      (title) => title.textContent?.trim() ?? '',
    );
  const rowButton = (title: string): HTMLButtonElement =>
    Array.from(root.querySelectorAll<HTMLButtonElement>('.story-row-main')).find((b) =>
      b.textContent?.includes(title),
    )!;
  const tabButton = (label: string): HTMLButtonElement =>
    Array.from(root.querySelectorAll<HTMLButtonElement>('[role="tab"]')).find((b) =>
      b.textContent?.includes(label),
    )!;

  const emptyCounts = { active: 0, completed: 0, all: 0 };

  /** Answers the page request a Completed or All tab makes (the server holds the finished stories). */
  function answerPage(
    tab: 'completed' | 'all',
    items: StoryInfo[],
    options: { total?: number; offset?: number } = {},
  ): void {
    const offset = options.offset ?? 0;
    const request = http.expectOne(
      (r) =>
        r.url === '/api/rooms/ABC234/stories' &&
        r.params.get('tab') === tab &&
        r.params.get('offset') === String(offset),
    );
    request.flush({
      items,
      total: options.total ?? items.length,
      offset,
      limit: Number(request.request.params.get('limit')),
      counts: emptyCounts,
    });
  }

  /** Answers any page requests with nothing (for tests that only switch tabs). */
  function dropPages(): void {
    for (const request of http.match((r) => r.url === '/api/rooms/ABC234/stories')) {
      request.flush({ items: [], total: 0, offset: 0, limit: 50, counts: emptyCounts });
    }
  }

  it('shows tabs with counts and starts on Active', async () => {
    await show();

    const tabs = Array.from(root.querySelectorAll('[role="tab"]'));
    expect(tabs.map((tab) => tab.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
      'Active 2',
      'Completed 0',
      'All 2',
    ]);
    expect(tabs.map((tab) => tab.getAttribute('aria-selected'))).toEqual([
      'true',
      'false',
      'false',
    ]);
    expect(root.querySelector('[role="tabpanel"]')?.getAttribute('aria-labelledby')).toBe(
      'story-tab-active',
    );
    expect(rowTitles()).toEqual(['Story 1', 'Login page']);
  });

  it('filters by tab: Active comes with the room, Completed and All are loaded from the server', async () => {
    const done = { ...pending('s-3', 'Done', 3), status: 'Revealed' as const, finalEstimate: '8' };
    const skipped = { ...pending('s-4', 'Skipped one', 4), status: 'Skipped' as const };
    await show({
      stories: ada.stories,
      storyCounts: { active: 2, completed: 2, all: 4 },
    });
    expect(tabButton('Active').textContent).toContain('2');
    expect(tabButton('Completed').textContent).toContain('2');
    expect(tabButton('All').textContent).toContain('4');

    tabButton('Completed').click();
    await settle(fixture);
    expect(rowTitles()).toEqual([]);
    answerPage('completed', [done, skipped]);
    await settle(fixture);
    expect(rowTitles()).toEqual(['Done', 'Skipped one']);
    expect(root.querySelector('.story-row')?.textContent).toContain('8');
    expect(root.querySelector('.story-row')?.hasAttribute('aria-current')).toBe(false);

    tabButton('All').click();
    await settle(fixture);
    answerPage('all', [...ada.stories, done, skipped]);
    await settle(fixture);
    expect(rowTitles()).toEqual(['Story 1', 'Login page', 'Done', 'Skipped one']);
    expect(root.querySelector('.story-row.is-current .story-title')?.textContent).toContain(
      'Story 1',
    );
    expect(root.querySelector('.story-row.is-current')?.getAttribute('aria-current')).toBe('true');
  });

  it('shows an empty message per tab', async () => {
    const finished = { ...ada.stories[0], status: 'Revealed' as const };
    await show({
      stories: [],
      storyCounts: { active: 0, completed: 1, all: 1 },
      currentStoryId: null,
    });
    expect(text(fixture)).toContain('Nothing left to estimate.');
    tabButton('Completed').click();
    await settle(fixture);
    expect(text(fixture)).toContain('Loading stories');
    answerPage('completed', [finished]);
    await settle(fixture);
    expect(rowTitles()).toEqual(['Story 1']);
  });

  it('tells the facilitator how to add a story when nothing is left to estimate', async () => {
    await show({
      stories: [],
      currentStoryId: null,
      storyCounts: { active: 0, completed: 3, all: 3 },
    });
    expect(text(fixture).replace(/\s+/g, ' ')).toContain(
      'Nothing left to estimate. Add a story with + New.',
    );
  });

  it('does not tell a voter to add a story', async () => {
    await show({
      stories: [],
      currentStoryId: null,
      storyCounts: { active: 0, completed: 3, all: 3 },
      you: {
        participantId: 'p-2',
        displayName: 'Grace',
        role: 'Voter',
        vote: null,
        login: null,
        avatarUrl: null,
      },
    });
    expect(text(fixture)).toContain('Nothing left to estimate.');
    expect(text(fixture)).not.toContain('Add a story');
  });

  it('says so when there are no stories at all', async () => {
    await show({ stories: [], currentStoryId: null });
    expect(text(fixture)).toContain('No stories yet.');
    expect(root.querySelector('.story-viewport')).toBeNull();
  });

  it('moves between tabs with the arrow keys, Home, and End', async () => {
    await show();
    const key = (name: string): void => {
      const focused = root.querySelector<HTMLButtonElement>('[role="tab"][aria-selected="true"]')!;
      focused.dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true }));
    };
    key('ArrowRight');
    await settle(fixture);
    dropPages();
    expect(tabButton('Completed').getAttribute('aria-selected')).toBe('true');
    expect(tabButton('Completed').getAttribute('tabindex')).toBe('0');
    expect(tabButton('Active').getAttribute('tabindex')).toBe('-1');
    key('End');
    await settle(fixture);
    dropPages();
    expect(tabButton('All').getAttribute('aria-selected')).toBe('true');
    key('ArrowRight');
    await settle(fixture);
    dropPages();
    expect(tabButton('Active').getAttribute('aria-selected')).toBe('true');
    key('ArrowLeft');
    await settle(fixture);
    dropPages();
    expect(tabButton('All').getAttribute('aria-selected')).toBe('true');
    key('Home');
    await settle(fixture);
    dropPages();
    expect(tabButton('Active').getAttribute('aria-selected')).toBe('true');
  });

  it('adds a story from the New dialog and closes it', async () => {
    await show();
    expect(root.querySelector('dialog.story-dialog')?.hasAttribute('open')).toBe(false);
    button('+ New')?.click();
    await settle(fixture);
    const dialog = root.querySelector('dialog.story-dialog')!;
    expect(dialog.hasAttribute('open')).toBe(true);
    expect(dialog.querySelector('h2')?.textContent).toBe('New story');

    root.querySelector<HTMLButtonElement>('#story-mode-text')!.click();
    await settle(fixture);
    typeInto(root, '#story-title', 'Export');
    typeInto(root, '#story-description', 'CSV and JSON');
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('.story-form button[type="submit"]')?.click();
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ title: 'Export', description: 'CSV and JSON' });
    request.flush({
      stories: [...ada.stories, pending('s-3', 'Export', 3)],
      storyCounts: { active: 2, completed: 0, all: 2 },
      currentStoryId: 's-1',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);

    expect(root.querySelector('dialog.story-dialog')?.hasAttribute('open')).toBe(false);
    expect(rowTitles()).toContain('Export');
    expect(live.snapshot()?.stories.map((story) => story.title)).toEqual([
      'Story 1',
      'Login page',
      'Export',
    ]);
  });

  it('asks for a title and keeps the dialog open on a server error', async () => {
    await show();
    button('+ New')?.click();
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('#story-mode-text')!.click();
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('.story-form button[type="submit"]')?.click();
    await settle(fixture);
    expect(root.querySelector('.story-form [role="alert"]')?.textContent).toContain(
      'Title is required',
    );
    expect(root.querySelector('#story-title')?.getAttribute('aria-invalid')).toBe('true');

    typeInto(root, '#story-title', 'Export');
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('.story-form button[type="submit"]')?.click();
    await settle(fixture);
    http
      .expectOne('/api/rooms/ABC234/stories')
      .flush(
        { errors: { Title: ['Title is taken.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await settle(fixture);
    expect(root.querySelector('dialog.story-dialog')?.hasAttribute('open')).toBe(true);
    expect(root.querySelector('.story-form')?.textContent).toContain('Title is taken.');
  });

  it('shows a GitHub story with its key, state and an Open on GitHub link beside the row', async () => {
    const issue = githubStory({ id: 's-gh', title: 'Fix the login page' });
    const pr = githubStory({
      id: 's-pr',
      title: 'Add retries',
      sortOrder: 3,
      externalKey: 'acme/app#5',
      externalUrl: 'https://github.com/acme/app/pull/5',
      issueKind: 'PullRequest',
      issueState: 'Closed',
    });
    const gone = githubStory({
      id: 's-gone',
      title: 'Deleted one',
      sortOrder: 4,
      externalKey: 'acme/app#6',
      externalUrl: 'https://github.com/acme/app/issues/6',
      fetchStatus: 'Gone',
    });
    await show({ stories: [...ada.stories, issue, pr, gone] });

    const rows = Array.from(root.querySelectorAll('.story-row'));
    const chips = (row: Element) =>
      Array.from(row.querySelectorAll('.chip')).map((chip) => chip.textContent?.trim());
    expect(chips(rows[2])).toEqual(['acme/app#12', 'Open']);
    expect(chips(rows[3])).toEqual(['acme/app#5', 'PR', 'Closed']);
    expect(chips(rows[4])).toEqual(['acme/app#6', 'Deleted on GitHub']);
    expect(rows[0].querySelector('.chip')).toBeNull();
    expect(rows[0].querySelector('.story-github-link')).toBeNull();

    const link = rows[2].querySelector<HTMLAnchorElement>('a.story-github-link')!;
    expect(link.getAttribute('href')).toBe('https://github.com/acme/app/issues/12');
    expect(link.getAttribute('target')).toBe('_blank');
    expect(link.getAttribute('rel')).toBe('noopener noreferrer');
    expect(link.getAttribute('aria-label')).toBe('Open acme/app#12 on GitHub (opens in a new tab)');
    // The link sits next to the row's button, never inside it.
    expect(link.closest('button')).toBeNull();
  });

  it('never links an address that is not on github.com', async () => {
    const hostile = githubStory({ externalUrl: 'https://evil.example/acme/app/issues/12' });
    const scripted = githubStory({ id: 's-js', sortOrder: 3, externalUrl: 'javascript:alert(1)' });
    await show({ stories: [...ada.stories, hostile, scripted] });

    expect(root.querySelector('a.story-github-link')).toBeNull();
    expect(root.querySelectorAll('a[href]').length).toBe(0);
  });

  it('adds a story from a pasted link and closes the dialog', async () => {
    await show();
    button('+ New')?.click();
    await settle(fixture);
    typeInto(root, '#story-link', 'https://github.com/acme/app/issues/12');
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('.story-form button[type="submit"]')?.click();
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories/github');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ link: 'https://github.com/acme/app/issues/12' });
    request.flush({
      stories: [...ada.stories, githubStory({ sortOrder: 3 })],
      storyCounts: { active: 3, completed: 0, all: 3 },
      currentStoryId: 's-1',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);

    expect(root.querySelector('dialog.story-dialog')?.hasAttribute('open')).toBe(false);
    expect(rowTitles()).toContain('Fix the login page');
  });

  describe('adding several links', () => {
    const threeLinks = 'acme/app#3\nacme/app#1\nacme/hidden#2';

    async function pasteAndSubmit(text = threeLinks): Promise<void> {
      await show();
      button('+ New')?.click();
      await settle(fixture);
      typeInto(root, '#story-link', text);
      await settle(fixture);
      root.querySelector<HTMLButtonElement>('.story-form button[type="submit"]')?.click();
      await settle(fixture);
    }

    const results = [
      { input: 'acme/app#3', status: 'Added', key: 'acme/app#3', title: 'Three', storyId: 's-3' },
      { input: 'acme/app#1', status: 'Added', key: 'acme/app#1', title: 'One', storyId: 's-1x' },
      {
        input: 'acme/hidden#2',
        status: 'NotFound',
        message: 'Not found, or the app is not installed on acme/hidden.',
      },
    ];

    function flushThree(): void {
      http.expectOne('/api/rooms/ABC234/stories/github').flush({
        results,
        added: 2,
        change: {
          stories: [
            ...ada.stories,
            githubStory({ id: 's-3', title: 'Three', sortOrder: 3, externalKey: 'acme/app#3' }),
            githubStory({ id: 's-1x', title: 'One', sortOrder: 4, externalKey: 'acme/app#1' }),
          ],
          storyCounts: { active: 4, completed: 0, all: 4 },
          currentStoryId: 's-1',
          result: null,
        },
      });
    }

    it('sends the links in pasted order in one request and shows a result for each', async () => {
      await pasteAndSubmit();

      const request = http.expectOne('/api/rooms/ABC234/stories/github');
      expect(request.request.body).toEqual({
        links: ['acme/app#3', 'acme/app#1', 'acme/hidden#2'],
      });
      expect(root.querySelector('.bulk-summary')?.textContent).toContain('Adding… 0 of 3 so far');
      request.flush({
        results,
        added: 2,
        change: {
          stories: [
            ...ada.stories,
            githubStory({ id: 's-3', title: 'Three', sortOrder: 3 }),
            githubStory({ id: 's-1x', title: 'One', sortOrder: 4 }),
          ],
          storyCounts: { active: 4, completed: 0, all: 4 },
          currentStoryId: 's-1',
          result: null,
        },
      });
      refreshFromLive();
      await settle(fixture);

      expect(root.querySelector('dialog.story-dialog')?.hasAttribute('open')).toBe(true);
      expect(root.querySelector('.bulk-summary')?.textContent).toContain('Added 2 of 3');
      expect(root.querySelectorAll('.bulk-item')).toHaveLength(3);
      expect(root.querySelector('.bulk-retry')?.textContent).toContain('Retry failed (1)');
      expect(rowTitles()).toEqual(expect.arrayContaining(['Three', 'One']));
    });

    it('counts the stories that land while the request is still running', async () => {
      await pasteAndSubmit();
      const request = http.expectOne('/api/rooms/ABC234/stories/github');

      live.applyStoriesChanged({
        stories: [...ada.stories, githubStory({ id: 's-3', title: 'Three', sortOrder: 3 })],
        storyCounts: { active: 3, completed: 0, all: 3 },
        currentStoryId: 's-1',
        result: null,
      });
      refreshFromLive();
      await settle(fixture);

      expect(root.querySelector('.bulk-summary')?.textContent).toContain('Adding… 1 of 3 so far');
      expect(root.querySelector('progress')?.value).toBe(1);
      request.flush({ results: [], added: 0, change: null });
    });

    it('retries only the failed links and puts their new results in place', async () => {
      await pasteAndSubmit();
      flushThree();
      refreshFromLive();
      await settle(fixture);

      root.querySelector<HTMLButtonElement>('.bulk-retry')!.click();
      await settle(fixture);
      const retry = http.expectOne('/api/rooms/ABC234/stories/github');
      expect(retry.request.body).toEqual({ links: ['acme/hidden#2'] });
      expect(root.querySelector('.bulk-summary')?.textContent).toContain('Adding… 2 of 3 so far');
      retry.flush({
        results: [{ input: 'acme/hidden#2', status: 'Added', key: 'acme/hidden#2', title: 'Two' }],
        added: 1,
        change: null,
      });
      await settle(fixture);

      expect(root.querySelector('.bulk-summary')?.textContent).toContain('Added 3 of 3');
      expect(
        Array.from(root.querySelectorAll('.bulk-item')).map((item) =>
          item.getAttribute('data-status'),
        ),
      ).toEqual(['Added', 'Added', 'Added']);
      expect(root.querySelector('.bulk-retry')).toBeNull();
    });

    it('goes back to the form with the reason when the whole request fails', async () => {
      await pasteAndSubmit();
      http
        .expectOne('/api/rooms/ABC234/stories/github')
        .flush(
          { title: 'Room is closed', detail: 'This room no longer accepts changes.' },
          { status: 409, statusText: 'Conflict' },
        );
      await settle(fixture);

      expect(root.querySelector('.bulk-results')).toBeNull();
      expect(root.querySelector('#story-link')).not.toBeNull();
      expect(root.querySelector('.story-form [role="alert"]')?.textContent).toContain(
        'no longer accepts changes',
      );
    });

    it('starts a fresh form when the dialog is opened again after a finished run', async () => {
      await pasteAndSubmit();
      flushThree();
      refreshFromLive();
      await settle(fixture);

      root.querySelector<HTMLButtonElement>('.actions button.secondary')!.click();
      await settle(fixture);
      button('+ New')?.click();
      await settle(fixture);

      expect(root.querySelector('.bulk-results')).toBeNull();
      expect((root.querySelector('#story-link') as HTMLTextAreaElement).value).toBe('');
    });
  });

  describe('the default repository', () => {
    it('is sent as typed and shows what the server settled on', async () => {
      await show();
      button('+ New')?.click();
      await settle(fixture);
      typeInto(root, '#story-default-repo', 'app');
      await settle(fixture);
      root.querySelectorAll<HTMLButtonElement>('.default-repo-row button')[0].click();
      await settle(fixture);

      const request = http.expectOne('/api/rooms/ABC234/github-repository');
      expect(request.request.method).toBe('PUT');
      expect(request.request.body).toEqual({ repository: 'app' });
      request.flush({ repository: 'acme/app' });
      refreshFromLive();
      await settle(fixture);

      expect((root.querySelector('#story-default-repo') as HTMLInputElement).value).toBe(
        'acme/app',
      );
      expect(root.querySelector('#story-default-repo-hint')?.textContent).toContain('acme/app#123');
    });

    it('is cleared with an empty value, and a refusal is shown beside the field', async () => {
      await show({ room: { ...ada.room, defaultGitHubRepository: 'acme/app' } });
      button('+ New')?.click();
      await settle(fixture);
      root.querySelectorAll<HTMLButtonElement>('.default-repo-row button')[1].click();
      await settle(fixture);
      const cleared = http.expectOne('/api/rooms/ABC234/github-repository');
      expect(cleared.request.body).toEqual({ repository: null });
      cleared.flush({ repository: null });
      refreshFromLive();
      await settle(fixture);
      expect(root.querySelectorAll('.default-repo-row button')).toHaveLength(1);

      typeInto(root, '#story-default-repo', 'other-org/app');
      await settle(fixture);
      root.querySelectorAll<HTMLButtonElement>('.default-repo-row button')[0].click();
      await settle(fixture);
      http
        .expectOne('/api/rooms/ABC234/github-repository')
        .flush(
          { errors: { Repository: ['Only issues in acme can be added.'] }, title: 'Validation' },
          { status: 400, statusText: 'Bad Request' },
        );
      await settle(fixture);

      expect(root.querySelector('.default-repo [role="alert"]')?.textContent).toContain(
        'Only issues in acme can be added.',
      );
    });
  });

  it('keeps the dialog open with the reason when GitHub says no', async () => {
    await show();
    button('+ New')?.click();
    await settle(fixture);
    typeInto(root, '#story-link', 'acme/hidden#3');
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('.story-form button[type="submit"]')?.click();
    await settle(fixture);
    http.expectOne('/api/rooms/ABC234/stories/github').flush(
      {
        type: 'urn:planning-poker:github-not-found',
        title: 'Not found on GitHub',
        detail:
          "Not found, or the app is not installed on acme/hidden. Ask an org owner to add the repository to the app's installation.",
      },
      { status: 404, statusText: 'Not Found' },
    );
    await settle(fixture);

    expect(root.querySelector('dialog.story-dialog')?.hasAttribute('open')).toBe(true);
    expect(root.querySelector('.story-form [role="alert"]')?.textContent).toContain(
      'the app is not installed on acme/hidden',
    );
    expect(root.querySelector('.story-show-duplicate')).toBeNull();
  });

  it('answers a duplicate link with a button that shows the story in the list', async () => {
    const issue = githubStory({ id: 's-gh', title: 'Fix the login page' });
    await show({ stories: [...ada.stories, issue] });
    button('+ New')?.click();
    await settle(fixture);
    typeInto(root, '#story-link', 'acme/app#12');
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('.story-form button[type="submit"]')?.click();
    await settle(fixture);
    http.expectOne('/api/rooms/ABC234/stories/github').flush(
      {
        type: 'urn:planning-poker:story-duplicate',
        title: 'Already in this room',
        detail: 'Already in this room as story 3.',
        storyId: 's-gh',
        position: 3,
      },
      { status: 409, statusText: 'Conflict' },
    );
    await settle(fixture);

    expect(root.querySelector('.story-form')?.textContent).toContain(
      'Already in this room as story 3.',
    );
    root.querySelector<HTMLButtonElement>('.story-show-duplicate')!.click();
    await settle(fixture);

    expect(root.querySelector('dialog.story-dialog')?.hasAttribute('open')).toBe(false);
    expect(root.querySelector('.story-row.is-picked .story-title')?.textContent).toContain(
      'Fix the login page',
    );
    expect(root.querySelector('.story-toolbar-title')?.textContent).toContain('Fix the login page');
  });

  it('edits the picked story in the same dialog, starting from its text', async () => {
    await show();
    rowButton('Login page').click();
    await settle(fixture);
    button('Edit')?.click();
    await settle(fixture);

    expect(root.querySelector('.story-dialog h2')?.textContent).toBe('Edit story');
    expect((root.querySelector('#story-title') as HTMLInputElement).value).toBe('Login page');
    typeInto(root, '#story-title', 'Sign in page');
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('.story-form button[type="submit"]')?.click();
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories/s-2');
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({ title: 'Sign in page', description: null });
    request.flush({
      stories: [ada.stories[0], { ...login, title: 'Sign in page' }],
      storyCounts: { active: 2, completed: 0, all: 2 },
      currentStoryId: 's-1',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);
    expect(rowTitles()).toEqual(['Story 1', 'Sign in page']);
  });

  it('acts on the story on the board until another row is picked', async () => {
    await show();
    expect(root.querySelector('.story-toolbar')?.getAttribute('aria-label')).toBe(
      'Actions for Story 1',
    );
    expect(button('Estimate this story')).toBeUndefined();

    rowButton('Login page').click();
    await settle(fixture);
    expect(root.querySelector('.story-toolbar')?.getAttribute('aria-label')).toBe(
      'Actions for Login page',
    );
    expect(rowButton('Login page').getAttribute('aria-pressed')).toBe('true');
    expect(rowButton('Story 1').getAttribute('aria-pressed')).toBe('false');
    expect(button('Estimate this story')).toBeDefined();
  });

  it('selects a pending story after a reveal and moves the board', async () => {
    const first = { ...ada.stories[0], status: 'Revealed' as const, finalEstimate: '5' };
    await show({
      stories: [first, login],
      currentStoryId: 's-1',
      result: {
        storyId: 's-1',
        round: 1,
        votes: [],
        stats: {
          count: 1,
          numericCount: 1,
          average: 5,
          median: 5,
          distribution: [],
          consensus: 'Full',
          consensusCard: '5',
          nearCards: [],
        },
        finalEstimate: '5',
      },
    });

    rowButton('Login page').click();
    await settle(fixture);
    button('Estimate this story')?.click();
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories/s-2/select');
    expect(request.request.method).toBe('POST');
    request.flush({
      stories: [{ ...login, status: 'Voting' }],
      storyCounts: { active: 1, completed: 1, all: 2 },
      currentStoryId: 's-2',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);

    expect(live.snapshot()?.currentStoryId).toBe('s-2');
    expect(live.snapshot()?.result).toBeNull();
    expect(live.snapshot()?.storyCounts).toEqual({ active: 1, completed: 1, all: 2 });
    expect(tabButton('Completed').textContent).toContain('1');
    // The finished story left Active, and the new current one has the accent.
    expect(rowTitles()).toEqual(['Login page']);
    expect(root.querySelector('.story-row.is-current')).not.toBeNull();
  });

  it('locks selecting another story once anyone has voted, but still allows skip', async () => {
    await show({
      participants: [
        { ...person('p-1', 'Ada', true), role: 'Facilitator', hasVoted: true },
        person('p-2', 'Grace', true),
      ],
    });
    rowButton('Login page').click();
    await settle(fixture);

    expect(text(fixture)).toContain('Finish or skip the current story before estimating another.');
    expect(button('Estimate this story')?.disabled).toBe(true);

    rowButton('Story 1').click();
    await settle(fixture);
    const skip = button('Skip');
    expect(skip?.disabled).toBe(false);
    skip?.click();
    await settle(fixture);
    http.expectOne('/api/rooms/ABC234/stories/s-1/skip').flush({
      stories: [{ ...login, status: 'Voting' }],
      storyCounts: { active: 1, completed: 1, all: 2 },
      currentStoryId: 's-2',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);
    expect(live.snapshot()?.currentStoryId).toBe('s-2');
  });

  it('hides facilitator controls from a voter but keeps the tabs and the rows', async () => {
    await show({
      you: {
        participantId: 'p-2',
        displayName: 'Grace',
        role: 'Voter',
        vote: null,
        login: null,
        avatarUrl: null,
      },
    });

    expect(root.querySelector('dialog')).toBeNull();
    expect(root.querySelector('.story-handle')).toBeNull();
    expect(root.querySelector('.story-toolbar')).toBeNull();
    expect(button('+ New')).toBeUndefined();
    expect(root.querySelectorAll('button.story-row-main')).toHaveLength(0);
    expect(text(fixture)).not.toContain('Estimate this story');
    expect(rowTitles()).toEqual(['Story 1', 'Login page']);
    expect(text(fixture)).toContain('Current');
    expect(root.querySelectorAll('[role="tab"]')).toHaveLength(3);
  });

  it('closes the open dialog, with a message, when the facilitator role is taken over', async () => {
    await show();
    button('+ New')?.click();
    await settle(fixture);
    expect(root.querySelector('dialog.story-dialog')?.hasAttribute('open')).toBe(true);

    live.applySnapshot({
      ...ada,
      you: { ...ada.you, role: 'Voter' },
      participants: [
        person('p-1', 'Ada', true),
        { ...person('p-2', 'Grace', true), role: 'Facilitator' },
      ],
      facilitatorRevision: ada.facilitatorRevision + 1,
    });
    refreshFromLive();
    await settle(fixture);

    expect(root.querySelector('dialog')).toBeNull();
    expect(text(fixture)).toContain('You are no longer the facilitator');
  });

  it('disables everything in a closed room', async () => {
    await show({ room: { ...ada.room, status: 'Closed' } });

    expect(button('+ New')?.disabled).toBe(true);
    expect(button('Edit')?.disabled).toBe(true);
    expect(button('Move down')?.disabled).toBe(true);
    expect(root.querySelector<HTMLButtonElement>('.story-handle')?.disabled).toBe(true);
    expect(text(fixture)).toContain('The room is closed.');
  });

  it('reorders with Move down', async () => {
    await show();
    button('Move down')?.click();
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories/order');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ storyIds: ['s-2', 's-1'] });
    // The row already shows its new place while the request is out.
    expect(rowTitles()).toEqual(['Login page', 'Story 1']);
    request.flush({
      stories: [
        { ...login, sortOrder: 1 },
        { ...ada.stories[0], sortOrder: 2 },
      ],
      storyCounts: { active: 2, completed: 0, all: 2 },
      currentStoryId: 's-1',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);
    expect(rowTitles()).toEqual(['Login page', 'Story 1']);
    expect(root.querySelector('[role="status"]')?.textContent).toContain(
      'Moved Story 1 to position 2 of 2.',
    );
  });

  it('disables Move up on the first row and Move down on the last', async () => {
    await show();
    expect(button('Move up')?.disabled).toBe(true);
    expect(button('Move down')?.disabled).toBe(false);
    rowButton('Login page').click();
    await settle(fixture);
    expect(button('Move up')?.disabled).toBe(false);
    expect(button('Move down')?.disabled).toBe(true);
  });

  it('reorders from the keyboard with the arrow keys on a row handle', async () => {
    await show();
    const handle = root.querySelectorAll<HTMLButtonElement>('.story-handle')[1]!;
    expect(handle.getAttribute('aria-label')).toContain('Reorder Login page');
    handle.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true }));
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories/order');
    expect(request.request.body).toEqual({ storyIds: ['s-2', 's-1'] });
    request.flush({
      stories: [
        { ...login, sortOrder: 1 },
        { ...ada.stories[0], sortOrder: 2 },
      ],
      storyCounts: { active: 2, completed: 0, all: 2 },
      currentStoryId: 's-1',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);
    // The moved row is the one the buttons now act on.
    expect(root.querySelector('.story-toolbar')?.getAttribute('aria-label')).toBe(
      'Actions for Login page',
    );
  });

  it('ignores an arrow key at the edge of the list', async () => {
    await show();
    const handle = root.querySelector<HTMLButtonElement>('.story-handle')!;
    handle.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true }));
    await settle(fixture);
    http.expectNone('/api/rooms/ABC234/stories/order');
  });

  /** What the drop list reports: the moved row's data and where it started and ended among the rendered rows. */
  function dropEvent(movingId: string, previousIndex: number, currentIndex: number): never {
    return { item: { data: movingId }, previousIndex, currentIndex } as never;
  }

  it('reorders when a row is dropped in a new place', async () => {
    await show({ stories: [...ada.stories, pending('s-3', 'Export', 3)].slice(0, 3) });
    const dropList = fixture.debugElement
      .query(By.directive(CdkDropList))
      .injector.get(CdkDropList);
    dropList.dropped.emit(dropEvent('s-1', 0, 2));
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories/order');
    expect(request.request.body).toEqual({ storyIds: ['s-2', 's-3', 's-1'] });
    expect(rowTitles()).toEqual(['Login page', 'Export', 'Story 1']);
    request.flush({
      stories: ada.stories,
      storyCounts: { active: 2, completed: 0, all: 2 },
      currentStoryId: 's-1',
      result: null,
    });
  });

  it('works out a drop upwards, and ignores a drop where it started', async () => {
    await show({ stories: [...ada.stories, pending('s-3', 'Export', 3)].slice(0, 3) });
    const dropList = fixture.debugElement
      .query(By.directive(CdkDropList))
      .injector.get(CdkDropList);
    dropList.dropped.emit(dropEvent('s-1', 0, 0));
    await settle(fixture);
    http.expectNone('/api/rooms/ABC234/stories/order');

    dropList.dropped.emit(dropEvent('s-3', 2, 1));
    await settle(fixture);
    const request = http.expectOne('/api/rooms/ABC234/stories/order');
    expect(request.request.body).toEqual({ storyIds: ['s-1', 's-3', 's-2'] });
    request.flush({
      stories: ada.stories,
      storyCounts: { active: 2, completed: 0, all: 2 },
      currentStoryId: 's-1',
      result: null,
    });
  });

  it('measures a drop from the row itself, not from the rendered window', async () => {
    // The drop indexes count rendered rows only, so a window that starts further down shifts both of them.
    // How far the row moved (here two places up) is unchanged, and it is applied to the row's real position.
    const five = Array.from({ length: 5 }, (_, i) => pending(`w-${i}`, `W${i}`, i));
    await show({ stories: five });
    const dropList = fixture.debugElement
      .query(By.directive(CdkDropList))
      .injector.get(CdkDropList);
    dropList.dropped.emit(dropEvent('w-4', 3, 1));
    await settle(fixture);
    expect(http.expectOne('/api/rooms/ABC234/stories/order').request.body).toEqual({
      storyIds: ['w-0', 'w-1', 'w-4', 'w-2', 'w-3'],
    });
  });

  it('puts the order back and shows the error when the server refuses a move', async () => {
    await show();
    button('Move down')?.click();
    await settle(fixture);
    http
      .expectOne('/api/rooms/ABC234/stories/order')
      .flush({ title: 'Conflict' }, { status: 409, statusText: 'Conflict' });
    await settle(fixture);

    expect(rowTitles()).toEqual(['Story 1', 'Login page']);
    expect(root.querySelector('.error[role="alert"]')).not.toBeNull();
  });

  it('sends only the stories the tab shows when reordering, so the others stay where they are', async () => {
    const second = pending('s-3', 'Export', 3);
    await show({ stories: [ada.stories[0], login, second] });
    button('Move down')?.click(); // Story 1 moves below Login page
    await settle(fixture);

    expect(http.expectOne('/api/rooms/ABC234/stories/order').request.body).toEqual({
      storyIds: ['s-2', 's-1', 's-3'],
    });
  });

  describe('deleting', () => {
    const deletedChange = {
      stories: [snapshot.stories[0]],
      storyCounts: { active: 1, completed: 0, all: 1 },
      currentStoryId: 's-1',
      result: null,
    };

    it('asks first, then deletes a story nobody voted on and drops its row', async () => {
      await show();
      rowButton('Login page').click();
      await settle(fixture);
      expect(button('Delete')?.disabled).toBe(false);

      button('Delete')?.click();
      await settle(fixture);
      expect(root.querySelector('.story-confirm')?.getAttribute('aria-label')).toBe(
        'Delete Login page?',
      );
      expect(document.activeElement?.id).toBe('story-delete-confirm');
      http.expectNone('/api/rooms/ABC234/stories/s-2');

      button('Delete story')?.click();
      await settle(fixture);
      const request = http.expectOne('/api/rooms/ABC234/stories/s-2');
      expect(request.request.method).toBe('DELETE');
      request.flush(deletedChange);
      refreshFromLive();
      await settle(fixture);

      expect(rowTitles()).toEqual(['Story 1']);
      expect(root.querySelector('.story-confirm')).toBeNull();
      expect(text(fixture)).toContain('Deleted Login page.');
    });

    it('backs out of the confirmation with Escape and returns focus to Delete', async () => {
      await show();
      rowButton('Login page').click();
      await settle(fixture);
      button('Delete')?.click();
      await settle(fixture);

      document
        .getElementById('story-delete-confirm')
        ?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
      await settle(fixture);

      expect(root.querySelector('.story-confirm')).toBeNull();
      expect(document.activeElement?.id).toBe('story-delete-s-2');
    });

    it('puts focus on the list after a delete, because the row and its button are gone', async () => {
      await show();
      rowButton('Login page').click();
      await settle(fixture);
      button('Delete')?.click();
      await settle(fixture);
      button('Delete story')?.click();
      await settle(fixture);

      http.expectOne('/api/rooms/ABC234/stories/s-2').flush(deletedChange);
      refreshFromLive();
      await settle(fixture);

      expect(document.activeElement).toBe(root.querySelector('.story-viewport'));
    });

    it('lets you back out of the confirmation without sending anything', async () => {
      await show();
      rowButton('Login page').click();
      await settle(fixture);
      button('Delete')?.click();
      await settle(fixture);

      button('Cancel')?.click();
      await settle(fixture);

      expect(root.querySelector('.story-confirm')).toBeNull();
      expect(button('Delete')).toBeDefined();
      expect(rowTitles()).toEqual(['Story 1', 'Login page']);
    });

    it('cannot delete a story that has votes, and says to skip it instead', async () => {
      await show({ stories: [ada.stories[0], { ...login, voteCount: 2 }] });
      rowButton('Login page').click();
      await settle(fixture);

      expect(button('Delete')?.disabled).toBe(true);
      expect(text(fixture)).toContain('has votes, so it can be skipped but not deleted');
    });

    it('cannot delete the story on the board once someone has voted on it', async () => {
      await show({
        participants: [
          { ...person('p-1', 'Ada', true), role: 'Facilitator', hasVoted: true },
          person('p-2', 'Grace', true),
        ],
      });

      expect(button('Delete')?.disabled).toBe(true);
    });

    it('can delete the story on the board while nobody has voted', async () => {
      await show();

      expect(button('Delete')?.disabled).toBe(false);
    });

    it('shows the server refusal when a delete is turned down', async () => {
      await show();
      rowButton('Login page').click();
      await settle(fixture);
      button('Delete')?.click();
      await settle(fixture);
      button('Delete story')?.click();
      await settle(fixture);

      http
        .expectOne('/api/rooms/ABC234/stories/s-2')
        .flush(
          { title: 'Story has votes', detail: 'Skip it instead.' },
          { status: 409, statusText: 'Conflict' },
        );
      await settle(fixture);

      expect(root.querySelector('[role="alert"]')?.textContent).toContain('Skip it instead.');
      expect(rowTitles()).toEqual(['Story 1', 'Login page']);
    });

    it('offers no Delete to a voter', async () => {
      await show({
        you: {
          participantId: 'p-2',
          displayName: 'Grace',
          role: 'Voter',
          vote: null,
          login: null,
          avatarUrl: null,
        },
      });
      expect(button('Delete')).toBeUndefined();
    });

    it('disables Delete in a closed room', async () => {
      await show({ room: { ...ada.room, status: 'Closed' } });

      expect(button('Delete')?.disabled).toBe(true);
    });
  });

  describe('paging Completed and All', () => {
    const finished = (n: number): StoryInfo => ({
      ...pending(`f-${n}`, `Done ${n}`, n + 10),
      status: 'Skipped',
    });
    const range = (from: number, to: number): StoryInfo[] =>
      Array.from({ length: to - from }, (_, i) => finished(from + i));

    async function openCompleted(total = 120): Promise<void> {
      await show({ storyCounts: { active: 2, completed: total, all: total + 2 } });
      tabButton('Completed').click();
      await settle(fixture);
    }

    it('loads the first page, shows how many are loaded, and appends the next on request', async () => {
      await openCompleted();
      const first = http.expectOne((r) => r.url === '/api/rooms/ABC234/stories');
      expect(first.request.params.get('tab')).toBe('completed');
      expect(first.request.params.get('offset')).toBe('0');
      expect(first.request.params.get('limit')).toBe('50');
      first.flush({
        items: range(0, 50),
        total: 120,
        offset: 0,
        limit: 50,
        counts: emptyCounts,
      });
      await settle(fixture);

      expect(text(fixture)).toContain('Showing 50 of 120.');
      expect(root.querySelector('.story-row')?.getAttribute('aria-setsize')).toBe('50');
      expect(tabButton('Completed').textContent).toContain('120');

      button('Load more')?.click();
      await settle(fixture);
      answerPage('completed', range(50, 100), { total: 120, offset: 50 });
      await settle(fixture);

      expect(text(fixture)).toContain('Showing 100 of 120.');
      expect(root.querySelector('.story-row')?.getAttribute('aria-setsize')).toBe('100');
    });

    it('stops offering more once everything is loaded', async () => {
      await openCompleted(3);
      answerPage('completed', range(0, 3));
      await settle(fixture);

      expect(text(fixture)).toContain('Showing 3 of 3.');
      expect(button('Load more')).toBeUndefined();
    });

    it('loads the next page when the list scrolls near the end, and skips repeats', async () => {
      await openCompleted();
      answerPage('completed', range(0, 50), { total: 120 });
      await settle(fixture);

      const list = fixture.componentInstance as unknown as { scrolled(index: number): void };
      list.scrolled(10);
      await settle(fixture);
      http.expectNone((r) => r.params.get('offset') === '50');

      list.scrolled(40);
      list.scrolled(41); // while one request is out, another is not sent
      await settle(fixture);
      // A story that slipped into the next page twice is listed once.
      answerPage('completed', [finished(49), ...range(50, 60)], { total: 120, offset: 50 });
      await settle(fixture);

      expect(root.querySelector('.story-row')?.getAttribute('aria-setsize')).toBe('60');
    });

    it('reloads what was loaded when the story list changes', async () => {
      await openCompleted();
      answerPage('completed', range(0, 50), { total: 120 });
      await settle(fixture);
      button('Load more')?.click();
      await settle(fixture);
      answerPage('completed', range(50, 100), { total: 120, offset: 50 });
      await settle(fixture);

      live.applyStoriesChanged({
        stories: ada.stories,
        storyCounts: { active: 2, completed: 121, all: 123 },
        currentStoryId: 's-1',
        result: null,
      });
      refreshFromLive();
      await settle(fixture);

      // 100 are kept, fetched again in two pages.
      answerPage('completed', range(0, 50), { total: 121 });
      await settle(fixture);
      answerPage('completed', range(50, 100), { total: 121, offset: 50 });
      await settle(fixture);

      expect(text(fixture)).toContain('Showing 100 of 121.');
      expect(tabButton('Completed').textContent).toContain('121');
    });

    it('shows a page that failed to load, and can be tried again', async () => {
      await openCompleted();
      http
        .expectOne((r) => r.url === '/api/rooms/ABC234/stories')
        .flush({ title: 'Nope' }, { status: 500, statusText: 'Server Error' });
      await settle(fixture);

      expect(root.querySelector('[role="alert"]')?.textContent).toContain('Nope');

      button('Try again')?.click();
      await settle(fixture);
      answerPage('completed', range(0, 2));
      await settle(fixture);

      expect(root.querySelector('[role="alert"]')).toBeNull();
      expect(rowTitles()).toEqual(['Done 0', 'Done 1']);
    });

    it('sends only the loaded stories when reordering, and keeps the dragged order until the reload', async () => {
      await openCompleted(3);
      answerPage('completed', range(0, 3));
      await settle(fixture);
      rowButton('Done 0').click();
      await settle(fixture);

      button('Move down')?.click();
      await settle(fixture);
      const request = http.expectOne('/api/rooms/ABC234/stories/order');
      expect(request.request.body).toEqual({ storyIds: ['f-1', 'f-0', 'f-2'] });
      expect(rowTitles()).toEqual(['Done 1', 'Done 0', 'Done 2']);

      request.flush({
        stories: ada.stories,
        storyCounts: { active: 2, completed: 3, all: 5 },
        currentStoryId: 's-1',
        result: null,
      });
      refreshFromLive();
      await settle(fixture);
      // The dragged order stays on screen until the page has come back in its new order.
      expect(rowTitles()).toEqual(['Done 1', 'Done 0', 'Done 2']);
      answerPage('completed', [finished(1), finished(0), finished(2)]);
      await settle(fixture);
      expect(rowTitles()).toEqual(['Done 1', 'Done 0', 'Done 2']);
    });

    it('starts fresh when you change tabs', async () => {
      await openCompleted(3);
      answerPage('completed', range(0, 3));
      await settle(fixture);

      tabButton('All').click();
      await settle(fixture);
      expect(rowTitles()).toEqual([]);
      answerPage('all', [...ada.stories, ...range(0, 3)]);
      await settle(fixture);

      expect(rowTitles()).toEqual(['Story 1', 'Login page', 'Done 0', 'Done 1', 'Done 2']);
    });
  });

  describe('with a long backlog', () => {
    const many = Array.from({ length: 30 }, (_, i) => pending(`m-${i}`, `Story ${i + 2}`, i + 2));

    it('keeps the list short and numbers the rows for assistive technology', async () => {
      await show({ stories: [ada.stories[0], ...many] });

      expect(tabButton('All').textContent).toContain('31');
      const viewport = root.querySelector<HTMLElement>('.story-viewport')!;
      // Seven rows tall at most, however many stories there are.
      expect(viewport.style.height).toBe('394px');
      expect(viewport.getAttribute('role')).toBe('list');
      expect(viewport.getAttribute('tabindex')).toBe('0');
      const first = root.querySelector('.story-row')!;
      expect(first.getAttribute('aria-setsize')).toBe('31');
      expect(first.getAttribute('aria-posinset')).toBe('1');
      // Only the rows near the top are in the page.
      expect(root.querySelectorAll('.story-row').length).toBeLessThan(31);
    });

    it('is only as tall as its rows when there are few', async () => {
      await show();
      expect(root.querySelector<HTMLElement>('.story-viewport')?.style.height).toBe('114px');
    });
  });
});
