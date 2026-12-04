import { ComponentFixture, TestBed } from '@angular/core/testing';
import { person, settle, snapshot } from '../../testing/test-helpers';
import { ParticipantInfo, RevealedResult, RoomSnapshot } from '../rooms/models';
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

  async function show(participants: ParticipantInfo[], overrides: Partial<RoomSnapshot> = {}) {
    fixture = TestBed.createComponent(Players);
    fixture.componentRef.setInput('snapshot', { ...snapshot, participants, ...overrides });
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
});
