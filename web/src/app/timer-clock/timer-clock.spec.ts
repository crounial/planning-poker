import { ComponentFixture, TestBed } from '@angular/core/testing';
import { settle, snapshot } from '../../testing/test-helpers';
import { RoomSnapshot, TimerInfo } from '../rooms/models';
import { TimerClock } from './timer-clock';

describe('TimerClock', () => {
  let fixture: ComponentFixture<TimerClock>;
  let root: HTMLElement;

  async function show(timer: Partial<TimerInfo>): Promise<void> {
    const room: RoomSnapshot = { ...snapshot, timer: { ...snapshot.timer, ...timer } };
    fixture = TestBed.createComponent(TimerClock);
    fixture.componentRef.setInput('snapshot', room);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  const clock = () => root.querySelector('.timer-clock')?.textContent?.replace(/\s+/g, ' ').trim();

  it('shows 00:00:00 while idle', async () => {
    await show({ status: 'Idle', remainingSeconds: 60 });

    expect(clock()).toBe('Round timer 00:00:00');
  });

  it('shows a paused countdown as hh:mm:ss with a note', async () => {
    await show({ status: 'Paused', durationSeconds: 3700, remainingSeconds: 3661 });

    expect(clock()).toBe('Round timer 01:01:01 (paused)');
  });

  it('counts down while running, aligned to the server clock', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    try {
      const now = new Date('2026-12-04T03:00:00Z');
      vi.setSystemTime(now);
      await show({
        status: 'Running',
        durationSeconds: 20,
        remainingSeconds: 16,
        endsAt: new Date(now.getTime() + 16_000).toISOString(),
        serverNow: now.toISOString(),
      });
      fixture.detectChanges();
      expect(clock()).toContain('00:00:16');

      vi.advanceTimersByTime(5000);
      fixture.detectChanges();
      expect(clock()).toContain('00:00:11');
    } finally {
      vi.useRealTimers();
    }
  });

  it('is not a live region, so it does not announce every second', async () => {
    await show({ status: 'Idle' });

    expect(root.querySelector('[aria-live], [role="status"], [role="timer"]')).toBeNull();
  });
});
