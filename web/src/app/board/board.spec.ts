import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { person, settle, snapshot, text } from '../../testing/test-helpers';
import { RevealedResult, RoomSnapshot } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { Board } from './board';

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

describe('Board', () => {
  let fixture: ComponentFixture<Board>;
  let root: HTMLElement;

  async function show(overrides: Partial<RoomSnapshot>): Promise<void> {
    const room: RoomSnapshot = {
      ...snapshot,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
      ...overrides,
    };
    TestBed.inject(RoomLive).start('ABC234', room);
    fixture = TestBed.createComponent(Board);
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
  });

  it('shows the average, median and a near-consensus callout with the distribution', async () => {
    await show({ result: near });

    expect(root.querySelector('.stat-average')?.textContent).toBe('6.5');
    expect(root.querySelector('.stat-median')?.textContent).toBe('6.5');
    expect(root.querySelector('.consensus-near')?.textContent).toContain('5 and 8');
    expect(root.querySelectorAll('.distribution li')).toHaveLength(2);
  });

  it('says n/a for the average of a deck with no numbers, and explains it', async () => {
    await show({
      result: {
        ...near,
        stats: { ...near.stats, numericCount: 0, average: null, median: null, consensus: 'None' },
      },
    });

    expect(root.querySelector('.stat-average')?.textContent).toBe('n/a');
    expect(text(fixture)).toContain('Average and median count only the numeric cards');
  });

  it('shows the final estimate of the story and lists voters who did not vote', async () => {
    await show({
      participants: [
        person('p-1', 'Ada', true),
        person('p-2', 'Grace', true),
        person('p-3', 'Linus', true),
      ],
      stories: [{ ...snapshot.stories[0], status: 'Revealed', finalEstimate: '5' }],
      result: near,
    });

    expect(root.querySelector('.stat-final')?.textContent).toBe('5');
    expect(root.querySelector('.votes-missing')?.textContent).toContain('Linus');
  });

  it('does not offer cards when the room is closed', async () => {
    await show({ room: { ...snapshot.room, status: 'Closed' } });

    expect(root.querySelector('.deck')).toBeNull();
    expect(text(fixture)).toContain('voting has ended');
  });

  it('does not count observers among the voters', async () => {
    await show({
      participants: [
        person('p-1', 'Ada', true),
        { ...person('p-3', 'Linus', true), role: 'Observer' },
      ],
    });

    expect(text(fixture)).toContain('0 of 1 have voted');
    expect(text(fixture)).not.toContain('Linus');
  });

  it('disables Reveal until someone has voted', async () => {
    await show({
      you: { participantId: 'p-1', displayName: 'Ada', role: 'Facilitator', vote: null },
    });

    expect(root.querySelector<HTMLButtonElement>('button.primary')?.disabled).toBe(true);
    expect(text(fixture)).toContain('Reveal is available once someone has voted');
  });

  it('shows Re-vote only to the facilitator after a reveal', async () => {
    await show({
      you: { participantId: 'p-1', displayName: 'Ada', role: 'Facilitator', vote: '5' },
      result: near,
    });
    expect(root.querySelector('button.secondary')?.textContent).toContain('Re-vote');

    await show({ result: near });
    expect(root.querySelector('button.secondary')).toBeNull();
    expect(text(fixture)).toContain('The facilitator can start a new round');
  });

  it('hides every control from an observer, including after a reveal', async () => {
    await show({
      you: { participantId: 'p-3', displayName: 'Linus', role: 'Observer', vote: null },
      participants: [
        person('p-1', 'Ada', true),
        person('p-2', 'Grace', true),
        { ...person('p-3', 'Linus', true), role: 'Observer' },
      ],
    });
    expect(root.querySelector('.deck')).toBeNull();
    expect(root.querySelector('button.primary')).toBeNull();
    expect(text(fixture)).toContain('You are observing');

    await show({
      you: { participantId: 'p-3', displayName: 'Linus', role: 'Observer', vote: null },
      result: near,
    });
    expect(root.querySelector('button.secondary')).toBeNull();
    expect(root.querySelector('.vote-card')).not.toBeNull();
  });
});
