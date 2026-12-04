import { DestroyRef, Signal, effect, inject, signal } from '@angular/core';
import { RoomSnapshot } from '../rooms/models';

/**
 * The seconds left on the room countdown, ticking while it runs. Call it in an injection context (a field
 * initializer). It aligns to the server's clock using the time the snapshot was built, so a skewed client
 * clock does not show the wrong time.
 */
export function injectCountdown(snapshot: () => RoomSnapshot): Signal<number> {
  const destroyRef = inject(DestroyRef);
  const remaining = signal(0);
  let ticker: ReturnType<typeof setInterval> | null = null;
  let clockOffsetMs = 0;

  const compute = (): number => {
    const timer = snapshot().timer;
    if (timer.status === 'Running' && timer.endsAt) {
      const serverNow = Date.now() + clockOffsetMs;
      return Math.max(0, Math.ceil((Date.parse(timer.endsAt) - serverNow) / 1000));
    }
    return Math.max(0, timer.remainingSeconds);
  };
  const stop = (): void => {
    if (ticker !== null) {
      clearInterval(ticker);
      ticker = null;
    }
  };

  destroyRef.onDestroy(stop);
  effect(() => {
    const timer = snapshot().timer;
    clockOffsetMs = Date.parse(timer.serverNow) - Date.now();
    remaining.set(compute());
    stop();
    if (timer.status === 'Running' && timer.endsAt) {
      ticker = setInterval(() => remaining.set(compute()), 200);
    }
  });

  return remaining.asReadonly();
}
