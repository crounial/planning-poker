import {
  FacilitatorActivity,
  ParticipantInfo,
  RevealedResult,
  RoomSnapshot,
  StoryInfo,
} from './models';

/** The label of the coffee-break card (the API sends the character itself). */
export const BREAK_CARD = '\u2615';

/** The story the room is estimating, or null when there is none. */
export function currentStory(snapshot: RoomSnapshot): StoryInfo | null {
  return snapshot.stories.find((story) => story.id === snapshot.currentStoryId) ?? null;
}

/** The revealed round for the current story, or null while its cards are face down. */
export function currentResult(snapshot: RoomSnapshot): RevealedResult | null {
  const result = snapshot.result;
  return result !== null && result.storyId === currentStory(snapshot)?.id ? result : null;
}

/** Everyone who estimates: observers watch only. */
export function votersOf(snapshot: RoomSnapshot): ParticipantInfo[] {
  return snapshot.participants.filter((person) => person.role !== 'Observer');
}

/** What a screen reader says for a card label (the coffee cup is a picture, not a word). */
export function cardName(card: string): string {
  return card === BREAK_CARD ? 'Coffee break' : card;
}

/** The first letter of a name for an avatar, upper-cased ("?" for an empty name). */
export function initialOf(name: string): string {
  const first = [...name.trim()][0];
  return first ? first.toLocaleUpperCase() : '?';
}

export const AVATAR_TONES = 8;

/** A stable colour slot (0 to 7) for a name, so a person keeps their colour everywhere. */
export function avatarTone(name: string): number {
  let hash = 0;
  for (const char of name.trim().toLocaleLowerCase()) {
    hash = (hash * 31 + (char.codePointAt(0) ?? 0)) >>> 0;
  }
  return hash % AVATAR_TONES;
}

/** How long a card took, for a player row: "12s", or "1m 05s" from a minute up. */
export function formatLatency(seconds: number): string {
  const safe = Math.max(0, Math.floor(seconds));
  return safe < 60
    ? `${safe}s`
    : `${Math.floor(safe / 60)}m ${(safe % 60).toString().padStart(2, '0')}s`;
}

/** m:ss as hh:mm:ss, for example 16 seconds is 00:00:16. */
export function formatClock(seconds: number): string {
  const safe = Math.max(0, Math.floor(seconds));
  const hours = Math.floor(safe / 3600);
  const minutes = Math.floor((safe % 3600) / 60);
  const rest = safe % 60;
  return [hours, minutes, rest].map((part) => part.toString().padStart(2, '0')).join(':');
}

/** One line of the facilitator activity list, without the time. */
export function activityText(change: FacilitatorActivity): string {
  switch (change.kind) {
    case 'Created':
      return `${change.toName} created the room as the facilitator`;
    case 'Assigned':
      return `${change.byName} made ${change.toName} the facilitator`;
    case 'TookOver':
      return change.fromName === null
        ? `${change.toName} took over as the facilitator`
        : `${change.toName} took over from ${change.fromName}`;
  }
}
