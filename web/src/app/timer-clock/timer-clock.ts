import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RoomSnapshot } from '../rooms/models';
import { formatClock } from '../rooms/room-view';
import { injectCountdown } from '../round-timer/countdown';

/**
 * The room countdown as hh:mm:ss, for the players header. It is a quiet readout (not a live region, so it does not
 * announce every second); the expiry notice is in the round controls. Idle shows 00:00:00 until a countdown runs.
 */
@Component({
  selector: 'app-timer-clock',
  template: `<span class="timer-clock" [class.expired]="expired()"
    ><span class="visually-hidden">Round timer </span>{{ display() }}
    @if (paused()) {
      <span class="timer-clock-note"> (paused)</span>
    }
  </span>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TimerClock {
  readonly snapshot = input.required<RoomSnapshot>();

  private readonly remaining = injectCountdown(() => this.snapshot());

  protected readonly paused = computed(() => this.snapshot().timer.status === 'Paused');
  protected readonly expired = computed(() => {
    const status = this.snapshot().timer.status;
    return status === 'Expired' || (status === 'Running' && this.remaining() === 0);
  });
  protected readonly display = computed(() =>
    formatClock(this.snapshot().timer.status === 'Idle' ? 0 : this.remaining()),
  );
}
