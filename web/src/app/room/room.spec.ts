import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import {
  click,
  fakeHubFactory,
  person,
  session,
  settle,
  snapshot,
  submit,
  text,
  tick,
} from '../../testing/test-helpers';
import { RoomSnapshot } from '../rooms/models';
import { RoomsApi } from '../rooms/rooms-api';
import { RoomPage } from './room';

describe('RoomPage', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<RoomPage>;
  let root: HTMLElement;
  let hubs: ReturnType<typeof fakeHubFactory>;

  async function open(code = 'ABC234'): Promise<void> {
    fixture = TestBed.createComponent(RoomPage);
    fixture.componentRef.setInput('code', code);
    root = fixture.nativeElement as HTMLElement;
    // Not whenStable(): the resource keeps the app "unstable" until its request is answered.
    fixture.detectChanges();
    await tick();
  }

  const historyPayload = {
    room: {
      code: 'ABC234',
      name: 'Sprint 42',
      deckKind: 'Custom' as const,
      customDeck: ['S', 'M', 'L'],
      cards: ['S', 'M', 'L'],
      status: 'Open' as const,
      createdAt: snapshot.room.createdAt,
      closedAt: null as string | null,
    },
    stories: [
      {
        id: 's-1',
        title: 'Story 1',
        description: null,
        status: 'Voting' as const,
        sortOrder: 1,
        currentRound: 1,
        finalEstimate: null,
        createdAt: snapshot.room.createdAt,
        estimatedAt: null,
        rounds: [
          {
            round: 1,
            revealed: false,
            revealedAt: null,
            finalEstimate: null,
            stats: null,
            votes: [],
          },
        ],
      },
    ],
    facilitatorChanges: [],
  };

  /** Tick, answer any history GET the history view started, then settle. */
  async function settleView(): Promise<void> {
    await settle(fixture);
  }

  async function flushSnapshot(): Promise<void> {
    http.expectOne('/api/rooms/ABC234').flush(snapshot);
    await settleView();
  }

  beforeEach(() => {
    hubs = fakeHubFactory();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: HUB_CONNECTION_FACTORY, useValue: hubs.factory },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    vi.spyOn(TestBed.inject(RoomsApi), 'getHistory').mockReturnValue(of(historyPayload));
  });

  afterEach(() => http.verify());

  it('shows a loading message, then asks the API for the normalized code', async () => {
    await open(' abc234 ');

    expect(text(fixture)).toContain('Loading room');
    const request = http.expectOne('/api/rooms/ABC234');
    expect(request.request.method).toBe('GET');
    request.flush(snapshot);
    await settleView();
  });

  it('renders the room, who you are, and the participants', async () => {
    await open();
    http.expectOne('/api/rooms/ABC234').flush({
      ...snapshot,
      participants: [
        person('p-1', 'Ada', true),
        { ...person('p-2', 'Grace', true), role: 'Voter' },
      ],
    });
    await settleView();

    expect(root.querySelector('h1')?.textContent).toContain('Sprint 42');
    expect(root.querySelector('.code-large')?.textContent).toContain('ABC234');
    expect(text(fixture)).toContain('Open');
    expect(text(fixture)).toContain('Passphrase required to join');
    expect(text(fixture)).toContain('You are Grace (Voter)');
    const people = [...root.querySelectorAll('.participants li')].map((li) => li.textContent);
    expect(people).toHaveLength(2);
    expect(people[0]).toContain('Ada');
    expect(people[1]).toContain('Grace');
    expect(people[1]).toContain('you');
    expect(root.querySelector('#players-heading')?.textContent).toContain('Players (2)');
    expect(root.querySelector('.player-offline')).toBeNull();
  });

  it('shows the room deck as cards to pick from, and the current story', async () => {
    await open();
    await flushSnapshot();

    expect(
      [...root.querySelectorAll('.poker-card')].map((button) =>
        button.querySelector('.visually-hidden')?.textContent?.trim(),
      ),
    ).toEqual(['S', 'M', 'L']);
    expect(root.querySelector('#board-heading')?.textContent).toContain('Story 1');
  });

  it('lists stories when there are some', async () => {
    await open();
    http.expectOne('/api/rooms/ABC234').flush({
      ...snapshot,
      stories: [
        ...snapshot.stories,
        {
          id: 's2',
          title: 'Login page',
          description: null,
          status: 'Pending',
          sortOrder: 2,
          currentRound: 1,
          finalEstimate: null,
        },
      ],
    });
    await settleView();

    expect(root.querySelector('.story-viewport')?.textContent).toContain('Login page');
    expect(text(fixture)).not.toContain('No stories yet.');
  });

  it('marks a closed room', async () => {
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush({ ...snapshot, room: { ...snapshot.room, status: 'Closed' } });
    await settleView();

    expect(root.querySelector('.badge')?.textContent).toContain('Closed');
    expect(root.querySelector('.badge')?.classList).toContain('badge-closed');
  });

  it('offers to join when the signed-in visitor is not a participant (403), then shows the room', async () => {
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush({ title: 'Not a participant' }, { status: 403, statusText: 'Forbidden' });
    await settleView();

    expect(text(fixture)).toContain('Join room ABC234');
    expect(root.querySelector('#join-code')).toBeNull();
    expect(root.querySelector('#join-display-name')).toBeNull();

    submit(root);
    await settleView();
    http
      .expectOne('/api/rooms/ABC234/join')
      .flush({ ...session, displayName: 'Grace', role: 'Voter' });
    await tick();
    fixture.detectChanges(); // the join triggers a reload; the app is not stable until it is answered

    // Joining reloads the snapshot, now authorized by the cookie the API set.
    await flushSnapshot();
    expect(root.querySelector('h1')?.textContent).toContain('Sprint 42');
  });

  it('says so when the room does not exist (404)', async () => {
    await open('ZZZZZZ');
    http
      .expectOne('/api/rooms/ZZZZZZ')
      .flush({ title: 'Room not found' }, { status: 404, statusText: 'Not Found' });
    await settleView();

    expect(root.querySelector('h1')?.textContent).toContain('Room not found');
    expect(text(fixture)).toContain('ZZZZZZ');
    expect(root.querySelector('a[href="/"]')).not.toBeNull();
  });

  it('sends a signed-out visitor (401) to GitHub and back to this room', async () => {
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush({ type: 'urn:planning-poker:sign-in-required' }, { status: 401, statusText: 'x' });
    await settleView();

    expect(root.querySelector('h1')?.textContent).toContain('Sign in to open this room');
    const link = root.querySelector<HTMLAnchorElement>('a.button-link.primary');
    expect(link?.getAttribute('href')).toBe('/api/auth/github/login?returnUrl=%2Fr%2FABC234');
    expect(hubs.created).toEqual([]);
  });

  it('says a room from before sign-in is archived (410)', async () => {
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush({ type: 'urn:planning-poker:room-archived' }, { status: 410, statusText: 'Gone' });
    await settleView();

    expect(root.querySelector('h1')?.textContent).toContain('archived');
    expect(root.querySelector('a[href="/"]')).not.toBeNull();
    expect(hubs.created).toEqual([]);
  });

  it('shows the access-denied page for an account that left the organization (403)', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush(
        { type: 'urn:planning-poker:not-an-org-member', organization: 'fake-org' },
        { status: 403, statusText: 'Forbidden' },
      );
    await settleView();
    http
      .expectOne('/api/auth/me')
      .flush({ type: 'urn:planning-poker:not-an-org-member' }, { status: 403, statusText: 'x' });
    await settleView();

    expect(navigate).toHaveBeenCalledWith(['/access-denied'], {
      queryParams: { reason: 'not-member' },
    });
    expect(hubs.created).toEqual([]);
  });

  it('leaves for the access-denied page when the server says access was removed mid-session', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await open();
    await flushSnapshot();
    expect(hubs.created.length).toBeGreaterThan(0);

    hubs.last().emit('accessRevoked');
    await settleView();
    http
      .expectOne('/api/auth/me')
      .flush({ type: 'urn:planning-poker:not-an-org-member' }, { status: 403, statusText: 'x' });
    await settleView();

    expect(navigate).toHaveBeenCalledWith(['/access-denied'], {
      queryParams: { reason: 'not-member' },
    });
  });

  it('shows other failures and retries on request', async () => {
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush({ title: 'The server had a problem' }, { status: 500, statusText: 'Server Error' });
    await settleView();
    expect(text(fixture)).toContain('The server had a problem');

    click(root, 'button');
    await tick();
    await flushSnapshot();

    expect(root.querySelector('h1')?.textContent).toContain('Sprint 42');
  });

  it('has no access token panel: the sign-in is the identity', async () => {
    await open();
    await flushSnapshot();

    expect(root.querySelector('.token-panel')).toBeNull();
    expect(root.querySelector('#access-token')).toBeNull();
    expect(text(fixture)).not.toContain('token');
  });

  describe('copying', () => {
    let writeText: ReturnType<typeof vi.fn>;

    beforeEach(() => {
      writeText = vi.fn().mockResolvedValue(undefined);
      Object.defineProperty(navigator, 'clipboard', {
        value: { writeText },
        configurable: true,
      });
    });

    it('copies the invite link for the room', async () => {
      await open();
      await flushSnapshot();

      click(root, '.invite button');
      await settleView();

      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/r/ABC234`);
      expect(root.querySelector('[role="status"]')?.textContent).toContain('Invite link copied');
    });

    it('explains when copying is unavailable', async () => {
      writeText.mockRejectedValue(new Error('denied'));
      await open();
      await flushSnapshot();

      click(root, '.invite button');
      await settleView();

      expect(text(fixture)).toContain('Copy is not available here');
    });
  });

  describe('live updates', () => {
    const roomWith = (participants = snapshot.participants): RoomSnapshot => ({
      ...snapshot,
      participants,
    });

    async function openLive(
      participants = [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
    ) {
      await open();
      http.expectOne('/api/rooms/ABC234').flush(roomWith(participants));
      await settleView();
    }

    it('connects to the room hub once the room has loaded, and says it is live', async () => {
      await openLive();

      expect(hubs.created.map((c) => c.code)).toEqual(['ABC234']);
      expect(text(fixture)).toContain('Live');
    });

    it('does not connect when the visitor must join first or the room does not exist', async () => {
      await open();
      http
        .expectOne('/api/rooms/ABC234')
        .flush({ title: 'Not a participant' }, { status: 403, statusText: 'Forbidden' });
      await settleView();

      expect(hubs.created).toEqual([]);
    });

    it('shows a participant who joins, without a refresh', async () => {
      await openLive([person('p-2', 'Grace', true)]);

      hubs
        .last()
        .emit('participantJoined', person('p-3', 'Linus', false, '2026-12-04T03:05:00+00:00'));
      await settleView();

      expect(text(fixture)).toContain('Linus');
      expect(root.querySelectorAll('.player-offline')).toHaveLength(1);
      expect(root.querySelector('[aria-live="polite"]')?.textContent).toContain('Linus joined');
    });

    it('greys out a participant who goes offline, moves them down, and restores them', async () => {
      await openLive();
      expect(root.querySelectorAll('.player-offline')).toHaveLength(0);

      hubs.last().emit('presenceChanged', { participantId: 'p-1', isConnected: false, at: 'x' });
      await settleView();

      const names = [...root.querySelectorAll('.participants .player-name')].map(
        (name) => name.textContent?.trim().split(/\s+/)[0],
      );
      expect(names).toEqual(['Grace', 'Ada']);
      expect(root.querySelector('.player-offline')?.textContent).toContain('Ada');
      expect(root.querySelector('.player-offline')?.textContent).toContain('Offline');
      expect(root.querySelector('[aria-live="polite"]')?.textContent).toContain('Ada is offline');

      hubs.last().emit('presenceChanged', { participantId: 'p-1', isConnected: true, at: 'y' });
      await settleView();

      expect(root.querySelectorAll('.player-offline')).toHaveLength(0);
    });

    it('replaces what it shows with the snapshot the server pushes', async () => {
      await openLive([person('p-2', 'Grace', false)]);
      expect(root.querySelectorAll('.player-offline')).toHaveLength(1);
      expect(root.querySelector('#players-heading')?.textContent).toContain('Players (1)');

      hubs
        .last()
        .emit('snapshot', roomWith([person('p-1', 'Ada', true), person('p-2', 'Grace', true)]));
      await settleView();

      expect(root.querySelectorAll('.player-offline')).toHaveLength(0);
      expect(root.querySelector('#players-heading')?.textContent).toContain('Players (2)');
    });

    it('tells the user when the connection drops, and offers to reconnect', async () => {
      await openLive();

      hubs.last().dropAndRetry();
      await settleView();
      expect(text(fixture)).toContain('Trying to reconnect');

      hubs.last().giveUp();
      await settleView();
      expect(text(fixture)).toContain('will not update');

      click(root, '.live-status button');
      await settleView();

      expect(hubs.created).toHaveLength(2);
      expect(text(fixture)).toContain('Live');
    });

    it('closes the connection when the page is left', async () => {
      await openLive();
      const hub = hubs.last();

      fixture.destroy();

      expect(hub.stopped).toBe(1);
    });

    it('does not use any browser storage for the connection', async () => {
      await openLive();

      expect(hubs.created.map((c) => c.code)).toEqual(['ABC234']);
      expect(window.localStorage.length).toBe(0);
      expect(window.sessionStorage.length).toBe(0);
    });
  });

  describe('voting', () => {
    const everyone = [
      { ...person('p-1', 'Ada', true), role: 'Facilitator' as const },
      person('p-2', 'Grace', true),
    ];

    async function openVoting(overrides: Partial<RoomSnapshot> = {}): Promise<void> {
      await open();
      http
        .expectOne('/api/rooms/ABC234')
        .flush({ ...snapshot, participants: everyone, ...overrides });
      await settleView();
    }

    const buttonFor = (card: string): HTMLButtonElement =>
      [...root.querySelectorAll<HTMLButtonElement>('.poker-card')].find(
        (button) => button.querySelector('.visually-hidden')?.textContent?.trim() === card,
      ) as HTMLButtonElement;

    it('sends the card you pick and shows it as picked', async () => {
      await openVoting();

      buttonFor('M').click();
      const request = http.expectOne('/api/rooms/ABC234/votes');
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({ card: 'M' });
      request.flush(null, { status: 204, statusText: 'No Content' });
      await settleView();

      expect(buttonFor('M').getAttribute('aria-pressed')).toBe('true');
      expect(buttonFor('L').getAttribute('aria-pressed')).toBe('false');
      expect(text(fixture)).toContain('You picked M');
      expect(text(fixture)).toContain('1 of 2 have voted');
    });

    it('shows who has voted when the hub says so, and never a card', async () => {
      await openVoting();
      expect(text(fixture)).toContain('0 of 2 have voted');

      hubs.last().emit('voteCast', { participantId: 'p-1', storyId: 's-1', round: 1 });
      await settleView();

      expect(text(fixture)).toContain('1 of 2 have voted');
      const rows = [...root.querySelectorAll('.participants li')].map((li) => li.textContent);
      expect(rows[0]).toContain('Ada');
      expect(rows[0]).toContain('Voted');
      expect(rows[1]).toContain('Waiting to vote');
      expect(text(fixture)).toContain('Waiting on 1 player to vote');
      expect(root.querySelector('.vote-card')).toBeNull();
      expect(root.querySelector('[aria-live="polite"]')?.textContent).toContain('Ada voted');
    });

    it('lets only the facilitator reveal, and shows every card with the statistics', async () => {
      await openVoting({
        you: {
          participantId: 'p-1',
          displayName: 'Ada',
          role: 'Facilitator',
          vote: 'M',
          login: null,
          avatarUrl: null,
        },
        participants: everyone.map((p) => ({ ...p, hasVoted: true })),
      });
      expect(text(fixture)).toContain('2 of 2 have voted');

      click(root, 'button.primary');
      expect(text(fixture)).toContain('Everyone has voted');
      const request = http.expectOne('/api/rooms/ABC234/reveal');
      expect(request.request.method).toBe('POST');
      request.flush({
        storyId: 's-1',
        round: 1,
        votes: [
          { participantId: 'p-1', displayName: 'Ada', card: 'M' },
          { participantId: 'p-2', displayName: 'Grace', card: 'M' },
        ],
        stats: {
          count: 2,
          distribution: [{ card: 'M', count: 2 }],
          numericCount: 0,
          average: null,
          median: null,
          consensus: 'Full',
          consensusCard: 'M',
          nearCards: [],
        },
        finalEstimate: null,
      });
      await settleView();

      expect(root.querySelector('button.primary')?.textContent).toContain('Re-vote');
      expect(root.querySelector('.deck[role="group"]')).toBeNull();
      expect([...root.querySelectorAll('.vote-card')].map((c) => c.textContent)).toEqual([
        'M',
        'M',
      ]);
      expect(root.querySelector('.playing-card-result.has-votes .pc-count')?.textContent).toBe('2');
      expect(root.querySelector('.consensus-full')?.textContent).toContain('everyone chose M');
      expect(root.querySelector('.round-tag')?.textContent).toContain('Revealed');
    });

    it('shows the revealed cards to everyone when the hub pushes the reveal', async () => {
      await openVoting();

      hubs.last().emit('revealed', {
        storyId: 's-1',
        round: 1,
        votes: [
          { participantId: 'p-1', displayName: 'Ada', card: 'S' },
          { participantId: 'p-2', displayName: 'Grace', card: 'L' },
        ],
        stats: {
          count: 2,
          distribution: [
            { card: 'S', count: 1 },
            { card: 'L', count: 1 },
          ],
          numericCount: 0,
          average: null,
          median: null,
          consensus: 'None',
          consensusCard: null,
          nearCards: [],
        },
        finalEstimate: null,
      });
      await settleView();

      expect([...root.querySelectorAll('.vote-card')].map((c) => c.textContent)).toEqual([
        'S',
        'L',
      ]);
      expect(root.querySelector('.consensus-none')).not.toBeNull();
      expect(root.querySelector('[aria-live="polite"]')?.textContent).toContain('revealed');
    });

    it('hides the Reveal button from voters and the cards from observers', async () => {
      await openVoting();
      expect(root.querySelector('button.primary')).toBeNull();
      expect(text(fixture)).toContain('The facilitator flips the cards');

      hubs.last().emit('snapshot', {
        ...snapshot,
        you: { ...snapshot.you, role: 'Observer' },
        participants: everyone,
      });
      await settleView();

      expect(root.querySelector('.deck')).toBeNull();
      expect(text(fixture)).toContain('You are observing');
      expect(root.querySelector('.player-state')?.textContent).toBeTruthy();
    });

    it('lets only the facilitator start a re-vote, and returns the board to hidden voting', async () => {
      const revealed = {
        storyId: 's-1',
        round: 1,
        votes: [
          { participantId: 'p-1', displayName: 'Ada', card: 'M' },
          { participantId: 'p-2', displayName: 'Grace', card: 'M' },
        ],
        stats: {
          count: 2,
          distribution: [{ card: 'M', count: 2 }],
          numericCount: 0,
          average: null,
          median: null,
          consensus: 'Full' as const,
          consensusCard: 'M',
          nearCards: [],
        },
        finalEstimate: null,
      };
      await openVoting({
        you: {
          participantId: 'p-1',
          displayName: 'Ada',
          role: 'Facilitator',
          vote: 'M',
          login: null,
          avatarUrl: null,
        },
        participants: everyone.map((p) => ({ ...p, hasVoted: true })),
        result: revealed,
        stories: [{ ...snapshot.stories[0], status: 'Revealed' as const }],
      });
      expect(text(fixture)).toContain('everyone chose M');

      const revote = [...root.querySelectorAll('button')].find(
        (b) => b.textContent?.trim() === 'Re-vote',
      );
      expect(revote).toBeTruthy();
      revote?.click();
      const request = http.expectOne('/api/rooms/ABC234/revote');
      expect(request.request.method).toBe('POST');
      request.flush({ storyId: 's-1', round: 2 });
      await settleView();

      expect(root.querySelector('.deck[role="group"]')).not.toBeNull();
      expect(root.querySelector('.deck-results')).toBeNull();
      expect(root.querySelector('.vote-card')).toBeNull();
      expect(text(fixture)).toContain('0 of 2 have voted');
      expect(root.querySelector('#board-heading')?.textContent).toContain('Voting');
    });

    it('hides Re-vote from voters', async () => {
      await openVoting({
        result: {
          storyId: 's-1',
          round: 1,
          votes: [{ participantId: 'p-2', displayName: 'Grace', card: 'M' }],
          stats: {
            count: 1,
            distribution: [{ card: 'M', count: 1 }],
            numericCount: 0,
            average: null,
            median: null,
            consensus: 'None',
            consensusCard: null,
            nearCards: [],
          },
          finalEstimate: null,
        },
      });

      expect(text(fixture)).toContain('The facilitator can start a new round');
      expect([...root.querySelectorAll('button')].map((b) => b.textContent?.trim())).not.toContain(
        'Re-vote',
      );
    });

    it('explains a failed vote', async () => {
      await openVoting();

      buttonFor('S').click();
      http
        .expectOne('/api/rooms/ABC234/votes')
        .flush(
          { title: 'Conflict', detail: 'Voting on this story has finished.' },
          { status: 409, statusText: 'Conflict' },
        );
      await settleView();

      expect(root.querySelector('.alert')?.textContent).toContain(
        'Voting on this story has finished',
      );
      expect(buttonFor('S').getAttribute('aria-pressed')).toBe('false');
    });

    it('shows nothing to vote on when the room has no current story', async () => {
      await openVoting({
        stories: [],
        storyCounts: { active: 0, completed: 0, all: 0 },
        currentStoryId: null,
      });

      expect(root.querySelector('.deck')).toBeNull();
      expect(text(fixture)).toContain('No story is being estimated.');
      expect(text(fixture)).toContain('No stories yet.');
    });
  });

  describe('the settings dialog and the deck picker', () => {
    const openSettings = async () => {
      click(root, '.settings-button');
      await settleView();
    };

    it('is shown only to the facilitator, and only while the dialog is open', async () => {
      await open();
      await flushSnapshot();
      // The default snapshot is Grace the voter: the button says History and the dialog has no deck.
      expect(root.querySelector('.settings-button')?.textContent).toContain('History');
      expect(root.querySelector('app-deck-picker')).toBeNull();
      await openSettings();
      expect(root.querySelector('#settings-heading')?.textContent).toBe('Room history');
      expect(root.querySelector('app-deck-picker')).toBeNull();
      expect(root.querySelector('app-room-history')).not.toBeNull();

      hubs.last().emit('snapshot', {
        ...snapshot,
        you: {
          participantId: 'p-1',
          displayName: 'Ada',
          role: 'Facilitator',
          vote: null,
          login: null,
          avatarUrl: null,
        },
      });
      await settleView();

      expect(root.querySelector('.settings-button')?.textContent).toContain('Settings');
      expect(root.querySelector('#settings-heading')?.textContent).toBe('Settings');
      expect(root.querySelector('app-deck-picker')).not.toBeNull();
      expect(root.querySelector('app-round-timer')).not.toBeNull();
      expect(text(fixture)).toContain('blocked once anyone has voted');
    });

    it('locks the picker after a vote, and unlocks it after a re-vote', async () => {
      await open();
      http.expectOne('/api/rooms/ABC234').flush({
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
      });
      await settleView();
      expect(root.querySelector('app-deck-picker')).toBeNull();
      await openSettings();
      expect(root.querySelector<HTMLSelectElement>('#room-deck')?.disabled).toBe(false);

      hubs.last().emit('voteCast', { participantId: 'p-2', storyId: 's-1', round: 1 });
      await settleView();
      expect(root.querySelector<HTMLSelectElement>('#room-deck')?.disabled).toBe(true);
      expect(root.querySelector('app-deck-picker .deck-locked')?.textContent).toContain(
        'once anyone has voted',
      );

      hubs.last().emit('roundReset', { storyId: 's-1', round: 2 });
      await settleView();
      expect(root.querySelector<HTMLSelectElement>('#room-deck')?.disabled).toBe(false);
      expect(root.querySelector('app-deck-picker .deck-locked')).toBeNull();
    });
  });
});
