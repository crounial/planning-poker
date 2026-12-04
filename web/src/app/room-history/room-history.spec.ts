import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { person, settle, snapshot, text, tick } from '../../testing/test-helpers';
import { RoomHistory as HistoryPayload, RoomSnapshot } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { RoomHistory, saveFile } from './room-history';

describe('RoomHistory', () => {
  let fixture: ComponentFixture<RoomHistory>;
  let root: HTMLElement;
  let http: HttpTestingController;
  let live: RoomLive;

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
  };

  const twoRounds: HistoryPayload = {
    room: {
      code: 'ABC234',
      name: 'Sprint 42',
      deckKind: 'Custom',
      customDeck: ['S', 'M', 'L'],
      cards: ['S', 'M', 'L'],
      status: 'Open',
      createdAt: snapshot.room.createdAt,
      closedAt: null,
    },
    stories: [
      {
        id: 's-1',
        title: 'Story 1',
        description: null,
        status: 'Revealed',
        sortOrder: 1,
        currentRound: 2,
        finalEstimate: 'M',
        createdAt: snapshot.room.createdAt,
        estimatedAt: '2026-12-04T04:00:00+00:00',
        rounds: [
          {
            round: 1,
            revealed: true,
            revealedAt: null,
            finalEstimate: null,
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
            votes: [
              {
                participantId: 'p-1',
                displayName: 'Ada',
                role: 'Facilitator',
                card: 'S',
                submittedAt: snapshot.room.createdAt,
                login: null,
              },
              {
                participantId: 'p-2',
                displayName: 'Grace',
                role: 'Voter',
                card: 'L',
                submittedAt: snapshot.room.createdAt,
                login: null,
              },
            ],
          },
          {
            round: 2,
            revealed: true,
            revealedAt: '2026-12-04T04:00:00+00:00',
            finalEstimate: 'M',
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
            votes: [
              {
                participantId: 'p-1',
                displayName: 'Ada',
                role: 'Facilitator',
                card: 'M',
                submittedAt: snapshot.room.createdAt,
                login: null,
              },
              {
                participantId: 'p-2',
                displayName: 'Grace',
                role: 'Voter',
                card: 'M',
                submittedAt: snapshot.room.createdAt,
                login: null,
              },
            ],
          },
        ],
      },
    ],
    facilitatorChanges: [],
  };

  const hiddenRound: HistoryPayload = {
    ...twoRounds,
    stories: [
      {
        ...twoRounds.stories[0],
        status: 'Voting',
        currentRound: 1,
        finalEstimate: null,
        estimatedAt: null,
        rounds: [
          {
            round: 1,
            revealed: false,
            revealedAt: null,
            finalEstimate: null,
            stats: null,
            votes: [
              {
                participantId: 'p-1',
                displayName: 'Ada',
                role: 'Facilitator',
                card: null,
                submittedAt: snapshot.room.createdAt,
                login: null,
              },
            ],
          },
        ],
      },
    ],
    facilitatorChanges: [],
  };

  async function show(
    room: RoomSnapshot = ada,
    history: HistoryPayload = twoRounds,
  ): Promise<void> {
    live.start('ABC234', room);
    fixture = TestBed.createComponent(RoomHistory);
    fixture.componentRef.setInput('snapshot', live.snapshot() ?? room);
    root = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    await tick();
    http.expectOne('/api/rooms/ABC234/history').flush(history);
    await settle(fixture);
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

  it('shows the issue key and a github.com link on a story that came from GitHub, and only that', async () => {
    const withIssue: HistoryPayload = {
      ...twoRounds,
      stories: [
        { ...twoRounds.stories[0] },
        {
          ...twoRounds.stories[0],
          id: 's-2',
          title: 'Fix the login page',
          externalKey: 'acme/app#12',
          externalUrl: 'https://github.com/acme/app/issues/12',
        },
        {
          ...twoRounds.stories[0],
          id: 's-3',
          title: 'Odd one',
          externalKey: 'acme/app#13',
          externalUrl: 'https://evil.example/acme/app/issues/13',
        },
      ],
    };
    await show(ada, withIssue);

    const sources = root.querySelectorAll('.history-source');
    expect(sources).toHaveLength(2);
    const link = sources[0].querySelector('a')!;
    expect(link.getAttribute('href')).toBe('https://github.com/acme/app/issues/12');
    expect(link.getAttribute('rel')).toBe('noopener noreferrer');
    expect(link.textContent).toContain('View acme/app#12 on GitHub');
    expect(sources[0].textContent).toContain('acme/app#12');
    // A key is shown, but an address that is not github.com is never linked.
    expect(sources[1].querySelector('a')).toBeNull();
    expect(sources[1].textContent).toContain('acme/app#13');
  });

  it('lists both rounds after a re-vote, including earlier cards', async () => {
    await show();

    expect(text(fixture)).toContain('Round 1');
    expect(text(fixture)).toContain('Round 2');
    expect(text(fixture)).toContain('Ada');
    expect(text(fixture)).toContain('Grace');
    expect(root.querySelector('[aria-label="Round 1"]')?.textContent).toContain('S');
    expect(root.querySelector('[aria-label="Round 1"]')?.textContent).toContain('L');
    expect(root.querySelector('[aria-label="Round 2"]')?.textContent).toContain('Agreed: M');
  });

  it('hides cards until that round has been revealed', async () => {
    await show(ada, hiddenRound);

    expect(text(fixture)).toContain('1 person has voted');
    expect(text(fixture)).toContain('Cards stay hidden until this round is revealed');
    expect(root.querySelector('[aria-label="Round 1"]')?.textContent).not.toContain('S');
  });

  it('hides download and close from a voter', async () => {
    await show(snapshot, twoRounds);

    expect(root.querySelector('button')?.textContent).toBeUndefined();
    expect(text(fixture)).not.toContain('Download CSV');
    expect(text(fixture)).not.toContain('Close room');
  });

  it('lets the facilitator download the CSV', async () => {
    await show();
    const clicks: string[] = [];
    const objectUrl = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:history');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined);
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      clicks.push(this.download);
    });

    const button = [...root.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === 'Download CSV',
    );
    expect(button).toBeTruthy();
    button?.click();
    const request = http.expectOne('/api/rooms/ABC234/export.csv');
    expect(request.request.method).toBe('GET');
    request.flush(new Blob(['RoomCode\r\nABC234\r\n']), {
      headers: { 'Content-Disposition': 'attachment; filename=planning-poker-ABC234.csv' },
    });
    await settle(fixture);

    expect(clicks).toEqual(['planning-poker-ABC234.csv']);
    expect(objectUrl).toHaveBeenCalled();
  });

  it('lets the facilitator close the room', async () => {
    await show();
    const button = [...root.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === 'Close room',
    );
    expect(button).toBeTruthy();
    button?.click();
    const request = http.expectOne('/api/rooms/ABC234/close');
    expect(request.request.method).toBe('POST');
    request.flush({ closedAt: '2026-12-04T06:00:00+00:00' });
    await settle(fixture);

    expect(live.snapshot()?.room.status).toBe('Closed');
    expect(live.announcement()).toBe('The room was closed');
  });
});

describe('saveFile', () => {
  it('sets the download name and then revokes the object URL', () => {
    const revoke = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined);
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:file');
    const clicks: string[] = [];
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      clicks.push(this.download);
    });

    saveFile(new Blob(['x']), 'planning-poker-ABC234.json');

    expect(clicks).toEqual(['planning-poker-ABC234.json']);
    expect(revoke).toHaveBeenCalledWith('blob:file');
  });
});
