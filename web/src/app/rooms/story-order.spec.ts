import { STORY_TABS, moveIds } from './story-order';

describe('STORY_TABS', () => {
  it('lists Active, Completed, and All in that order', () => {
    expect(STORY_TABS.map((tab) => tab.id)).toEqual(['active', 'completed', 'all']);
  });
});

describe('moveIds', () => {
  const ids = ['a', 'b', 'c', 'd', 'e'];

  it('moves a story down, up, and across several places', () => {
    expect(moveIds(ids, 0, 1)).toEqual(['b', 'a', 'c', 'd', 'e']);
    expect(moveIds(ids, 4, 0)).toEqual(['e', 'a', 'b', 'c', 'd']);
    expect(moveIds(ids, 1, 3)).toEqual(['a', 'c', 'd', 'b', 'e']);
  });

  it('always returns every id exactly once and leaves the input alone', () => {
    const result = moveIds(ids, 0, 4)!;
    expect([...result].sort()).toEqual(ids);
    expect(ids).toEqual(['a', 'b', 'c', 'd', 'e']);
  });

  it('works on a single story or a pair', () => {
    expect(moveIds(['a', 'b'], 1, 0)).toEqual(['b', 'a']);
    expect(moveIds(['a'], 0, 0)).toBeNull();
  });

  it('returns null for no move or an impossible one', () => {
    expect(moveIds(ids, 2, 2)).toBeNull();
    expect(moveIds(ids, -1, 2)).toBeNull();
    expect(moveIds(ids, 0, 5)).toBeNull();
    expect(moveIds([], 0, 0)).toBeNull();
  });
});
