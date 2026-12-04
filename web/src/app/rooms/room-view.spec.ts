import { person, snapshot } from '../../testing/test-helpers';
import {
  AVATAR_TONES,
  avatarTone,
  cardName,
  currentResult,
  currentStory,
  formatClock,
  formatLatency,
  initialOf,
  votersOf,
} from './room-view';

describe('room view helpers', () => {
  it('finds the current story, and the result only when it belongs to it', () => {
    expect(currentStory(snapshot)?.id).toBe('s-1');
    expect(currentStory({ ...snapshot, currentStoryId: null })).toBeNull();

    const result = {
      storyId: 's-1',
      round: 1,
      votes: [],
      stats: {
        count: 0,
        distribution: [],
        numericCount: 0,
        average: null,
        median: null,
        consensus: 'None' as const,
        consensusCard: null,
        nearCards: [],
      },
      finalEstimate: null,
    };
    expect(currentResult({ ...snapshot, result })?.round).toBe(1);
    expect(currentResult({ ...snapshot, result: { ...result, storyId: 'other' } })).toBeNull();
    expect(currentResult(snapshot)).toBeNull();
  });

  it('leaves observers out of the voters', () => {
    const observer = { ...person('p-9', 'Linus', true), role: 'Observer' as const };
    const room = { ...snapshot, participants: [person('p-1', 'Ada', true), observer] };

    expect(votersOf(room).map((p) => p.displayName)).toEqual(['Ada']);
  });

  it('names the coffee card', () => {
    expect(cardName('\u2615')).toBe('Coffee break');
    expect(cardName('13')).toBe('13');
  });

  it('takes the first letter for an avatar, whatever the case or script', () => {
    expect(initialOf('  blake ')).toBe('B');
    expect(initialOf('éloïse')).toBe('É');
    expect(initialOf('😀 smile')).toBe('😀');
    expect(initialOf('   ')).toBe('?');
  });

  it('gives a name the same colour slot every time, ignoring case and spaces', () => {
    expect(avatarTone('Blake')).toBe(avatarTone(' blake '));
    for (const name of ['Ada', 'Grace', 'Linus', 'Margaret', '', '😀']) {
      expect(avatarTone(name)).toBeGreaterThanOrEqual(0);
      expect(avatarTone(name)).toBeLessThan(AVATAR_TONES);
    }
    const used = new Set(['Ada', 'Grace', 'Linus', 'Margaret', 'Blake', 'Dana'].map(avatarTone));
    expect(used.size).toBeGreaterThan(2);
  });

  it('formats how long a card took', () => {
    expect(formatLatency(0)).toBe('0s');
    expect(formatLatency(12)).toBe('12s');
    expect(formatLatency(59.9)).toBe('59s');
    expect(formatLatency(60)).toBe('1m 00s');
    expect(formatLatency(125)).toBe('2m 05s');
    expect(formatLatency(-3)).toBe('0s');
  });

  it('formats seconds as hh:mm:ss', () => {
    expect(formatClock(0)).toBe('00:00:00');
    expect(formatClock(16)).toBe('00:00:16');
    expect(formatClock(3661)).toBe('01:01:01');
    expect(formatClock(-5)).toBe('00:00:00');
    expect(formatClock(59.9)).toBe('00:00:59');
  });
});
