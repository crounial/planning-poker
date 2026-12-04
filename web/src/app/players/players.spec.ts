import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { fakeHubFactory, person, settle, snapshot } from '../../testing/test-helpers';
import {
  FacilitatorActivity,
  ParticipantInfo,
  RevealedResult,
  RoomSnapshot,
} from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { Players } from './players';

const revealed: RevealedResult = {
  storyId: 's-1',
  round: 1,
  votes: [
    { participantId: 'p-1', displayName: 'Ada', card: 'M' },
    { participantId: 'p-2', displayName: 'Grace', card: 'L' },
  ],
  stats: {
    count: 2,
    distribution: [
      { card: 'M', count: 1 },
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
};

describe('Players', () => {
  let fixture: ComponentFixture<Players>;
  let root: HTMLElement;
  let http: HttpTestingController;
  let live: RoomLive;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        RoomLive,
        { provide: HUB_CONNECTION_FACTORY, useValue: fakeHubFactory().factory },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    live = TestBed.inject(RoomLive);
  });

  afterEach(() => http.verify());

  async function show(participants: ParticipantInfo[], overrides: Partial<RoomSnapshot> = {}) {
    const room = { ...snapshot, participants, ...overrides };
    live.start('ABC234', room);
    fixture = TestBed.createComponent(Players);
    fixture.componentRef.setInput('snapshot', room);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  const rows = () => [...root.querySelectorAll('.participants li')];
  const dot = (row: Element) =>
    [...(row.querySelector('.avatar-dot')?.classList ?? [])].find((c) =>
      c.startsWith('avatar-dot-'),
    );
  const state = (row: Element) => row.querySelector('.player-state')?.textContent?.trim();

  it('gives each person an avatar with a status dot, and writes the state in words', async () => {
    await show([
      { ...person('p-1', 'Ada', true), hasVoted: true, role: 'Facilitator' },
      person('p-2', 'Grace', true),
      { ...person('p-3', 'Linus', true), role: 'Observer' },
      person('p-4', 'Margaret', false),
    ]);

    expect(rows().map(dot)).toEqual([
      'avatar-dot-voted',
      'avatar-dot-pending',
      'avatar-dot-online',
      'avatar-dot-offline',
    ]);
    expect(rows().map(state)).toEqual([
      'Voted',
      'Waiting to vote',
      'Observing',
      'Offline · Waiting to vote',
    ]);
    expect(rows()[0].querySelector('.avatar')?.textContent).toContain('A');
    expect(rows()[0].querySelector('.avatar')?.getAttribute('aria-hidden')).toBe('true');
    expect(rows()[0].textContent).toContain('Facilitator');
    expect(root.querySelector('#players-heading')?.textContent).toContain('Players (4)');
  });

  it('lists connected people first and keeps the joined order within each group', async () => {
    await show([
      person('p-1', 'Ada', false),
      person('p-2', 'Grace', true),
      person('p-3', 'Linus', false),
      person('p-4', 'Margaret', true),
    ]);

    expect(
      rows().map((row) => row.querySelector('.player-name')?.textContent?.trim().split(/\s+/)[0]),
    ).toEqual(['Grace', 'Margaret', 'Ada', 'Linus']);
    expect(root.querySelectorAll('.player-offline')).toHaveLength(2);
  });

  it('marks you, and a grey offline person stays grey even after they voted', async () => {
    await show([
      { ...person('p-1', 'Ada', true), role: 'Facilitator' },
      { ...person('p-2', 'Grace', false), hasVoted: true },
    ]);

    expect(rows()[1].querySelector('.you-tag')?.textContent).toBe('you');
    expect(dot(rows()[1])).toBe('avatar-dot-offline');
    expect(state(rows()[1])).toBe('Offline · Voted');
  });

  it('shows each card beside the person once revealed, and says who did not vote', async () => {
    await show(
      [person('p-1', 'Ada', true), person('p-2', 'Grace', true), person('p-3', 'Linus', true)],
      { result: revealed },
    );

    expect([...root.querySelectorAll('.vote-card')].map((c) => c.textContent)).toEqual(['M', 'L']);
    expect(rows().map(dot)).toEqual(['avatar-dot-voted', 'avatar-dot-voted', 'avatar-dot-pending']);
    expect(state(rows()[2])).toBe('No vote');
  });

  it('shows how long each card took beside the word Voted', async () => {
    await show([
      { ...person('p-1', 'Ada', true), hasVoted: true, voteLatencySeconds: 12 },
      { ...person('p-2', 'Grace', true), hasVoted: true, voteLatencySeconds: 125 },
      { ...person('p-3', 'Linus', true), hasVoted: true },
      person('p-4', 'Margaret', true),
    ]);

    expect(rows().map((row) => state(row))).toEqual([
      'Voted · 12s',
      'Voted · 2m 05s',
      'Voted',
      'Waiting to vote',
    ]);
  });

  it('keeps the time on a revealed round, and shows none for someone who did not vote', async () => {
    await show(
      [
        { ...person('p-1', 'Ada', true), hasVoted: true, voteLatencySeconds: 3 },
        { ...person('p-2', 'Grace', true), hasVoted: true, voteLatencySeconds: 9 },
        { ...person('p-3', 'Linus', true), voteLatencySeconds: 40 },
      ],
      { result: revealed },
    );

    expect(rows().map((row) => state(row))).toEqual(['Voted · 3s', 'Voted · 9s', 'No vote']);
  });

  it('never shows a card before the reveal', async () => {
    await show([{ ...person('p-1', 'Ada', true), hasVoted: true }]);

    expect(root.querySelector('.vote-card')).toBeNull();
  });

  it('shows plain online dots when there is no story to vote on', async () => {
    await show([person('p-1', 'Ada', true), person('p-2', 'Grace', false)], {
      stories: [],
      currentStoryId: null,
    });

    expect(rows().map(dot)).toEqual(['avatar-dot-online', 'avatar-dot-offline']);
    expect(rows().map(state)).toEqual(['Online', 'Offline']);
  });

  it('shows the countdown clock in its header', async () => {
    await show([person('p-1', 'Ada', true)]);

    expect(root.querySelector('.players-head app-timer-clock .timer-clock')?.textContent).toContain(
      '00:00:00',
    );
  });

  describe('avatars and logins', () => {
    it('shows the GitHub picture of a person who has one', async () => {
      await show([
        { ...person('p-1', 'Ada', true), avatarUrl: 'https://avatars.githubusercontent.com/u/1' },
        person('p-2', 'Grace', true),
      ]);

      expect(rows()[0].querySelector('img.avatar-img')?.getAttribute('src')).toBe(
        'https://avatars.githubusercontent.com/u/1',
      );
      expect(rows()[1].querySelector('img')).toBeNull();
    });

    it('writes the login out only for people who share a display name, and always as a tooltip', async () => {
      await show([
        { ...person('p-1', 'Sam', true), login: 'sam-a' },
        { ...person('p-2', 'sam', true), login: 'sam-b' },
        person('p-3', 'Grace', true),
      ]);

      expect(rows().map((row) => row.querySelector('.player-login')?.textContent)).toEqual([
        '@sam-a',
        '@sam-b',
        undefined,
      ]);
      expect(rows()[2].querySelector('.player-name')?.getAttribute('title')).toBe('@grace');
    });
  });

  describe('facilitator controls', () => {
    const ada = { ...person('p-1', 'Ada', true), role: 'Facilitator' as const };
    const grace = person('p-2', 'Grace', true);
    const linus = { ...person('p-3', 'Linus', true), role: 'Observer' as const };
    const margaret = person('p-4', 'Margaret', false);
    const asAda = { participantId: 'p-1', displayName: 'Ada', role: 'Facilitator' as const };

    const takeOverButton = () => root.querySelector<HTMLButtonElement>('.take-over-button');
    const assignButtons = () => [...root.querySelectorAll<HTMLButtonElement>('.assign-button')];
    const youAs = (
      who: typeof asAda | { participantId: string; displayName: string; role: 'Voter' },
    ) => ({
      you: { ...snapshot.you, ...who },
    });
    const took: FacilitatorActivity = {
      kind: 'TookOver',
      at: '2026-12-04T03:10:00+00:00',
      fromParticipantId: 'p-1',
      fromName: 'Ada',
      toParticipantId: 'p-2',
      toName: 'Grace',
      byParticipantId: 'p-2',
      byName: 'Grace',
    };

    it('offers everyone but the facilitator one Take over button, and no Make facilitator', async () => {
      await show([ada, grace, linus, margaret]);

      expect(takeOverButton()?.textContent?.trim()).toBe('Take over as facilitator');
      expect(takeOverButton()?.classList).not.toContain('primary');
      expect(assignButtons()).toEqual([]);
    });

    it('lets an observer take over too', async () => {
      await show(
        [ada, grace, linus],
        youAs({ participantId: 'p-3', displayName: 'Linus', role: 'Voter' }),
      );

      expect(takeOverButton()).not.toBeNull();
    });

    it('gives the facilitator Make facilitator on every other online row, with a full accessible name, and no Take over', async () => {
      await show([ada, grace, linus, margaret], youAs(asAda));

      expect(takeOverButton()).toBeNull();
      expect(assignButtons().map((b) => b.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
        'Make facilitator Grace',
        'Make facilitator Linus',
      ]);
      const offline = rows().find((row) => row.textContent?.includes('Margaret'));
      expect(offline?.querySelector('.assign-button')).toBeNull();
      expect(
        rows()
          .find((row) => row.textContent?.includes('Ada'))
          ?.querySelector('.assign-button'),
      ).toBeNull();
    });

    it('shows no controls in a closed room', async () => {
      await show([ada, grace], { room: { ...snapshot.room, status: 'Closed' } });
      expect(takeOverButton()).toBeNull();

      await show([ada, grace], { ...youAs(asAda), room: { ...snapshot.room, status: 'Closed' } });
      expect(assignButtons()).toEqual([]);
    });

    it('stresses the offline facilitator and gives Take over the primary look', async () => {
      await show([{ ...ada, isConnected: false }, grace]);

      expect(root.querySelector('.facilitator-offline')?.textContent).toContain('Ada is offline');
      expect(takeOverButton()?.textContent?.trim()).toBe('Facilitator is offline. Take over');
      expect(takeOverButton()?.classList).toContain('primary');
    });

    it('takes over with an empty request, applies the answer, and the controls switch', async () => {
      await show([ada, grace]);

      takeOverButton()?.click();
      const request = http.expectOne('/api/rooms/ABC234/facilitator');
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({});
      const fresh: RoomSnapshot = {
        ...snapshot,
        participants: [
          { ...ada, role: 'Voter' },
          { ...grace, role: 'Facilitator' },
        ],
        you: { ...snapshot.you, role: 'Facilitator' },
        facilitatorRevision: 2,
        facilitatorActivity: [took],
      };
      request.flush(fresh);
      await settle(fixture);
      fixture.componentRef.setInput('snapshot', live.snapshot());
      await settle(fixture);

      expect(takeOverButton()).toBeNull();
      expect(assignButtons().map((b) => b.textContent?.replace(/\s+/g, ' ').trim())).toEqual([
        'Make facilitator Ada',
      ]);
      expect(root.querySelector('.activity li')?.textContent).toContain('Grace took over from Ada');
    });

    it('assigns the role to the chosen player', async () => {
      await show([ada, grace, linus], youAs(asAda));

      assignButtons()[0].click();

      const request = http.expectOne('/api/rooms/ABC234/facilitator');
      expect(request.request.body).toEqual({ participantId: 'p-2' });
      request.flush(snapshot);
    });

    it('ignores a second click while the first is in flight', async () => {
      await show([ada, grace]);

      takeOverButton()?.click();
      takeOverButton()?.click();

      http.expectOne('/api/rooms/ABC234/facilitator').flush(snapshot);
    });

    it('is a real button that the keyboard can press', async () => {
      await show([ada, grace]);

      const button = takeOverButton();
      expect(button?.tagName).toBe('BUTTON');
      expect(button?.getAttribute('type')).toBe('button');
      expect(button?.disabled).toBe(false);
    });

    it('says who is the facilitator now when a request lost the race (403)', async () => {
      await show(
        [
          { ...ada, role: 'Voter' },
          { ...grace, role: 'Facilitator' },
        ],
        youAs(asAda),
      );
      // Ada still thinks she is the facilitator in the snapshot she was given; the hub already told the room.
      fixture.componentRef.setInput('snapshot', {
        ...snapshot,
        ...youAs({ participantId: 'p-1', displayName: 'Ada', role: 'Voter' }),
        participants: [
          { ...ada, role: 'Voter' },
          { ...grace, role: 'Facilitator' },
        ],
      });
      await settle(fixture);

      takeOverButton()?.click();
      http
        .expectOne('/api/rooms/ABC234/facilitator')
        .flush({ title: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });
      await settle(fixture);

      expect(root.querySelector('.facilitator-problem')?.textContent).toContain(
        'Grace is now the facilitator',
      );
    });

    it('explains an offline target (409) and a quick second change (429)', async () => {
      await show([ada, grace], youAs(asAda));

      assignButtons()[0].click();
      http
        .expectOne('/api/rooms/ABC234/facilitator')
        .flush(
          { title: 'Conflict', detail: 'Grace is offline.' },
          { status: 409, statusText: 'x' },
        );
      await settle(fixture);
      expect(root.querySelector('.facilitator-problem')?.textContent).toContain(
        'Grace is offline.',
      );

      assignButtons()[0].click();
      http
        .expectOne('/api/rooms/ABC234/facilitator')
        .flush({ title: 'Too many' }, { status: 429, statusText: 'x' });
      await settle(fixture);
      expect(root.querySelector('.facilitator-problem')?.textContent).toContain('Wait a moment');
    });

    it('moves keyboard focus to the new facilitator row when the used button disappears', async () => {
      await show([ada, grace]);
      document.body.append(root);
      takeOverButton()?.focus();

      takeOverButton()?.click();
      const room: RoomSnapshot = {
        ...snapshot,
        participants: [
          { ...ada, role: 'Voter' },
          { ...grace, role: 'Facilitator' },
        ],
        you: { ...snapshot.you, role: 'Facilitator' },
        facilitatorRevision: 2,
        facilitatorActivity: [took],
      };
      http.expectOne('/api/rooms/ABC234/facilitator').flush(room);
      // The room page hands the new snapshot down in the same change-detection pass.
      fixture.componentRef.setInput('snapshot', room);
      await settle(fixture);

      expect(document.activeElement?.getAttribute('data-participant')).toBe('p-2');
      root.remove();
    });

    it('lists the latest activity, newest first, with the time', async () => {
      await show([ada, grace], {
        facilitatorActivity: [
          took,
          {
            ...took,
            kind: 'Assigned',
            toName: 'Ada',
            byName: 'Grace',
            at: '2026-12-04T03:05:00+00:00',
          },
          {
            ...took,
            kind: 'Created',
            toName: 'Ada',
            byName: 'Ada',
            at: '2026-12-04T03:00:00+00:00',
          },
        ],
      });

      const lines = [...root.querySelectorAll('.activity li')].map((li) =>
        li.textContent?.replace(/\s+/g, ' ').trim(),
      );
      expect(root.querySelector('#activity-heading')?.textContent).toBe('Activity');
      expect(lines).toHaveLength(3);
      expect(lines[0]).toMatch(/Grace took over from Ada$/);
      expect(lines[1]).toMatch(/Grace made Ada the facilitator$/);
      expect(lines[2]).toMatch(/Ada created the room as the facilitator$/);
      expect(root.querySelector('.activity time')?.getAttribute('datetime')).toBe(took.at);
    });
  });
});
