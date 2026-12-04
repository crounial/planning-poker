export const MIN_CUSTOM_CARDS = 2;
export const MAX_CUSTOM_CARDS = 20;
export const MAX_CARD_LENGTH = 32;

/** Cards typed as "S, M, L" or one per line. Blank entries are dropped. */
export function parseCustomDeck(text: string): string[] {
  return text
    .split(/[,\n]/)
    .map((card) => card.trim())
    .filter((card) => card.length > 0);
}

/** The same rules the API enforces, as a message for the user. Null when the deck is acceptable. */
export function customDeckProblem(cards: readonly string[]): string | null {
  if (cards.length < MIN_CUSTOM_CARDS || cards.length > MAX_CUSTOM_CARDS) {
    return `Enter ${MIN_CUSTOM_CARDS} to ${MAX_CUSTOM_CARDS} cards, separated by commas.`;
  }
  if (cards.some((card) => card.length > MAX_CARD_LENGTH)) {
    return `Each card can be at most ${MAX_CARD_LENGTH} characters.`;
  }
  const lower = cards.map((card) => card.toLowerCase());
  if (new Set(lower).size !== lower.length) {
    return 'Cards must be different from each other (ignoring capitals).';
  }
  return null;
}
