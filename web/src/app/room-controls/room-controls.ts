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
import { Observable, switchMap } from 'rxjs';
import { ApiError } from '../rooms/api-error';
import { ParticipantInfo, RevealedResult, RoomSnapshot, StoryInfo } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';
import { currentResult, currentStory, votersOf } from '../rooms/room-view';
import { injectCountdown } from '../round-timer/countdown';

/** Used when the room has no timer length and none has been run yet. */
const FALLBACK_TIMER_SECONDS = 60;

/**
 * The status banner and the facilitator's round buttons: "Waiting on N players to vote", the result summary once
 * the cards are flipped, then Reset timer, Flip cards (or Re-vote after a reveal), Clear votes and Skip story. Everyone sees
 * the banner; only the facilitator gets the buttons, and only while the room is open. Pause and the timer length
 * are in Settings.
 */
@Component({
  selector: 'app-room-controls',
  templateUrl: './room-controls.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoomControls {
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);
  private readonly injector = inject(Injector);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly busy = signal(false);
  protected readonly problem = signal<string[]>([]);

  private readonly remaining = injectCountdown(() => this.snapshot());

  protected readonly story = computed<StoryInfo | null>(() => currentStory(this.snapshot()));
  protected readonly result = computed<RevealedResult | null>(() => currentResult(this.snapshot()));
  protected readonly open = computed(() => this.snapshot().room.status === 'Open');
  protected readonly isFacilitator = computed(() => this.snapshot().you.role === 'Facilitator');
  protected readonly voters = computed<ParticipantInfo[]>(() => votersOf(this.snapshot()));
  protected readonly votedCount = computed(() => this.voters().filter((p) => p.hasVoted).length);
  protected readonly waiting = computed(() => this.voters().length - this.votedCount());

  protected readonly timerExpired = computed(() => {
    const status = this.snapshot().timer.status;
    return status === 'Expired' || (status === 'Running' && this.remaining() === 0);
  });

  protected readonly headline = computed(() => {
    const waiting = this.waiting();
    if (!this.open()) {
      return 'This room is closed';
    }
    if (this.story() === null) {
      return 'No story is being estimated';
    }
    if (this.result() !== null) {
      return 'Cards flipped';
    }
    if (this.voters().length === 0) {
      return 'Waiting for players to join';
    }
    if (waiting === 0) {
      return 'Everyone has voted';
    }
    return `Waiting on ${waiting} ${waiting === 1 ? 'player' : 'players'} to vote`;
  });

  protected readonly canReveal = computed(
    () => this.open() && this.isFacilitator() && this.story() !== null && this.result() === null,
  );
  protected readonly canRevote = computed(
    () => this.open() && this.isFacilitator() && this.result() !== null,
  );
  protected readonly canClearVotes = computed(
    () =>
      this.open() &&
      this.isFacilitator() &&
      this.story() !== null &&
      this.result() === null &&
      this.votedCount() > 0,
  );
  protected readonly canSkip = computed(
    () => this.open() && this.isFacilitator() && this.story() !== null && this.result() === null,
  );

  protected reveal(): void {
    if (!this.canReveal() || this.votedCount() === 0) {
      return;
    }
    this.run(this.api.reveal(this.snapshot().room.code), (result) =>
      this.live.applyRevealed(result),
    );
  }

  protected revote(): void {
    if (!this.canRevote()) {
      return;
    }
    this.run(this.api.revote(this.snapshot().room.code), (reset) =>
      this.live.applyRoundReset(reset),
    );
  }

  protected clearVotes(): void {
    if (!this.canClearVotes()) {
      return;
    }
    this.run(this.api.clearVotes(this.snapshot().room.code), (reset) =>
      this.live.applyRoundReset(reset),
    );
  }

  protected skip(): void {
    const story = this.story();
    if (!this.canSkip() || story === null) {
      return;
    }
    this.run(this.api.skipStory(this.snapshot().room.code, story.id), (change) =>
      this.live.applyStoriesChanged(change),
    );
  }

  /** Restarts the countdown: resets it, then starts it again with the last length (or the room's default). */
  protected resetTimer(): void {
    if (!this.open() || !this.isFacilitator()) {
      return;
    }
    const { room, timer } = this.snapshot();
    const seconds =
      timer.durationSeconds > 0
        ? timer.durationSeconds
        : room.timerSecondsDefault > 0
          ? room.timerSecondsDefault
          : FALLBACK_TIMER_SECONDS;
    this.run(
      this.api.resetTimer(room.code).pipe(switchMap(() => this.api.startTimer(room.code, seconds))),
      (change) => this.live.applyTimerChanged(change),
    );
  }

  /**
   * Pressing a button here can swap it for another (Flip becomes Re-vote) or switch it off (Clear votes), which would
   * drop keyboard focus to the page. If that happened, put focus on the primary button, or the first one still on.
   */
  private keepFocusInGrid(): void {
    afterNextRender(
      () => {
        const grid = document.querySelector('.action-grid');
        const active = document.activeElement;
        if (!grid || (grid.contains(active) && !(active as HTMLButtonElement).disabled)) {
          return;
        }
        const buttons = Array.from(
          grid.querySelectorAll<HTMLButtonElement>('button:not(:disabled)'),
        );
        (buttons.find((b) => b.classList.contains('primary')) ?? buttons[0])?.focus();
      },
      { injector: this.injector },
    );
  }

  private run<T>(work: Observable<T>, apply: (value: T) => void): void {
    if (this.busy()) {
      return;
    }
    const grid = document.querySelector('.action-grid');
    const hadFocus = grid?.contains(document.activeElement) ?? false;
    this.busy.set(true);
    this.problem.set([]);
    work.subscribe({
      next: (value) => {
        this.busy.set(false);
        apply(value);
        if (hadFocus) {
          this.keepFocusInGrid();
        }
      },
      error: (error: ApiError) => {
        this.busy.set(false);
        this.problem.set(error.lines);
      },
    });
  }
}
