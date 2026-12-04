import {
  customDeckProblem,
  formatCustomDeck,
  parseCustomCard,
  parseCustomDeck,
} from './custom-deck';

describe('parseCustomDeck', () => {
  it('splits on commas and newlines and trims', () => {
    expect(parseCustomDeck(' S, M ,L\nXL,, ?\n')).toEqual(['S', 'M', 'L', 'XL', '?']);
  });

  it('returns nothing for blank input', () => {
    expect(parseCustomDeck('  , \n')).toEqual([]);
  });

  it('keeps an assigned value on the card text', () => {
    expect(parseCustomDeck('S=1, M = 2')).toEqual(['S=1', 'M = 2']);
  });
});

describe('parseCustomCard', () => {
  it('reads a label, a plain number, or a label with a value', () => {
    expect(parseCustomCard('S')).toEqual({ label: 'S', value: null });
    expect(parseCustomCard('2.5')).toEqual({ label: '2.5', value: 2.5 });
    expect(parseCustomCard(' S = 1 ')).toEqual({ label: 'S', value: 1 });
  });

  it('rejects a malformed assigned value or an empty label', () => {
    expect(parseCustomCard('S=')).toBeNull();
    expect(parseCustomCard('=1')).toBeNull();
    expect(parseCustomCard('S=nope')).toBeNull();
    expect(parseCustomCard('')).toBeNull();
  });
});

describe('customDeckProblem', () => {
  it('accepts 2 to 20 distinct short cards', () => {
    expect(customDeckProblem(['S', 'M'])).toBeNull();
    expect(customDeckProblem(Array.from({ length: 20 }, (_, i) => `c${i}`))).toBeNull();
    expect(customDeckProblem(['S=1', 'M=2', '?'])).toBeNull();
  });

  it('rejects too few or too many cards', () => {
    expect(customDeckProblem(['S'])).toContain('2 to 20');
    expect(customDeckProblem(Array.from({ length: 21 }, (_, i) => `c${i}`))).toContain('2 to 20');
  });

  it('rejects long cards', () => {
    expect(customDeckProblem(['S', 'x'.repeat(33)])).toContain('32');
  });

  it('rejects duplicates by label, ignoring case and assigned values', () => {
    expect(customDeckProblem(['s', 'S'])).toContain('different');
    expect(customDeckProblem(['S', 'S=1'])).toContain('different');
  });

  it('rejects a malformed assigned value', () => {
    expect(customDeckProblem(['S=1', 'M='])).toContain('After =, write a number');
  });
});

describe('formatCustomDeck', () => {
  it('joins stored cards with a comma, or is empty when there are none', () => {
    expect(formatCustomDeck(['S=1', 'M=2'])).toBe('S=1, M=2');
    expect(formatCustomDeck(null)).toBe('');
    expect(formatCustomDeck([])).toBe('');
  });
});
