export const MIN_CUSTOM_CARDS = 2;
export const MAX_CUSTOM_CARDS = 20;
export const MAX_CARD_LENGTH = 32;

/** Cards typed as "S, M, L" or "S=1, M=2", or one per line. Blank entries are dropped. */
export function parseCustomDeck(text: string): string[] {
  return text
    .split(/[,\n]/)
    .map((card) => card.trim())
    .filter((card) => card.length > 0);
}

/**
 * One custom card: a label, a plain number, or `Label=number` (the number is used in the average).
 * Returns null when the text is not a valid card.
 */
export function parseCustomCard(raw: string): { label: string; value: number | null } | null {
  const text = raw.trim();
  if (text.length === 0) {
    return null;
  }

  const eq = text.indexOf('=');
  if (eq < 0) {
    return isUsableLabel(text) ? { label: text, value: parseNumber(text) } : null;
  }

  const label = text.slice(0, eq).trim();
  const number = text.slice(eq + 1).trim();
  const value = parseNumber(number);
  if (!isUsableLabel(label) || number.length === 0 || value === null) {
    return null;
  }
  return { label, value };
}

/** The same rules the API enforces, as a message for the user. Null when the deck is acceptable. */
export function customDeckProblem(cards: readonly string[]): string | null {
  if (cards.length < MIN_CUSTOM_CARDS || cards.length > MAX_CUSTOM_CARDS) {
    return `Enter ${MIN_CUSTOM_CARDS} to ${MAX_CUSTOM_CARDS} cards, separated by commas.`;
  }

  const labels: string[] = [];
  for (const card of cards) {
    const parsed = parseCustomCard(card);
    if (parsed === null) {
      if (card.includes('=')) {
        return 'After =, write a number (for example S=1).';
      }
      return `Each card can be at most ${MAX_CARD_LENGTH} characters.`;
    }
    labels.push(parsed.label.toLowerCase());
  }

  if (new Set(labels).size !== labels.length) {
    return 'Cards must be different from each other (ignoring capitals).';
  }
  return null;
}

/** Prefills the custom-cards field from the room's stored custom deck. */
export function formatCustomDeck(cards: readonly string[] | null | undefined): string {
  return cards && cards.length > 0 ? cards.join(', ') : '';
}

function isUsableLabel(label: string): boolean {
  return label.length > 0 && label.length <= MAX_CARD_LENGTH;
}

function parseNumber(text: string): number | null {
  if (text.trim() === '' || !/^[+-]?(?:\d+|\d*\.\d+)$/.test(text)) {
    return null;
  }
  const value = Number(text);
  return Number.isFinite(value) ? value : null;
}
