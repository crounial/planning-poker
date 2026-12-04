import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { person, settle, snapshot } from '../../testing/test-helpers';
import { RoomSnapshot, TimerInfo } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { formatCountdown, RoundTimer } from './round-timer';

describe('formatCountdown', () => {
  it('formats seconds as m:ss', () => {
    expect(formatCountdown(0)).toBe('0:00');
    expect(formatCountdown(9)).toBe('0:09');
    expect(formatCountdown(75)).toBe('1:15');
    expect(formatCountdown(600)).toBe('10:00');
  });
});

describe('RoundTimer', () => {
  let fixture: ComponentFixture<RoundTimer>;
  let root: HTMLElement;
  let http: HttpTestingController;

  function timer(overrides: Partial<TimerInfo> = {}): TimerInfo {
    return {
      status: 'Idle',
      durationSeconds: 0,
      remainingSeconds: 0,
      endsAt: null,
      serverNow: '2026-12-04T03:00:00+00:00',
      ...overrides,
    };
  }

  const facilitator = {
    participantId: 'p-1',
    displayName: 'Ada',
    role: 'Facilitator' as const,
    vote: null,
    login: 'ada',
    avatarUrl: null,
  };

  async function show(overrides: Partial<RoomSnapshot> = {}): Promise<void> {
    const room: RoomSnapshot = {
      ...snapshot,
      you: facilitator,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
      ...overrides,
    };
    TestBed.inject(RoomLive).start('ABC234', room);
    fixture = TestBed.createComponent(RoundTimer);
    fixture.componentRef.setInput('snapshot', room);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        RoomLive,
        {
          provide: HUB_CONNECTION_FACTORY,
          useValue: () => ({
            on: () => undefined,
            onreconnecting: () => undefined,
            onreconnected: () => undefined,
            onclose: () => undefined,
            start: () => Promise.resolve(),
            stop: () => Promise.resolve(),
          }),
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lets the facilitator start a countdown and shows the remaining time', async () => {
    await show();
    expect(root.querySelector('.timer-display')?.textContent?.trim()).toBe('1:00');
    expect(root.querySelector('button')?.textContent).toContain('Start');

    const start = [...root.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === 'Start',
    );
    start?.click();
    const request = http.expectOne('/api/rooms/ABC234/timer/start');
    expect(request.request.body).toEqual({ seconds: 60 });
    const running = timer({
      status: 'Running',
      durationSeconds: 60,
      remainingSeconds: 60,
      endsAt: '2026-12-04T03:01:00+00:00',
    });
    request.flush({ timer: running });
    fixture.componentRef.setInput('snapshot', { ...snapshot, you: facilitator, timer: running });
    await settle(fixture);

    expect(root.querySelector('.timer-display')?.textContent?.trim()).toBe('1:00');
    expect(root.textContent).toContain('The countdown is running');
  });

  it('shows Time is up when the timer expires, without a reveal', async () => {
    await show({
      timer: timer({
        status: 'Expired',
        durationSeconds: 15,
        remainingSeconds: 0,
        endsAt: '2026-12-04T03:00:15+00:00',
      }),
    });

    expect(root.querySelector('.timer-display')?.classList.contains('expired')).toBe(true);
    expect(root.textContent).toContain('Time is up. The cards have not been revealed.');
  });

  it('hides the controls from a voter', async () => {
    await show({
      you: { ...snapshot.you, role: 'Voter', displayName: 'Grace', participantId: 'p-2' },
    });

    expect(root.querySelector('#timer-seconds')).toBeNull();
    expect([...root.querySelectorAll('button')].map((b) => b.textContent?.trim())).toEqual([]);
    expect(root.querySelector('.timer-display')?.textContent?.trim()).toBe('1:00');
  });

  it('pauses a running countdown', async () => {
    const running = timer({
      status: 'Running',
      durationSeconds: 30,
      remainingSeconds: 20,
      endsAt: '2026-12-04T03:00:20+00:00',
    });
    await show({ timer: running });

    const pause = [...root.querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === 'Pause',
    );
    pause?.click();
    const request = http.expectOne('/api/rooms/ABC234/timer/pause');
    expect(request.request.method).toBe('POST');
    request.flush({
      timer: timer({ status: 'Paused', durationSeconds: 30, remainingSeconds: 20 }),
    });
    fixture.componentRef.setInput('snapshot', {
      ...snapshot,
      you: facilitator,
      timer: timer({ status: 'Paused', durationSeconds: 30, remainingSeconds: 20 }),
    });
    await settle(fixture);
    expect(root.textContent).toContain('The timer is paused.');
    expect(
      [...root.querySelectorAll('button')].some((b) => b.textContent?.trim() === 'Resume'),
    ).toBe(true);
  });
});
