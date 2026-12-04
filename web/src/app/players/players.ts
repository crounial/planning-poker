import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Avatar, PresenceDot } from '../avatar/avatar';
import { ParticipantInfo, RoomSnapshot } from '../rooms/models';
import { currentResult, currentStory, formatLatency } from '../rooms/room-view';
import { TimerClock } from '../timer-clock/timer-clock';

interface PlayerRow {
  person: ParticipantInfo;
  dot: PresenceDot;
  state: string;
  card: string | null;
  isYou: boolean;
}

/**
 * Everyone in the room, one row each: avatar with a status dot (green voted or online, red not voted yet, grey
 * offline), the name, and the state in words (colour is never the only signal). Connected people come first. Once
 * the round is revealed the card each person chose is shown on their row. The countdown clock sits in the header.
 */
@Component({
  selector: 'app-players',
  imports: [Avatar, TimerClock],
  templateUrl: './players.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Players {
  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly rows = computed<PlayerRow[]>(() => {
    const snapshot = this.snapshot();
    const hasStory = currentStory(snapshot) !== null;
    const result = currentResult(snapshot);
    const cards = new Map(result?.votes.map((vote) => [vote.participantId, vote.card]));
    const rows = snapshot.participants.map((person): PlayerRow => {
      const card = cards.get(person.id) ?? null;
      const voted = result !== null ? card !== null : person.hasVoted;
      return {
        person,
        dot: dotFor(person, voted, hasStory),
        state: stateFor(person, voted, result !== null, hasStory),
        card,
        isYou: person.id === snapshot.you.participantId,
      };
    });
    // Stable sort: connected people first, joined order kept within each group.
    return [...rows].sort((a, b) => Number(b.person.isConnected) - Number(a.person.isConnected));
  });
}

function dotFor(person: ParticipantInfo, voted: boolean, hasStory: boolean): PresenceDot {
  if (!person.isConnected) {
    return 'offline';
  }
  if (person.role === 'Observer' || !hasStory) {
    return 'online';
  }
  return voted ? 'voted' : 'pending';
}

function stateFor(
  person: ParticipantInfo,
  voted: boolean,
  revealed: boolean,
  hasStory: boolean,
): string {
  const parts: string[] = [];
  if (!person.isConnected) {
    parts.push('Offline');
  }
  if (person.role === 'Observer') {
    parts.push('Observing');
  } else if (hasStory) {
    parts.push(
      voted
        ? person.voteLatencySeconds === null
          ? 'Voted'
          : `Voted · ${formatLatency(person.voteLatencySeconds)}`
        : revealed
          ? 'No vote'
          : 'Waiting to vote',
    );
  } else if (person.isConnected) {
    parts.push('Online');
  }
  return parts.join(' · ');
}
