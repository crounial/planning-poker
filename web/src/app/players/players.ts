import {
  ChangeDetectionStrategy,
  Component,
  Injector,
  afterNextRender,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { Avatar, PresenceDot } from '../avatar/avatar';
import { ApiError } from '../rooms/api-error';
import { FacilitatorActivity, ParticipantInfo, RoomSnapshot } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';
import { activityText, currentResult, currentStory, formatLatency } from '../rooms/room-view';
import { TimerClock } from '../timer-clock/timer-clock';

interface PlayerRow {
  person: ParticipantInfo;
  dot: PresenceDot;
  state: string;
  card: string | null;
  isYou: boolean;
  /** The GitHub login, shown in words when another player has the same display name. */
  login: string | null;
  /** The facilitator may hand the role to this player (online, not themselves, room open). */
  canAssign: boolean;
}

/** How many activity lines are shown under the list. */
const ACTIVITY_SHOWN = 5;

/**
 * Everyone in the room, one row each: avatar with a status dot (green voted or online, red not voted yet, grey
 * offline), the name, and the state in words (colour is never the only signal). Connected people come first. Once
 * the round is revealed the card each person chose is shown on their row. The countdown clock sits in the header.
 *
 * It also moves the facilitator role. Anyone who is not the facilitator gets one "Take over as facilitator" button;
 * the facilitator gets "Make facilitator" on every other online row. No confirmation: a mistake is one click to
 * undo, and the activity list says who did what.
 */
@Component({
  selector: 'app-players',
  imports: [Avatar, DatePipe, TimerClock],
  templateUrl: './players.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Players {
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);
  private readonly injector = inject(Injector);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly busy = signal(false);
  protected readonly problem = signal<string | null>(null);

  private readonly open = computed(() => this.snapshot().room.status === 'Open');
  protected readonly isFacilitator = computed(() => this.snapshot().you.role === 'Facilitator');
  protected readonly facilitator = computed<ParticipantInfo | null>(
    () => this.snapshot().participants.find((p) => p.role === 'Facilitator') ?? null,
  );
  protected readonly canTakeOver = computed(() => this.open() && !this.isFacilitator());
  /** Nobody is facilitating right now (they left the tab or lost their connection). */
  protected readonly facilitatorOffline = computed(() => {
    const person = this.facilitator();
    return person !== null && !person.isConnected;
  });

  protected readonly activity = computed<FacilitatorActivity[]>(() =>
    this.snapshot().facilitatorActivity.slice(0, ACTIVITY_SHOWN),
  );

  protected readonly rows = computed<PlayerRow[]>(() => {
    const snapshot = this.snapshot();
    const hasStory = currentStory(snapshot) !== null;
    const result = currentResult(snapshot);
    const cards = new Map(result?.votes.map((vote) => [vote.participantId, vote.card]));
    const names = new Map<string, number>();
    for (const person of snapshot.participants) {
      const key = person.displayName.trim().toLocaleLowerCase();
      names.set(key, (names.get(key) ?? 0) + 1);
    }
    const rows = snapshot.participants.map((person): PlayerRow => {
      const card = cards.get(person.id) ?? null;
      const voted = result !== null ? card !== null : person.hasVoted;
      const isYou = person.id === snapshot.you.participantId;
      const shared = (names.get(person.displayName.trim().toLocaleLowerCase()) ?? 0) > 1;
      return {
        person,
        dot: dotFor(person, voted, hasStory),
        state: stateFor(person, voted, result !== null, hasStory),
        card,
        isYou,
        login: shared ? person.login : null,
        canAssign: this.open() && this.isFacilitator() && !isYou && person.isConnected,
      };
    });
    // Stable sort: connected people first, joined order kept within each group.
    return [...rows].sort((a, b) => Number(b.person.isConnected) - Number(a.person.isConnected));
  });

  protected takeOver(): void {
    this.change(undefined);
  }

  protected assign(person: ParticipantInfo): void {
    this.change(person.id);
  }

  private change(participantId: string | undefined): void {
    if (this.busy()) {
      return;
    }
    const code = this.snapshot().room.code;
    this.busy.set(true);
    this.problem.set(null);
    this.api.changeFacilitator(code, participantId).subscribe({
      next: (fresh) => {
        this.busy.set(false);
        this.live.applySnapshot(fresh);
        this.focusFacilitatorRow();
      },
      error: (error: ApiError) => {
        this.busy.set(false);
        this.problem.set(this.explain(error));
        this.focusFacilitatorRow();
      },
    });
  }

  /** The person who now holds the role may be someone else than the click expected (a request that lost a race). */
  private explain(error: ApiError): string {
    if (error.status === 403) {
      const current = this.facilitator();
      return current !== null && !this.isFacilitator()
        ? `${current.displayName} is now the facilitator.`
        : error.lines.join(' ');
    }
    if (error.status === 429) {
      return 'Wait a moment before changing the facilitator again.';
    }
    return error.lines.join(' ');
  }

  /** The button that was used is gone after a change, so focus moves to the new facilitator's row. */
  private focusFacilitatorRow(): void {
    afterNextRender(
      () => {
        const id = this.facilitator()?.id;
        const row = id
          ? document.querySelector<HTMLElement>(`.participants li[data-participant="${id}"]`)
          : null;
        const active = document.activeElement;
        if (row && (active === document.body || active === null || !active.isConnected)) {
          row.focus();
        }
      },
      { injector: this.injector },
    );
  }

  protected activityLine(change: FacilitatorActivity): string {
    return activityText(change);
  }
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
