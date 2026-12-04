import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { person, settle, snapshot, text } from '../../testing/test-helpers';
import { RevealedResult, RoomSnapshot, TimerInfo } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { RoomControls } from './room-controls';

const near: RevealedResult = {
  storyId: 's-1',
  round: 1,
  votes: [
    { participantId: 'p-1', displayName: 'Ada', card: '5' },
    { participantId: 'p-2', displayName: 'Grace', card: '8' },
  ],
  stats: {
    count: 2,
    distribution: [
      { card: '5', count: 1 },
      { card: '8', count: 1 },
    ],
    numericCount: 2,
    average: 6.5,
    median: 6.5,
    consensus: 'Near',
    consensusCard: null,
    nearCards: ['5', '8'],
  },
  finalEstimate: null,
};

const facilitator = {
  you: {
    participantId: 'p-1',
    displayName: 'Ada',
    role: 'Facilitator' as const,
    vote: null,
    login: null,
    avatarUrl: null,
  },
};

describe('RoomControls', () => {
  let fixture: ComponentFixture<RoomControls>;
  let root: HTMLElement;
  let http: HttpTestingController;

  async function show(overrides: Partial<RoomSnapshot> = {}): Promise<void> {
    const room: RoomSnapshot = {
      ...snapshot,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
      ...overrides,
    };
    TestBed.inject(RoomLive).start('ABC234', room);
    fixture = TestBed.createComponent(RoomControls);
    fixture.componentRef.setInput('snapshot', room);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  const button = (label: string): HTMLButtonElement | undefined =>
    [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === label);

  const timer = (overrides: Partial<TimerInfo>): TimerInfo => ({
    ...snapshot.timer,
    serverNow: new Date().toISOString(),
    ...overrides,
  });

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
  });

  afterEach(() => http.verify());

  describe('the banner', () => {
    it('says how many players the round is waiting on', async () => {
      await show({
        participants: [
          { ...person('p-1', 'Ada', true), hasVoted: true },
          person('p-2', 'Grace', true),
          person('p-3', 'Linus', true),
        ],
      });

      expect(root.querySelector('.banner-title')?.textContent).toBe('Waiting on 2 players to vote');
      expect(text(fixture)).toContain('1 of 3 have voted');
    });

    it('uses the singular for one player and says when everyone has voted', async () => {
      await show({
        participants: [
          { ...person('p-1', 'Ada', true), hasVoted: true },
          person('p-2', 'Grace', true),
        ],
      });
      expect(root.querySelector('.banner-title')?.textContent).toBe('Waiting on 1 player to vote');

      await show({
        participants: [
          { ...person('p-1', 'Ada', true), hasVoted: true },
          { ...person('p-2', 'Grace', true), hasVoted: true },
        ],
      });
      expect(root.querySelector('.banner-title')?.textContent).toBe('Everyone has voted');
    });

    it('does not count observers among the players', async () => {
      await show({
        participants: [
          person('p-1', 'Ada', true),
          { ...person('p-3', 'Linus', true), role: 'Observer' },
        ],
      });

      expect(root.querySelector('.banner-title')?.textContent).toBe('Waiting on 1 player to vote');
      expect(text(fixture)).toContain('0 of 1 have voted');
    });

    it('covers the other states: no story, no players, closed', async () => {
      await show({ stories: [], currentStoryId: null });
      expect(root.querySelector('.banner-title')?.textContent).toBe('No story is being estimated');

      await show({ participants: [{ ...person('p-3', 'Linus', true), role: 'Observer' }] });
      expect(root.querySelector('.banner-title')?.textContent).toBe('Waiting for players to join');

      await show({ room: { ...snapshot.room, status: 'Closed' } });
      expect(root.querySelector('.banner-title')?.textContent).toBe('This room is closed');
      expect(root.querySelector('button')).toBeNull();
    });
  });

  describe('after the cards are flipped', () => {
    it('shows the average, median and a near-consensus callout', async () => {
      await show({ result: near });

      expect(root.querySelector('.banner-title')?.textContent).toBe('Cards flipped');
      expect(root.querySelector('.stat-average')?.textContent).toBe('6.5');
      expect(root.querySelector('.stat-median')?.textContent).toBe('6.5');
      expect(root.querySelector('.stat-count')?.textContent).toBe('2');
      expect(root.querySelector('.consensus-near')?.textContent).toContain('5 and 8');
    });

    it('says n/a for the average of a deck with no numbers, and explains it', async () => {
      await show({
        result: {
          ...near,
          stats: { ...near.stats, numericCount: 0, average: null, median: null, consensus: 'None' },
        },
      });

      expect(root.querySelector('.stat-average')?.textContent).toBe('n/a');
      expect(root.querySelector('.consensus-none')).not.toBeNull();
      expect(text(fixture)).toContain('Average and median count only the numeric cards');
    });

    it('shows the final estimate of the story', async () => {
      await show({
        stories: [{ ...snapshot.stories[0], status: 'Revealed', finalEstimate: '5' }],
        result: near,
      });

      expect(root.querySelector('.stat-final')?.textContent).toBe('5');
    });
  });

  describe('the facilitator buttons', () => {
    it('shows none to a voter or an observer, only a hint', async () => {
      await show({});
      expect(root.querySelector('button')).toBeNull();
      expect(text(fixture)).toContain('The facilitator flips the cards');

      await show({
        you: {
          participantId: 'p-3',
          displayName: 'Linus',
          role: 'Observer',
          vote: null,
          login: null,
          avatarUrl: null,
        },
        result: near,
      });
      expect(root.querySelector('button')).toBeNull();
      expect(text(fixture)).toContain('The facilitator can start a new round');
    });

    it('disables Flip until someone has voted', async () => {
      await show(facilitator);

      expect(button('Flip cards')?.disabled).toBe(true);
      expect(text(fixture)).toContain('Flip is available once someone has voted');
    });

    it('flips the cards and shows the result', async () => {
      await show({
        ...facilitator,
        participants: [{ ...person('p-1', 'Ada', true), hasVoted: true }],
      });

      expect(button('Flip cards')?.disabled).toBe(false);
      button('Flip cards')?.click();
      const request = http.expectOne('/api/rooms/ABC234/reveal');
      expect(request.request.method).toBe('POST');
      request.flush(near);
      await settle(fixture);
    });

    it('offers Re-vote instead of Flip after a reveal, and starts a new round', async () => {
      await show({ ...facilitator, result: near });

      expect(button('Flip cards')).toBeUndefined();
      expect(button('Skip story')?.disabled).toBe(true);
      button('Re-vote')?.click();
      http
        .expectOne('/api/rooms/ABC234/revote')
        .flush({ storyId: 's-1', round: 2, roundStartedAt: '2026-12-04T03:05:00+00:00' });
      await settle(fixture);
    });

    it('puts Clear votes in the button grid, in the mockup order', async () => {
      await show(facilitator);

      const labels = [...root.querySelectorAll('.action-grid button')].map((b) =>
        b.textContent?.trim(),
      );
      expect(labels).toEqual(['Reset timer', 'Flip cards', 'Clear votes', 'Skip story']);
    });

    it('disables Clear votes until someone has voted', async () => {
      await show(facilitator);

      expect(button('Clear votes')?.disabled).toBe(true);
    });

    it('clears the hidden cards, keeps the round, and lets everyone vote again', async () => {
      await show({
        ...facilitator,
        participants: [
          { ...person('p-1', 'Ada', true), hasVoted: true, voteLatencySeconds: 5 },
          { ...person('p-2', 'Grace', true), hasVoted: true, voteLatencySeconds: 8 },
        ],
      });

      expect(button('Clear votes')?.disabled).toBe(false);
      button('Clear votes')?.click();
      const request = http.expectOne('/api/rooms/ABC234/clear-votes');
      expect(request.request.method).toBe('POST');
      request.flush({ storyId: 's-1', round: 1, roundStartedAt: '2026-12-04T03:05:00+00:00' });
      await settle(fixture);

      const live = TestBed.inject(RoomLive).snapshot();
      expect(live?.participants.every((p) => !p.hasVoted)).toBe(true);
      expect(live?.stories[0]).toMatchObject({
        currentRound: 1,
        roundStartedAt: '2026-12-04T03:05:00+00:00',
      });
    });

    it('keeps Re-vote after the flip, with Clear votes switched off', async () => {
      await show({ ...facilitator, result: near });

      expect(button('Re-vote')?.disabled).toBe(false);
      expect(button('Clear votes')?.disabled).toBe(true);
    });

    it('gives a voter no Clear votes', async () => {
      await show({
        participants: [{ ...person('p-2', 'Grace', true), hasVoted: true }],
      });

      expect(button('Clear votes')).toBeUndefined();
    });

    it('explains why Clear votes was refused', async () => {
      await show({
        ...facilitator,
        participants: [{ ...person('p-1', 'Ada', true), hasVoted: true }],
      });

      button('Clear votes')?.click();
      http
        .expectOne('/api/rooms/ABC234/clear-votes')
        .flush(
          { title: 'The cards are already showing', detail: 'Start a re-vote instead.' },
          { status: 409, statusText: 'Conflict' },
        );
      await settle(fixture);

      expect(root.querySelector('[role="alert"]')?.textContent).toContain(
        'Start a re-vote instead.',
      );
    });

    it('keeps keyboard focus in the button grid when Flip turns into Re-vote', async () => {
      await show({
        ...facilitator,
        participants: [{ ...person('p-1', 'Ada', true), hasVoted: true }],
      });
      button('Flip cards')?.focus();
      expect(document.activeElement).toBe(button('Flip cards'));

      button('Flip cards')?.click();
      http.expectOne('/api/rooms/ABC234/reveal').flush(near);
      fixture.componentRef.setInput('snapshot', TestBed.inject(RoomLive).snapshot());
      await settle(fixture);

      expect(document.activeElement).toBe(button('Re-vote'));
    });

    it('moves focus to a button that is still on when the focused one switches off', async () => {
      await show({
        ...facilitator,
        participants: [{ ...person('p-1', 'Ada', true), hasVoted: true }],
      });
      button('Clear votes')?.focus();

      button('Clear votes')?.click();
      http
        .expectOne('/api/rooms/ABC234/clear-votes')
        .flush({ storyId: 's-1', round: 1, roundStartedAt: '2026-12-04T03:05:00+00:00' });
      fixture.componentRef.setInput('snapshot', TestBed.inject(RoomLive).snapshot());
      await settle(fixture);

      expect(button('Clear votes')?.disabled).toBe(true);
      const active = document.activeElement as HTMLButtonElement;
      expect(root.querySelector('.action-grid')?.contains(active)).toBe(true);
      expect(active.disabled).toBe(false);
    });

    it('does not take focus from somewhere else on the page', async () => {
      await show({
        ...facilitator,
        participants: [{ ...person('p-1', 'Ada', true), hasVoted: true }],
      });
      const elsewhere = document.createElement('input');
      document.body.appendChild(elsewhere);
      elsewhere.focus();

      button('Flip cards')?.click();
      http.expectOne('/api/rooms/ABC234/reveal').flush(near);
      await settle(fixture);

      expect(document.activeElement).toBe(elsewhere);
      elsewhere.remove();
    });

    it('skips the current story', async () => {
      await show(facilitator);

      button('Skip story')?.click();
      const request = http.expectOne('/api/rooms/ABC234/stories/s-1/skip');
      expect(request.request.method).toBe('POST');
      request.flush({
        stories: [],
        storyCounts: { active: 0, completed: 1, all: 1 },
        currentStoryId: null,
        result: null,
      });
      await settle(fixture);
    });

    it('restarts the timer with its last length: reset, then start', async () => {
      await show({
        ...facilitator,
        timer: timer({ status: 'Running', durationSeconds: 90, remainingSeconds: 40 }),
      });

      button('Reset timer')?.click();
      http
        .expectOne('/api/rooms/ABC234/timer/reset')
        .flush({ timer: timer({ status: 'Idle', durationSeconds: 90, remainingSeconds: 90 }) });
      const start = http.expectOne('/api/rooms/ABC234/timer/start');
      expect(start.request.body).toEqual({ seconds: 90 });
      start.flush({
        timer: timer({ status: 'Running', durationSeconds: 90, remainingSeconds: 90 }),
      });
      await settle(fixture);
    });

    it('falls back to the room default, then to 60 seconds', async () => {
      await show({ ...facilitator, room: { ...snapshot.room, timerSecondsDefault: 45 } });
      button('Reset timer')?.click();
      http.expectOne('/api/rooms/ABC234/timer/reset').flush({ timer: timer({}) });
      expect(http.expectOne('/api/rooms/ABC234/timer/start').request.body).toEqual({
        seconds: 45,
      });

      await show(facilitator);
      button('Reset timer')?.click();
      http.expectOne('/api/rooms/ABC234/timer/reset').flush({ timer: timer({}) });
      expect(http.expectOne('/api/rooms/ABC234/timer/start').request.body).toEqual({
        seconds: 60,
      });
    });

    it('explains a failure', async () => {
      await show({
        ...facilitator,
        participants: [{ ...person('p-1', 'Ada', true), hasVoted: true }],
      });

      button('Flip cards')?.click();
      http
        .expectOne('/api/rooms/ABC234/reveal')
        .flush(
          { title: 'Conflict', detail: 'Nobody has voted yet.' },
          { status: 409, statusText: 'Conflict' },
        );
      await settle(fixture);

      expect(root.querySelector('.alert')?.textContent).toContain('Nobody has voted yet');
    });
  });

  it('tells everyone when the time is up, without revealing anything', async () => {
    await show({ timer: timer({ status: 'Expired', durationSeconds: 30, remainingSeconds: 0 }) });

    expect(root.querySelector('.timer-expired')?.textContent).toContain('Time is up');
    expect(root.querySelector('.timer-expired')?.getAttribute('role')).toBe('status');
    expect(root.querySelector('.consensus')).toBeNull();
  });
});
