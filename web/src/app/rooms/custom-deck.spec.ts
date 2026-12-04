import { customDeckProblem, parseCustomDeck } from './custom-deck';

describe('parseCustomDeck', () => {
  it('splits on commas and newlines and trims', () => {
    expect(parseCustomDeck(' S, M ,L\nXL,, ?\n')).toEqual(['S', 'M', 'L', 'XL', '?']);
  });

  it('returns nothing for blank input', () => {
    expect(parseCustomDeck('  , \n')).toEqual([]);
  });
});

describe('customDeckProblem', () => {
  it('accepts 2 to 20 distinct short cards', () => {
    expect(customDeckProblem(['S', 'M'])).toBeNull();
    expect(customDeckProblem(Array.from({ length: 20 }, (_, i) => `c${i}`))).toBeNull();
  });

  it('rejects too few or too many cards', () => {
    expect(customDeckProblem(['S'])).toContain('2 to 20');
    expect(customDeckProblem(Array.from({ length: 21 }, (_, i) => `c${i}`))).toContain('2 to 20');
  });

  it('rejects long cards', () => {
    expect(customDeckProblem(['S', 'x'.repeat(33)])).toContain('32');
  });

  it('rejects duplicates ignoring case', () => {
    expect(customDeckProblem(['s', 'S'])).toContain('different');
  });
});
