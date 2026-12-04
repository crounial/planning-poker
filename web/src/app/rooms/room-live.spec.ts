import { TestBed } from '@angular/core/testing';
import { fakeHubFactory, person, snapshot, tick } from '../../testing/test-helpers';
import { RoomSnapshot } from './models';
import { HUB_CONNECTION_FACTORY } from './room-hub';
import { RoomLive } from './room-live';

const initial: RoomSnapshot = {
  ...snapshot,
  you: { participantId: 'p-1', displayName: 'Ada', role: 'Facilitator' },
  participants: [person('p-1', 'Ada', false, '2026-12-04T03:00:00+00:00')],
};

describe('RoomLive', () => {
  let hubs: ReturnType<typeof fakeHubFactory>;
  let live: RoomLive;

  beforeEach(() => {
    hubs = fakeHubFactory();
    TestBed.configureTestingModule({
      providers: [RoomLive, { provide: HUB_CONNECTION_FACTORY, useValue: hubs.factory }],
    });
    live = TestBed.inject(RoomLive);
  });

  it('does nothing until started', () => {
    expect(live.status()).toBe('idle');
    expect(live.snapshot()).toBeNull();
    expect(hubs.created).toEqual([]);
  });

  it('connects for the room, shows the REST snapshot at once, and goes live once started', async () => {
    live.start('ABC234', initial);

    expect(hubs.created.map((c) => c.code)).toEqual(['ABC234']);
    expect(live.snapshot()).toEqual(initial);
    expect(live.status()).toBe('connecting');

    await tick();
    expect(live.status()).toBe('live');
    expect(hubs.last().started).toBe(1);
  });

  it('does not open a second connection for the same room', () => {
    live.start('ABC234', initial);
    live.start('ABC234', initial);

    expect(hubs.created).toHaveLength(1);
  });

  it('replaces its state with the snapshot the server pushes', async () => {
    live.start('ABC234', initial);
    await tick();
    const pushed: RoomSnapshot = {
      ...initial,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
    };

    hubs.last().emit('snapshot', pushed);

    expect(live.snapshot()).toEqual(pushed);
  });

  it('adds a participant who joins, in join order, once', () => {
    live.start('ABC234', initial);
    const later = person('p-3', 'Linus', false, '2026-12-04T03:05:00+00:00');
    const earlier = person('p-2', 'Grace', false, '2026-12-04T03:02:00+00:00');

    hubs.last().emit('participantJoined', later);
    hubs.last().emit('participantJoined', earlier);
    hubs.last().emit('participantJoined', earlier);

    expect(live.snapshot()?.participants.map((p) => p.displayName)).toEqual([
      'Ada',
      'Grace',
      'Linus',
    ]);
    expect(live.announcement()).toBe('Grace joined');
  });

  it('marks a participant online and offline when presence changes', () => {
    live.start('ABC234', {
      ...initial,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', false)],
    });
    const hub = hubs.last();

    hub.emit('presenceChanged', { participantId: 'p-2', isConnected: true, at: 'now' });
    expect(live.snapshot()?.participants.map((p) => p.isConnected)).toEqual([true, true]);
    expect(live.announcement()).toBe('Grace is online');

    hub.emit('presenceChanged', { participantId: 'p-2', isConnected: false, at: 'later' });
    expect(live.snapshot()?.participants.map((p) => p.isConnected)).toEqual([true, false]);
    expect(live.announcement()).toBe('Grace is offline');
  });

  it('ignores presence for someone it does not know and changes that change nothing', () => {
    live.start('ABC234', initial);
    const before = live.snapshot();

    hubs.last().emit('presenceChanged', { participantId: 'nobody', isConnected: true, at: 'x' });
    hubs.last().emit('presenceChanged', { participantId: 'p-1', isConnected: false, at: 'x' });

    expect(live.snapshot()).toBe(before);
    expect(live.announcement()).toBe('');
  });

  it('reports reconnecting, then live again (the server pushes a fresh snapshot after it)', async () => {
    live.start('ABC234', initial);
    await tick();

    hubs.last().dropAndRetry();
    expect(live.status()).toBe('reconnecting');

    hubs.last().recover();
    expect(live.status()).toBe('live');
  });

  it('goes offline when the connection closes, and reconnect opens a new one', async () => {
    live.start('ABC234', initial);
    await tick();

    hubs.last().giveUp();
    expect(live.status()).toBe('offline');

    live.reconnect();
    expect(hubs.created).toHaveLength(2);
    expect(live.status()).toBe('connecting');
    await tick();
    expect(live.status()).toBe('live');
  });

  it('only reconnects from the offline state', async () => {
    live.start('ABC234', initial);
    await tick();

    live.reconnect();

    expect(hubs.created).toHaveLength(1);
  });

  it('is offline when the connection cannot be started (for example not a participant)', async () => {
    hubs = fakeHubFactory();
    const failing = hubs.factory;
    hubs.factory = (code) => {
      const hub = failing(code);
      (hubs.created.at(-1)?.hub as { failStart: boolean }).failStart = true;
      return hub;
    };
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [RoomLive, { provide: HUB_CONNECTION_FACTORY, useValue: hubs.factory }],
    });
    live = TestBed.inject(RoomLive);

    live.start('ABC234', initial);
    await tick();

    expect(live.status()).toBe('offline');
  });

  it('closes the connection and forgets the room when stopped', () => {
    live.start('ABC234', initial);
    const hub = hubs.last();

    live.stop();

    expect(hub.stopped).toBe(1);
    expect(live.status()).toBe('idle');
    expect(live.snapshot()).toBeNull();
  });

  it('ignores events from a connection it already replaced', () => {
    live.start('ABC234', initial);
    const old = hubs.last();

    live.start('ZZZ999', { ...initial, room: { ...initial.room, code: 'ZZZ999' } });
    old.emit('snapshot', { ...initial, participants: [] });

    expect(live.snapshot()?.room.code).toBe('ZZZ999');
    expect(live.snapshot()?.participants).toHaveLength(1);
    expect(old.stopped).toBe(1);
  });

  it('closes the connection when its owner is destroyed', () => {
    live.start('ABC234', initial);
    const hub = hubs.last();

    TestBed.resetTestingModule();

    expect(hub.stopped).toBe(1);
  });
});
