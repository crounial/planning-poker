import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  choose,
  person,
  settle,
  snapshot,
  submit,
  text,
  typeInto,
} from '../../testing/test-helpers';
import { RoomSnapshot } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { DeckPicker } from './deck-picker';

describe('DeckPicker', () => {
  let fixture: ComponentFixture<DeckPicker>;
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
    room: { ...snapshot.room, deckKind: 'Fibonacci', customDeck: null, cards: ['0', '1', '2'] },
  };

  async function show(overrides: Partial<RoomSnapshot> = {}): Promise<void> {
    const room: RoomSnapshot = { ...ada, ...overrides, room: { ...ada.room, ...overrides.room } };
    live.start('ABC234', room);
    fixture = TestBed.createComponent(DeckPicker);
    fixture.componentRef.setInput('snapshot', room);
    root = fixture.nativeElement as HTMLElement;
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

  it('lets the facilitator switch to T-shirt sizes and updates the live room', async () => {
    await show();
    expect(text(fixture)).toContain('blocked once anyone has voted, or while a result is showing');
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(true);

    choose(root, '#room-deck', 'TShirt');
    await settle(fixture);
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(false);

    submit(root);
    const request = http.expectOne('/api/rooms/ABC234/deck');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ deckKind: 'TShirt' });
    request.flush({
      deckKind: 'TShirt',
      customDeck: null,
      cards: ['XS', 'S', 'M', 'L', 'XL', '?', '☕'],
    });
    await settle(fixture);

    expect(live.snapshot()?.room.deckKind).toBe('TShirt');
    expect(live.snapshot()?.room.cards).toContain('XS');
  });

  it('asks for custom cards, sends assigned values, and rejects a bad list without calling the API', async () => {
    await show();
    choose(root, '#room-deck', 'Custom');
    await settle(fixture);
    expect(root.querySelector('#room-custom-deck')).not.toBeNull();
    expect(text(fixture)).toContain('Label=number');

    typeInto(root, '#room-custom-deck', 'only-one');
    submit(root);
    await settle(fixture);
    http.expectNone('/api/rooms/ABC234/deck');
    expect(text(fixture)).toContain('Enter 2 to 20 cards');

    typeInto(root, '#room-custom-deck', 'S=1, M=2, L=3, ?');
    submit(root);
    await settle(fixture);
    const request = http.expectOne('/api/rooms/ABC234/deck');
    expect(request.request.body).toEqual({
      deckKind: 'Custom',
      customDeck: ['S=1', 'M=2', 'L=3', '?'],
    });
    request.flush({
      deckKind: 'Custom',
      customDeck: ['S=1', 'M=2', 'L=3', '?'],
      cards: ['S', 'M', 'L', '?'],
    });
    await settle(fixture);
    expect(live.snapshot()?.room.cards).toEqual(['S', 'M', 'L', '?']);
  });

  it('prefills a custom deck from the room and leaves Save disabled until it changes', async () => {
    await show({
      room: {
        ...ada.room,
        deckKind: 'Custom',
        customDeck: ['S=1', 'M=2'],
        cards: ['S', 'M'],
      },
    });
    expect(root.querySelector<HTMLSelectElement>('#room-deck')?.value).toBe('Custom');
    expect(root.querySelector<HTMLInputElement>('#room-custom-deck')?.value).toBe('S=1, M=2');
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(true);
  });

  it('disables the controls and explains the policy once someone has voted', async () => {
    await show({
      participants: ada.participants.map((p) => (p.id === 'p-2' ? { ...p, hasVoted: true } : p)),
    });

    expect(root.querySelector<HTMLSelectElement>('#room-deck')?.disabled).toBe(true);
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(true);
    expect(root.querySelector('.deck-locked')?.textContent).toContain(
      'cannot change once anyone has voted',
    );
  });

  it('disables the controls while a result is showing', async () => {
    await show({
      result: {
        storyId: 's-1',
        round: 1,
        votes: [{ participantId: 'p-1', displayName: 'Ada', card: '5' }],
        stats: {
          count: 1,
          distribution: [{ card: '5', count: 1 }],
          numericCount: 1,
          average: 5,
          median: 5,
          consensus: 'None',
          consensusCard: null,
          nearCards: [],
        },
        finalEstimate: null,
      },
    });

    expect(root.querySelector<HTMLSelectElement>('#room-deck')?.disabled).toBe(true);
    expect(root.querySelector('.deck-locked')?.textContent).toContain(
      'cannot change while a result is showing',
    );
  });

  it('shows a closed-room reason and does not offer to save', async () => {
    await show({ room: { ...ada.room, status: 'Closed' } });

    expect(root.querySelector('.deck-locked')?.textContent).toContain('closed');
    expect(root.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(true);
  });

  it('shows the server problem when a change is refused', async () => {
    await show();
    choose(root, '#room-deck', 'TShirt');
    await settle(fixture);
    submit(root);

    http
      .expectOne('/api/rooms/ABC234/deck')
      .flush(
        { title: 'A round is in progress', detail: 'Change the deck before anyone has voted.' },
        { status: 409, statusText: 'Conflict' },
      );
    await settle(fixture);

    expect(root.querySelector('.alert')?.textContent).toContain(
      'Change the deck before anyone has voted',
    );
  });
});
