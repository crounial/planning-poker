import { StoryInfo, StoryStatus } from './models';
import { moveWithin, storiesIn, tabCounts } from './story-order';

function story(id: string, status: StoryStatus): StoryInfo {
  return {
    id,
    title: id,
    description: null,
    status,
    sortOrder: 0,
    currentRound: 1,
    finalEstimate: null,
  };
}

const stories = [
  story('a', 'Revealed'),
  story('b', 'Voting'),
  story('c', 'Pending'),
  story('d', 'Skipped'),
  story('e', 'Pending'),
];

describe('story tabs', () => {
  it('puts pending, voting, and the current story in Active, and the rest in Completed', () => {
    expect(storiesIn(stories, 'active', 'b').map((s) => s.id)).toEqual(['b', 'c', 'e']);
    expect(storiesIn(stories, 'completed', 'b').map((s) => s.id)).toEqual(['a', 'd']);
    expect(storiesIn(stories, 'all', 'b').map((s) => s.id)).toEqual(['a', 'b', 'c', 'd', 'e']);
  });

  it('keeps a revealed story in Active while it is still on the board', () => {
    expect(storiesIn(stories, 'active', 'a').map((s) => s.id)).toEqual(['a', 'b', 'c', 'e']);
    expect(storiesIn(stories, 'completed', 'a').map((s) => s.id)).toEqual(['d']);
  });

  it('counts each tab, and Active plus Completed is All', () => {
    expect(tabCounts(stories, 'b')).toEqual({ active: 3, completed: 2, all: 5 });
    expect(tabCounts([], null)).toEqual({ active: 0, completed: 0, all: 0 });
  });
});

describe('moveWithin', () => {
  const all = ['a', 'b', 'c', 'd', 'e'];

  it('moves in the full list', () => {
    expect(moveWithin(all, all, 0, 1)).toEqual(['b', 'a', 'c', 'd', 'e']);
    expect(moveWithin(all, all, 4, 0)).toEqual(['e', 'a', 'b', 'c', 'd']);
    expect(moveWithin(all, all, 1, 3)).toEqual(['a', 'c', 'd', 'b', 'e']);
  });

  it('moves relative to the visible neighbour when a tab hides some stories', () => {
    const visible = ['b', 'c', 'e'];
    // b jumps over c: it lands right after c, so before the hidden d.
    expect(moveWithin(all, visible, 0, 1)).toEqual(['a', 'c', 'b', 'd', 'e']);
    // e moves above b.
    expect(moveWithin(all, visible, 2, 0)).toEqual(['a', 'e', 'b', 'c', 'd']);
  });

  it('always returns every id exactly once', () => {
    const result = moveWithin(all, ['a', 'c', 'e'], 0, 2)!;
    expect([...result].sort()).toEqual(all);
  });

  it('returns null for no move or an impossible one', () => {
    expect(moveWithin(all, all, 2, 2)).toBeNull();
    expect(moveWithin(all, all, -1, 2)).toBeNull();
    expect(moveWithin(all, all, 0, 5)).toBeNull();
    expect(moveWithin(all, ['x', 'y'], 0, 1)).toBeNull();
  });
});
