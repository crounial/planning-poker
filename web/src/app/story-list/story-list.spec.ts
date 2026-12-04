import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { person, settle, snapshot, text, typeInto } from '../../testing/test-helpers';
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
  };

  const ada: RoomSnapshot = {
    ...snapshot,
    you: { participantId: 'p-1', displayName: 'Ada', role: 'Facilitator', vote: null },
    participants: [
      { ...person('p-1', 'Ada', true), role: 'Facilitator' },
      person('p-2', 'Grace', true),
    ],
    stories: [...snapshot.stories, login],
  };

  async function show(overrides: Partial<RoomSnapshot> = {}): Promise<void> {
    const room: RoomSnapshot = {
      ...ada,
      ...overrides,
      room: { ...ada.room, ...overrides.room },
      you: overrides.you ?? ada.you,
      stories: overrides.stories ?? ada.stories,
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

  it('filters by tab: Completed holds revealed and skipped stories that are not on the board', async () => {
    const done = { ...pending('s-3', 'Done', 3), status: 'Revealed' as const, finalEstimate: '8' };
    const skipped = { ...pending('s-4', 'Skipped one', 4), status: 'Skipped' as const };
    await show({
      stories: [...ada.stories, login, done, skipped].filter((s, i, a) => a.indexOf(s) === i),
    });
    expect(tabButton('Active').textContent).toContain('2');
    expect(tabButton('Completed').textContent).toContain('2');
    expect(tabButton('All').textContent).toContain('4');

    tabButton('Completed').click();
    await settle(fixture);
    expect(rowTitles()).toEqual(['Done', 'Skipped one']);
    expect(root.querySelector('.story-row')?.textContent).toContain('8');
    expect(root.querySelector('.story-row')?.hasAttribute('aria-current')).toBe(false);

    tabButton('All').click();
    await settle(fixture);
    expect(rowTitles()).toEqual(['Story 1', 'Login page', 'Done', 'Skipped one']);
    expect(root.querySelector('.story-row.is-current .story-title')?.textContent).toContain(
      'Story 1',
    );
    expect(root.querySelector('.story-row.is-current')?.getAttribute('aria-current')).toBe('true');
  });

  it('shows an empty message per tab', async () => {
    await show({ stories: [{ ...ada.stories[0], status: 'Revealed' }], currentStoryId: null });
    expect(text(fixture)).toContain('Nothing left to estimate.');
    tabButton('Completed').click();
    await settle(fixture);
    expect(rowTitles()).toEqual(['Story 1']);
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
    expect(tabButton('Completed').getAttribute('aria-selected')).toBe('true');
    expect(tabButton('Completed').getAttribute('tabindex')).toBe('0');
    expect(tabButton('Active').getAttribute('tabindex')).toBe('-1');
    key('End');
    await settle(fixture);
    expect(tabButton('All').getAttribute('aria-selected')).toBe('true');
    key('ArrowRight');
    await settle(fixture);
    expect(tabButton('Active').getAttribute('aria-selected')).toBe('true');
    key('ArrowLeft');
    await settle(fixture);
    expect(tabButton('All').getAttribute('aria-selected')).toBe('true');
    key('Home');
    await settle(fixture);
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
      stories: [first, { ...login, status: 'Voting' }],
      currentStoryId: 's-2',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);

    expect(live.snapshot()?.currentStoryId).toBe('s-2');
    expect(live.snapshot()?.result).toBeNull();
    expect(live.snapshot()?.stories[0].finalEstimate).toBe('5');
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
      stories: [
        { ...ada.stories[0], status: 'Skipped' },
        { ...login, status: 'Voting' },
      ],
      currentStoryId: 's-2',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);
    expect(live.snapshot()?.currentStoryId).toBe('s-2');
  });

  it('hides facilitator controls from a voter but keeps the tabs and the rows', async () => {
    await show({
      you: { participantId: 'p-2', displayName: 'Grace', role: 'Voter', vote: null },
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
    request.flush({ stories: ada.stories, currentStoryId: 's-1', result: null });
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
    request.flush({ stories: ada.stories, currentStoryId: 's-1', result: null });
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

  it('keeps hidden stories in place when moving inside a tab', async () => {
    const done = { ...pending('s-0', 'Done', 0), status: 'Revealed' as const };
    const second = pending('s-3', 'Export', 3);
    await show({ stories: [done, ada.stories[0], login, second] });
    button('Move down')?.click(); // Story 1 moves below Login page
    await settle(fixture);

    expect(http.expectOne('/api/rooms/ABC234/stories/order').request.body).toEqual({
      storyIds: ['s-0', 's-2', 's-1', 's-3'],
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
