/** Must match the API: 6 characters from an alphabet without 0, O, 1, I, L. */
export const JOIN_CODE_ALPHABET = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789';
export const JOIN_CODE_LENGTH = 6;

export function isWellFormedCode(normalized: string): boolean {
  return (
    normalized.length === JOIN_CODE_LENGTH &&
    [...normalized].every((c) => JOIN_CODE_ALPHABET.includes(c))
  );
}
