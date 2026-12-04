import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { ApiError } from '../rooms/api-error';
import { RoomSnapshot } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';

/** Formats a non-negative second count as m:ss (or mm:ss when at least 10 minutes). */
export function formatCountdown(seconds: number): string {
  const safe = Math.max(0, Math.floor(seconds));
  const minutes = Math.floor(safe / 60);
  const rest = safe % 60;
  return `${minutes}:${rest.toString().padStart(2, '0')}`;
}

/**
 * Shows the room countdown to everyone, and lets the facilitator start, pause, or reset it.
 * Expiry is announced only; it does not reveal the cards.
 */
@Component({
  selector: 'app-round-timer',
  templateUrl: './round-timer.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoundTimer {
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);
  private readonly destroyRef = inject(DestroyRef);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly seconds = signal(60);
  protected readonly busy = signal(false);
  protected readonly problem = signal<string[]>([]);
  protected readonly remaining = signal(0);

  private ticker: ReturnType<typeof setInterval> | null = null;
  private clockOffsetMs = 0;
  private lastStatus: RoomSnapshot['timer']['status'] | null = null;

  constructor() {
    this.destroyRef.onDestroy(() => this.stopTicker());
    effect(() => {
      const timer = this.snapshot().timer;
      const defaultSeconds =
        this.snapshot().room.timerSecondsDefault > 0
          ? this.snapshot().room.timerSecondsDefault
          : 60;
      this.clockOffsetMs = Date.parse(timer.serverNow) - Date.now();
      this.remaining.set(this.computeRemaining());
      if (timer.status === 'Idle' && this.lastStatus !== 'Idle') {
        this.seconds.set(defaultSeconds);
      }
      this.lastStatus = timer.status;
      if (timer.status === 'Running' && timer.endsAt) {
        this.startTicker();
      } else {
        this.stopTicker();
      }
    });
  }

  protected readonly isFacilitator = computed(
    () => this.snapshot().you.role === 'Facilitator' && this.snapshot().room.status === 'Open',
  );
  protected readonly isRunning = computed(() => this.snapshot().timer.status === 'Running');
  protected readonly isPaused = computed(() => this.snapshot().timer.status === 'Paused');
  protected readonly isExpired = computed(() => {
    const status = this.snapshot().timer.status;
    return status === 'Expired' || (status === 'Running' && this.remaining() === 0);
  });
  protected readonly display = computed(() =>
    formatCountdown(this.snapshot().timer.status === 'Idle' ? this.seconds() : this.remaining()),
  );
  protected readonly startLabel = computed(() => (this.isPaused() ? 'Resume' : 'Start'));

  protected onSecondsInput(event: Event): void {
    const value = Number((event.target as HTMLInputElement).value);
    if (Number.isFinite(value)) {
      this.seconds.set(value);
    }
  }

  protected start(): void {
    if (this.busy() || !this.isFacilitator() || this.isRunning()) {
      return;
    }
    const code = this.snapshot().room.code;
    this.send(
      this.isPaused() ? this.api.startTimer(code) : this.api.startTimer(code, this.seconds()),
    );
  }

  protected pause(): void {
    if (this.busy() || !this.isFacilitator() || !this.isRunning()) {
      return;
    }
    this.send(this.api.pauseTimer(this.snapshot().room.code));
  }

  protected reset(): void {
    if (this.busy() || !this.isFacilitator()) {
      return;
    }
    this.send(this.api.resetTimer(this.snapshot().room.code));
  }

  private send(work: ReturnType<RoomsApi['startTimer']>): void {
    this.busy.set(true);
    this.problem.set([]);
    work.subscribe({
      next: (change) => {
        this.busy.set(false);
        this.live.applyTimerChanged(change);
      },
      error: (error: ApiError) => {
        this.busy.set(false);
        this.problem.set(error.lines);
      },
    });
  }

  private startTicker(): void {
    this.stopTicker();
    this.ticker = setInterval(() => this.remaining.set(this.computeRemaining()), 200);
  }

  private stopTicker(): void {
    if (this.ticker !== null) {
      clearInterval(this.ticker);
      this.ticker = null;
    }
  }

  private computeRemaining(): number {
    const timer = this.snapshot().timer;
    if (timer.status === 'Running' && timer.endsAt) {
      const serverNow = Date.now() + this.clockOffsetMs;
      return Math.max(0, Math.ceil((Date.parse(timer.endsAt) - serverNow) / 1000));
    }
    return Math.max(0, timer.remainingSeconds);
  }
}
