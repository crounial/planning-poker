import { TestBed } from '@angular/core/testing';
import { HUB_CONNECTION_FACTORY, hubUrl } from './room-hub';

describe('room hub', () => {
  it('builds a same-origin URL carrying only the room code', () => {
    expect(hubUrl('ABC234')).toBe('/hubs/room?room=ABC234');
    expect(hubUrl('a b&c')).toBe('/hubs/room?room=a%20b%26c');
  });

  it('creates a connection that exposes what RoomLive needs, without connecting', () => {
    const connection = TestBed.inject(HUB_CONNECTION_FACTORY)('ABC234');

    for (const method of ['on', 'onreconnecting', 'onreconnected', 'onclose', 'start', 'stop']) {
      expect(typeof (connection as unknown as Record<string, unknown>)[method]).toBe('function');
    }
  });
});
