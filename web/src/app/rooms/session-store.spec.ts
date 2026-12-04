import { TestBed } from '@angular/core/testing';
import { session } from '../../testing/test-helpers';
import { SessionStore } from './session-store';

describe('SessionStore', () => {
  it('remembers the latest session in memory and forgets it on dismiss', () => {
    const store = TestBed.inject(SessionStore);
    expect(store.latest()).toBeNull();

    store.remember(session);
    expect(store.latest()).toEqual(session);

    store.dismiss();
    expect(store.latest()).toBeNull();
  });

  it('never writes the token to web storage', () => {
    TestBed.inject(SessionStore).remember(session);

    expect(JSON.stringify({ ...localStorage })).not.toContain(session.token);
    expect(JSON.stringify({ ...sessionStorage })).not.toContain(session.token);
  });
});
