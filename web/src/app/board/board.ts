import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { ApiError } from '../rooms/api-error';
import { ParticipantInfo, RevealedResult, RoomSnapshot, StoryInfo } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';

/**
 * The estimation table for the room's current story: the deck to pick from, who has voted (never which card
 * until the reveal), the facilitator's Reveal button, and the result once it is revealed. It reads the room
 * from the page and writes through `RoomsApi`; `RoomLive` (provided by the room page) shows the outcome.
 */
@Component({
  selector: 'app-board',
  templateUrl: './board.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Board {
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly busy = signal(false);
  protected readonly problem = signal<string[]>([]);

  protected readonly story = computed<StoryInfo | null>(() => {
    const { stories, currentStoryId } = this.snapshot();
    return stories.find((s) => s.id === currentStoryId) ?? null;
  });

  /** The revealed round for the shown story, or null while its cards are still face down. */
  protected readonly result = computed<RevealedResult | null>(() => {
    const result = this.snapshot().result;
    return result !== null && result.storyId === this.story()?.id ? result : null;
  });

  protected readonly open = computed(() => this.snapshot().room.status === 'Open');

  /** Everyone who estimates: observers watch only. */
  protected readonly voters = computed<ParticipantInfo[]>(() =>
    this.snapshot().participants.filter((p) => p.role !== 'Observer'),
  );

  protected readonly votedCount = computed(() => this.voters().filter((p) => p.hasVoted).length);

  protected readonly canVote = computed(
    () =>
      this.open() &&
      this.story() !== null &&
      this.result() === null &&
      this.snapshot().you.role !== 'Observer',
  );

  protected readonly canReveal = computed(
    () =>
      this.open() &&
      this.story() !== null &&
      this.result() === null &&
      this.snapshot().you.role === 'Facilitator',
  );

  protected readonly canRevote = computed(
    () => this.open() && this.result() !== null && this.snapshot().you.role === 'Facilitator',
  );

  /** Voters with no card in the revealed round. */
  protected readonly missing = computed<ParticipantInfo[]>(() => {
    const result = this.result();
    if (result === null) {
      return [];
    }
    const voted = new Set(result.votes.map((v) => v.participantId));
    return this.voters().filter((p) => !voted.has(p.id));
  });

  protected vote(card: string): void {
    if (this.busy() || !this.canVote()) {
      return;
    }
    this.busy.set(true);
    this.problem.set([]);
    this.api.castVote(this.snapshot().room.code, card).subscribe({
      next: () => {
        this.busy.set(false);
        this.live.recordMyVote(card);
      },
      error: (error: ApiError) => this.fail(error),
    });
  }

  protected reveal(): void {
    if (this.busy() || !this.canReveal()) {
      return;
    }
    this.busy.set(true);
    this.problem.set([]);
    this.api.reveal(this.snapshot().room.code).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.live.applyRevealed(result);
      },
      error: (error: ApiError) => this.fail(error),
    });
  }

  protected revote(): void {
    if (this.busy() || !this.canRevote()) {
      return;
    }
    this.busy.set(true);
    this.problem.set([]);
    this.api.revote(this.snapshot().room.code).subscribe({
      next: (reset) => {
        this.busy.set(false);
        this.live.applyRoundReset(reset);
      },
      error: (error: ApiError) => this.fail(error),
    });
  }

  private fail(error: ApiError): void {
    this.busy.set(false);
    this.problem.set(error.lines);
  }
}
