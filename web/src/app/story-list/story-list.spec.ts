import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { person, settle, snapshot, text } from '../../testing/test-helpers';
import { RoomSnapshot, StoryInfo } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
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
  });

  afterEach(() => http.verify());

  it('lets the facilitator add a story and updates the live list', async () => {
    await show();
    const title = root.querySelector('#new-story-title') as HTMLInputElement;
    title.value = 'Export';
    title.dispatchEvent(new Event('input'));
    await settle(fixture);
    root.querySelector<HTMLButtonElement>('.story-add button[type="submit"]')?.click();
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ title: 'Export', description: null });
    request.flush({
      stories: [
        ...ada.stories,
        {
          id: 's-3',
          title: 'Export',
          description: null,
          status: 'Pending',
          sortOrder: 3,
          currentRound: 1,
          finalEstimate: null,
        },
      ],
      currentStoryId: 's-1',
      result: null,
    });
    refreshFromLive();
    await settle(fixture);

    expect(text(fixture)).toContain('Export');
    expect(live.snapshot()?.stories.map((story) => story.title)).toEqual([
      'Story 1',
      'Login page',
      'Export',
    ]);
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

    const estimate = Array.from(root.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Estimate this story',
    );
    estimate?.click();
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
  });

  it('locks selecting another story once anyone has voted, but still allows skip', async () => {
    await show({
      participants: [
        { ...person('p-1', 'Ada', true), role: 'Facilitator', hasVoted: true },
        person('p-2', 'Grace', true),
      ],
    });

    expect(text(fixture)).toContain('Finish or skip the current story before estimating another.');
    const estimate = Array.from(root.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Estimate this story',
    );
    expect(estimate?.disabled).toBe(true);

    const skip = Array.from(root.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Skip',
    );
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

  it('hides facilitator controls from a voter', async () => {
    await show({
      you: { participantId: 'p-2', displayName: 'Grace', role: 'Voter', vote: null },
    });

    expect(root.querySelector('#new-story-title')).toBeNull();
    expect(text(fixture)).not.toContain('Add story');
    expect(text(fixture)).not.toContain('Estimate this story');
    expect(text(fixture)).toContain('Login page');
    expect(text(fixture)).toContain('Current');
  });

  it('reorders with Move down', async () => {
    await show();
    const down = Array.from(root.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Move down',
    );
    down?.click();
    await settle(fixture);

    const request = http.expectOne('/api/rooms/ABC234/stories/order');
    expect(request.request.method).toBe('PUT');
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
    expect(live.snapshot()?.stories.map((story) => story.title)).toEqual(['Login page', 'Story 1']);
  });
});
