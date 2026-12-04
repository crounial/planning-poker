import { TestBed } from '@angular/core/testing';
import { MANUAL_STORY, fakeHubFactory, person, snapshot, tick } from '../../testing/test-helpers';
import { FacilitatorActivity, RoomSnapshot } from './models';
import { HUB_CONNECTION_FACTORY } from './room-hub';
import { RoomLive } from './room-live';

const initial: RoomSnapshot = {
  ...snapshot,
  you: {
    participantId: 'p-1',
    displayName: 'Ada',
    role: 'Facilitator',
    vote: null,
    login: null,
    avatarUrl: null,
  },
  participants: [person('p-1', 'Ada', false, '2026-12-04T03:00:00+00:00')],
};

describe('RoomLive', () => {
  let hubs: ReturnType<typeof fakeHubFactory>;
  let live: RoomLive;

  beforeEach(() => {
    hubs = fakeHubFactory();
    TestBed.configureTestingModule({
      providers: [RoomLive, { provide: HUB_CONNECTION_FACTORY, useValue: hubs.factory }],
    });
    live = TestBed.inject(RoomLive);
  });

  it('does nothing until started', () => {
    expect(live.status()).toBe('idle');
    expect(live.snapshot()).toBeNull();
    expect(hubs.created).toEqual([]);
  });

  it('connects for the room, shows the REST snapshot at once, and goes live once started', async () => {
    live.start('ABC234', initial);

    expect(hubs.created.map((c) => c.code)).toEqual(['ABC234']);
    expect(live.snapshot()).toEqual(initial);
    expect(live.status()).toBe('connecting');

    await tick();
    expect(live.status()).toBe('live');
    expect(hubs.last().started).toBe(1);
  });

  it('does not open a second connection for the same room', () => {
    live.start('ABC234', initial);
    live.start('ABC234', initial);

    expect(hubs.created).toHaveLength(1);
  });

  it('replaces its state with the snapshot the server pushes', async () => {
    live.start('ABC234', initial);
    await tick();
    const pushed: RoomSnapshot = {
      ...initial,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
    };

    hubs.last().emit('snapshot', pushed);

    expect(live.snapshot()).toEqual(pushed);
  });

  it('adds a participant who joins, in join order, once', () => {
    live.start('ABC234', initial);
    const later = person('p-3', 'Linus', false, '2026-12-04T03:05:00+00:00');
    const earlier = person('p-2', 'Grace', false, '2026-12-04T03:02:00+00:00');

    hubs.last().emit('participantJoined', later);
    hubs.last().emit('participantJoined', earlier);
    hubs.last().emit('participantJoined', earlier);

    expect(live.snapshot()?.participants.map((p) => p.displayName)).toEqual([
      'Ada',
      'Grace',
      'Linus',
    ]);
    expect(live.announcement()).toBe('Grace joined');
  });

  it('marks a participant online and offline when presence changes', () => {
    live.start('ABC234', {
      ...initial,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', false)],
    });
    const hub = hubs.last();

    hub.emit('presenceChanged', { participantId: 'p-2', isConnected: true, at: 'now' });
    expect(live.snapshot()?.participants.map((p) => p.isConnected)).toEqual([true, true]);
    expect(live.announcement()).toBe('Grace is online');

    hub.emit('presenceChanged', { participantId: 'p-2', isConnected: false, at: 'later' });
    expect(live.snapshot()?.participants.map((p) => p.isConnected)).toEqual([true, false]);
    expect(live.announcement()).toBe('Grace is offline');
  });

  it('ignores presence for someone it does not know and changes that change nothing', () => {
    live.start('ABC234', initial);
    const before = live.snapshot();

    hubs.last().emit('presenceChanged', { participantId: 'nobody', isConnected: true, at: 'x' });
    hubs.last().emit('presenceChanged', { participantId: 'p-1', isConnected: false, at: 'x' });

    expect(live.snapshot()).toBe(before);
    expect(live.announcement()).toBe('');
  });

  it('reports reconnecting, then live again (the server pushes a fresh snapshot after it)', async () => {
    live.start('ABC234', initial);
    await tick();

    hubs.last().dropAndRetry();
    expect(live.status()).toBe('reconnecting');

    hubs.last().recover();
    expect(live.status()).toBe('live');
  });

  it('goes offline when the connection closes, and reconnect opens a new one', async () => {
    live.start('ABC234', initial);
    await tick();

    hubs.last().giveUp();
    expect(live.status()).toBe('offline');

    live.reconnect();
    expect(hubs.created).toHaveLength(2);
    expect(live.status()).toBe('connecting');
    await tick();
    expect(live.status()).toBe('live');
  });

  it('only reconnects from the offline state', async () => {
    live.start('ABC234', initial);
    await tick();

    live.reconnect();

    expect(hubs.created).toHaveLength(1);
  });

  it('is offline when the connection cannot be started (for example not a participant)', async () => {
    hubs = fakeHubFactory();
    const failing = hubs.factory;
    hubs.factory = (code) => {
      const hub = failing(code);
      (hubs.created.at(-1)?.hub as { failStart: boolean }).failStart = true;
      return hub;
    };
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [RoomLive, { provide: HUB_CONNECTION_FACTORY, useValue: hubs.factory }],
    });
    live = TestBed.inject(RoomLive);

    live.start('ABC234', initial);
    await tick();

    expect(live.status()).toBe('offline');
  });

  it('closes the connection and forgets the room when stopped', () => {
    live.start('ABC234', initial);
    const hub = hubs.last();

    live.stop();

    expect(hub.stopped).toBe(1);
    expect(live.status()).toBe('idle');
    expect(live.snapshot()).toBeNull();
  });

  it('ignores events from a connection it already replaced', () => {
    live.start('ABC234', initial);
    const old = hubs.last();

    live.start('ZZZ999', { ...initial, room: { ...initial.room, code: 'ZZZ999' } });
    old.emit('snapshot', { ...initial, participants: [] });

    expect(live.snapshot()?.room.code).toBe('ZZZ999');
    expect(live.snapshot()?.participants).toHaveLength(1);
    expect(old.stopped).toBe(1);
  });

  it('closes the connection when its owner is destroyed', () => {
    live.start('ABC234', initial);
    const hub = hubs.last();

    TestBed.resetTestingModule();

    expect(hub.stopped).toBe(1);
  });

  describe('voting', () => {
    const voting: RoomSnapshot = {
      ...initial,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
    };
    const result = {
      storyId: 's-1',
      round: 1,
      votes: [{ participantId: 'p-1', displayName: 'Ada', card: 'M' }],
      stats: {
        count: 1,
        distribution: [{ card: 'M', count: 1 }],
        numericCount: 0,
        average: null,
        median: null,
        consensus: 'None' as const,
        consensusCard: null,
        nearCards: [],
      },
      finalEstimate: null,
    };

    it('marks who voted when a vote is pushed, once, and never touches a card', () => {
      live.start('ABC234', voting);

      hubs.last().emit('voteCast', { participantId: 'p-2', storyId: 's-1', round: 1 });
      hubs.last().emit('voteCast', { participantId: 'p-2', storyId: 's-1', round: 1 });

      const [ada, grace] = live.snapshot()?.participants ?? [];
      expect(ada.hasVoted).toBe(false);
      expect(grace.hasVoted).toBe(true);
      expect(live.snapshot()?.you.vote).toBeNull();
      expect(live.announcement()).toBe('Grace voted');
    });

    it('shows how long each card took, and moves it when the card is changed', () => {
      live.start('ABC234', voting);

      hubs.last().emit('voteCast', {
        participantId: 'p-2',
        storyId: 's-1',
        round: 1,
        voteLatencySeconds: 7,
      });
      expect(live.snapshot()?.participants[1].voteLatencySeconds).toBe(7);

      hubs.last().emit('voteCast', {
        participantId: 'p-2',
        storyId: 's-1',
        round: 1,
        voteLatencySeconds: 19,
      });
      expect(live.snapshot()?.participants[1].voteLatencySeconds).toBe(19);
      expect(live.snapshot()?.participants[0].voteLatencySeconds).toBeNull();
    });

    it('counts a first card on the story once, however often it changes', () => {
      live.start('ABC234', voting);
      const votes = (): number => live.snapshot()?.stories[0].voteCount ?? -1;

      hubs.last().emit('voteCast', { participantId: 'p-2', storyId: 's-1', round: 1 });
      hubs.last().emit('voteCast', { participantId: 'p-2', storyId: 's-1', round: 1 });
      expect(votes()).toBe(1);

      live.recordMyVote('8');
      live.recordMyVote('5');
      expect(votes()).toBe(2);

      // Your own card arrives back from the hub: already counted, but it carries your time.
      hubs.last().emit('voteCast', {
        participantId: 'p-1',
        storyId: 's-1',
        round: 1,
        voteLatencySeconds: 4,
      });
      expect(votes()).toBe(2);
      expect(live.snapshot()?.participants[0].voteLatencySeconds).toBe(4);
    });

    it('wipes the cards in place when Clear votes arrives for the same round, once', () => {
      const startedAt = '2026-12-04T03:00:00+00:00';
      const clearedAt = '2026-12-04T03:02:00+00:00';
      live.start('ABC234', {
        ...voting,
        you: { ...voting.you, vote: '5' },
        participants: voting.participants.map((p) => ({
          ...p,
          hasVoted: true,
          voteLatencySeconds: 6,
        })),
        stories: voting.stories.map((s) => ({ ...s, voteCount: 2, roundStartedAt: startedAt })),
      });

      hubs.last().emit('roundReset', { storyId: 's-1', round: 1, roundStartedAt: clearedAt });
      const first = live.snapshot();
      live.applyRoundReset({ storyId: 's-1', round: 1, roundStartedAt: clearedAt });

      expect(first?.you.vote).toBeNull();
      expect(first?.participants.every((p) => !p.hasVoted && p.voteLatencySeconds === null)).toBe(
        true,
      );
      expect(first?.stories[0]).toMatchObject({
        status: 'Voting',
        currentRound: 1,
        voteCount: 0,
        roundStartedAt: clearedAt,
      });
      expect(live.snapshot()).toBe(first);

      // A second clear in the same round is a different reset, because its clock restarted.
      live.applyRoundReset({
        storyId: 's-1',
        round: 1,
        roundStartedAt: '2026-12-04T03:03:00+00:00',
      });
      expect(live.snapshot()).not.toBe(first);
      expect(live.snapshot()?.stories[0].roundStartedAt).toBe('2026-12-04T03:03:00+00:00');
    });

    it('keeps the old cards in the count when a re-vote opens a new round', () => {
      live.start('ABC234', {
        ...voting,
        participants: voting.participants.map((p) => ({ ...p, hasVoted: true })),
        stories: voting.stories.map((s) => ({ ...s, voteCount: 2 })),
        result,
      });

      live.applyRoundReset({
        storyId: 's-1',
        round: 2,
        roundStartedAt: '2026-12-04T03:05:00+00:00',
      });

      expect(live.snapshot()?.stories[0]).toMatchObject({ currentRound: 2, voteCount: 2 });
    });

    it('ignores a vote for another story, for an unknown person, or after the reveal', () => {
      live.start('ABC234', voting);

      hubs.last().emit('voteCast', { participantId: 'p-2', storyId: 'other', round: 1 });
      hubs.last().emit('voteCast', { participantId: 'nobody', storyId: 's-1', round: 1 });
      expect(live.snapshot()?.participants.some((p) => p.hasVoted)).toBe(false);

      hubs.last().emit('revealed', result);
      hubs.last().emit('voteCast', { participantId: 'p-2', storyId: 's-1', round: 1 });
      expect(live.snapshot()?.participants.some((p) => p.hasVoted)).toBe(false);
    });

    it('remembers your own card and that you have voted', () => {
      live.start('ABC234', voting);

      live.recordMyVote('8');

      expect(live.snapshot()?.you.vote).toBe('8');
      expect(live.snapshot()?.participants.find((p) => p.id === 'p-1')?.hasVoted).toBe(true);
      expect(live.snapshot()?.participants.find((p) => p.id === 'p-2')?.hasVoted).toBe(false);
    });

    it('stores a revealed round, marks the story revealed, and applies it only once', () => {
      live.start('ABC234', voting);

      hubs.last().emit('revealed', { ...result, finalEstimate: 'M' });
      const first = live.snapshot();
      live.applyRevealed({ ...result, finalEstimate: 'M' });

      expect(first?.result?.votes).toHaveLength(1);
      expect(first?.stories[0].status).toBe('Revealed');
      expect(first?.stories[0].finalEstimate).toBe('M');
      expect(live.snapshot()).toBe(first);
      expect(live.announcement()).toBe('The cards were revealed');
    });

    it('clears votes and the result when a new round starts, and applies it only once', () => {
      live.start('ABC234', { ...voting, result, you: { ...voting.you, vote: 'M' } });

      hubs.last().emit('roundReset', { storyId: 's-1', round: 2, roundStartedAt: null });
      const first = live.snapshot();
      live.applyRoundReset({ storyId: 's-1', round: 2, roundStartedAt: null });

      expect(first?.result).toBeNull();
      expect(first?.you.vote).toBeNull();
      expect(first?.participants.every((p) => !p.hasVoted)).toBe(true);
      expect(first?.stories[0]).toEqual({
        ...voting.stories[0],
        status: 'Voting',
        currentRound: 2,
        finalEstimate: null,
      });
      expect(live.snapshot()).toBe(first);
      expect(live.announcement()).toBe('A new voting round has started');
    });

    it('replaces the backlog when stories change, and clears votes when the current story moves', () => {
      const voted: RoomSnapshot = {
        ...voting,
        you: { ...voting.you, vote: '5' },
        participants: voting.participants.map((person) =>
          person.id === 'p-1' ? { ...person, hasVoted: true } : person,
        ),
      };
      live.start('ABC234', voted);
      const change = {
        stories: [
          { ...voted.stories[0], status: 'Revealed' as const, finalEstimate: '5' },
          {
            id: 's-2',
            title: 'Login page',
            description: null,
            status: 'Voting' as const,
            sortOrder: 2,
            currentRound: 1,
            finalEstimate: null,
            voteCount: 0,
            roundStartedAt: null,
            ...MANUAL_STORY,
          },
        ],
        storyCounts: { active: 1, completed: 1, all: 2 },
        currentStoryId: 's-2',
        result: null,
      };

      hubs.last().emit('storiesChanged', change);
      const first = live.snapshot();
      live.applyStoriesChanged(change);

      expect(first?.currentStoryId).toBe('s-2');
      expect(first?.result).toBeNull();
      expect(first?.you.vote).toBeNull();
      expect(first?.participants.every((person) => !person.hasVoted)).toBe(true);
      expect(first?.stories.map((story) => story.title)).toEqual(['Story 1', 'Login page']);
      expect(live.snapshot()).toBe(first);
      expect(live.announcement()).toBe('The story list was updated');
    });

    it('takes the tab counts from the server and bumps the revision on every story change', () => {
      live.start('ABC234', voting);
      const before = live.storiesRevision();
      const change = {
        stories: voting.stories,
        storyCounts: { active: 1, completed: 4, all: 5 },
        currentStoryId: 's-1',
        result: null,
      };

      hubs.last().emit('storiesChanged', change);
      expect(live.snapshot()?.storyCounts).toEqual({ active: 1, completed: 4, all: 5 });
      expect(live.storiesRevision()).toBe(before + 1);

      // The same list again changes nothing on screen, but a paged tab still hears about it.
      const settled = live.snapshot();
      live.applyStoriesChanged(change);
      expect(live.snapshot()).toBe(settled);
      expect(live.storiesRevision()).toBe(before + 2);
    });

    it('replaces the countdown when the timer changes, and announces expiry', () => {
      live.start('ABC234', voting);
      const change = {
        timer: {
          status: 'Running' as const,
          durationSeconds: 30,
          remainingSeconds: 30,
          endsAt: '2026-12-04T03:00:30+00:00',
          serverNow: '2026-12-04T03:00:00+00:00',
        },
      };

      hubs.last().emit('timerChanged', change);
      expect(live.snapshot()?.timer.status).toBe('Running');
      expect(live.announcement()).toBe('The timer is running');

      const expired = {
        timer: {
          ...change.timer,
          status: 'Expired' as const,
          remainingSeconds: 0,
          endsAt: change.timer.endsAt,
        },
      };
      hubs.last().emit('timerExpired', expired);
      expect(live.snapshot()?.timer.status).toBe('Expired');
      expect(live.announcement()).toBe('Time is up');
      const first = live.snapshot();
      live.applyTimerChanged(expired, true);
      expect(live.snapshot()).toBe(first);
    });

    it('marks the room closed and ignores a repeat', () => {
      live.start('ABC234', voting);
      const change = { closedAt: '2026-12-04T06:00:00+00:00' };

      hubs.last().emit('roomClosed', change);
      expect(live.snapshot()?.room.status).toBe('Closed');
      expect(live.snapshot()?.room.closedAt).toBe('2026-12-04T06:00:00+00:00');
      expect(live.announcement()).toBe('The room was closed');
      const first = live.snapshot();
      live.applyRoomClosed(change);
      expect(live.snapshot()).toBe(first);
    });

    it('updates the cards when the deck changes, and ignores a repeat', () => {
      live.start('ABC234', voting);
      const change = {
        deckKind: 'TShirt' as const,
        customDeck: null,
        cards: ['XS', 'S', 'M', 'L', 'XL', '?', '☕'],
      };

      hubs.last().emit('deckChanged', change);
      const first = live.snapshot();
      live.applyDeckChanged(change);

      expect(first?.room.deckKind).toBe('TShirt');
      expect(first?.room.cards).toEqual(change.cards);
      expect(first?.room.customDeck).toBeNull();
      expect(live.snapshot()).toBe(first);
      expect(live.announcement()).toBe('The facilitator changed the deck');
    });

    it('keeps the default repository in step with the facilitator, and ignores a repeat', () => {
      live.start('ABC234', voting);
      expect(live.snapshot()?.room.defaultGitHubRepository ?? null).toBeNull();

      hubs.last().emit('gitHubRepositoryChanged', { repository: 'acme/app' });
      const first = live.snapshot();
      live.applyGitHubRepositoryChanged({ repository: 'acme/app' });

      expect(first?.room.defaultGitHubRepository).toBe('acme/app');
      expect(live.snapshot()).toBe(first);

      live.applyGitHubRepositoryChanged({ repository: null });
      expect(live.snapshot()?.room.defaultGitHubRepository).toBeNull();
    });

    it('does nothing with votes or reveals before it is started', () => {
      live.recordMyVote('8');
      live.applyRevealed(result);

      expect(live.snapshot()).toBeNull();
    });
  });

  describe('facilitator changes', () => {
    const change = (overrides: Partial<FacilitatorActivity> = {}): FacilitatorActivity => ({
      kind: 'TookOver',
      at: '2026-12-04T03:10:00+00:00',
      fromParticipantId: 'p-1',
      fromName: 'Ada',
      toParticipantId: 'p-2',
      toName: 'Grace',
      byParticipantId: 'p-2',
      byName: 'Grace',
      ...overrides,
    });
    const two: RoomSnapshot = {
      ...initial,
      participants: [
        { ...person('p-1', 'Ada', true), role: 'Facilitator' },
        person('p-2', 'Grace', true),
      ],
    };

    it('moves the role: the old facilitator becomes a voter, the new one the facilitator', () => {
      live.start('ABC234', two);

      hubs.last().emit('facilitatorChanged', { revision: 2, change: change() });

      expect(live.snapshot()?.participants.map((p) => p.role)).toEqual(['Voter', 'Facilitator']);
      expect(live.snapshot()?.you.role).toBe('Voter');
      expect(live.snapshot()?.facilitatorRevision).toBe(2);
      expect(live.snapshot()?.facilitatorActivity[0]).toEqual(change());
      expect(live.announcement()).toBe('Grace is now the facilitator');
    });

    it('turns your own controls on when you are the new facilitator', () => {
      live.start('ABC234', { ...two, you: { ...two.you, participantId: 'p-2', role: 'Voter' } });

      hubs.last().emit('facilitatorChanged', { revision: 2, change: change() });

      expect(live.snapshot()?.you.role).toBe('Facilitator');
      expect(live.announcement()).toBe('You are now the facilitator');
    });

    it('says who assigned the role', () => {
      live.start('ABC234', two);

      hubs.last().emit('facilitatorChanged', {
        revision: 2,
        change: change({ kind: 'Assigned', byParticipantId: 'p-1', byName: 'Ada' }),
      });

      expect(live.announcement()).toBe('Ada made Grace the facilitator');
    });

    it('applies a change once, and keeps only the latest ten lines', () => {
      const many = Array.from({ length: 10 }, (_, i) => change({ at: `2026-12-04T03:0${i}:00Z` }));
      live.start('ABC234', { ...two, facilitatorActivity: many, facilitatorRevision: 10 });

      hubs.last().emit('facilitatorChanged', { revision: 10, change: change() });
      expect(live.snapshot()?.facilitatorActivity).toEqual(many);

      hubs.last().emit('facilitatorChanged', { revision: 11, change: change({ toName: 'New' }) });
      expect(live.snapshot()?.facilitatorActivity).toHaveLength(10);
      expect(live.snapshot()?.facilitatorActivity[0].toName).toBe('New');
    });

    it('takes the answer of a facilitator call as the fresh state, but never an older one', () => {
      live.start('ABC234', two);
      const fresh: RoomSnapshot = {
        ...two,
        you: { ...two.you, role: 'Facilitator' },
        facilitatorRevision: 2,
        facilitatorActivity: [change()],
      };

      live.applySnapshot(fresh);
      expect(live.snapshot()).toEqual(fresh);
      expect(live.announcement()).toBe('Grace is now the facilitator');

      live.applySnapshot({ ...two, facilitatorRevision: 1 });
      expect(live.snapshot()).toEqual(fresh);
    });
  });

  describe('access revoked', () => {
    it('stops the connection and reports that access was removed', async () => {
      live.start('ABC234', initial);
      await tick();
      const hub = hubs.last();
      expect(live.revoked()).toBe(false);

      hub.emit('accessRevoked');

      expect(live.revoked()).toBe(true);
      expect(live.status()).toBe('offline');
      expect(hub.stopped).toBe(1);
    });

    it('is forgotten when a room is started again', async () => {
      live.start('ABC234', initial);
      hubs.last().emit('accessRevoked');

      live.start('ABC234', initial);

      expect(live.revoked()).toBe(false);
    });
  });
});
