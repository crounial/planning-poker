import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { SessionStore } from '../rooms/session-store';
import {
  click,
  fakeHubFactory,
  person,
  session,
  settle,
  snapshot,
  submit,
  text,
  tick,
  typeInto,
} from '../../testing/test-helpers';
import { RoomSnapshot } from '../rooms/models';
import { RoomPage } from './room';

describe('RoomPage', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<RoomPage>;
  let root: HTMLElement;
  let hubs: ReturnType<typeof fakeHubFactory>;

  async function open(code = 'ABC234'): Promise<void> {
    fixture = TestBed.createComponent(RoomPage);
    fixture.componentRef.setInput('code', code);
    root = fixture.nativeElement as HTMLElement;
    // Not whenStable(): the resource keeps the app "unstable" until its request is answered.
    fixture.detectChanges();
    await tick();
  }

  async function flushSnapshot(): Promise<void> {
    http.expectOne('/api/rooms/ABC234').flush(snapshot);
    await settle(fixture);
  }

  beforeEach(() => {
    hubs = fakeHubFactory();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: HUB_CONNECTION_FACTORY, useValue: hubs.factory },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('shows a loading message, then asks the API for the normalized code', async () => {
    await open(' abc234 ');

    expect(text(fixture)).toContain('Loading room');
    const request = http.expectOne('/api/rooms/ABC234');
    expect(request.request.method).toBe('GET');
    request.flush(snapshot);
  });

  it('renders the room, who you are, and the participants', async () => {
    await open();
    http.expectOne('/api/rooms/ABC234').flush({
      ...snapshot,
      participants: [
        person('p-1', 'Ada', true),
        { ...person('p-2', 'Grace', true), role: 'Voter' },
      ],
    });
    await settle(fixture);

    expect(root.querySelector('h1')?.textContent).toContain('Sprint 42');
    expect(root.querySelector('.code-large')?.textContent).toContain('ABC234');
    expect(text(fixture)).toContain('Open');
    expect(text(fixture)).toContain('Passphrase required to join');
    expect(text(fixture)).toContain('You are Grace (Voter)');
    const people = [...root.querySelectorAll('.participants li')].map((li) => li.textContent);
    expect(people).toHaveLength(2);
    expect(people[0]).toContain('Ada');
    expect(people[1]).toContain('Grace');
    expect(people[1]).toContain('you');
    expect(root.querySelector('#participants-heading')?.textContent).toContain('Online (2)');
    expect(root.querySelector('#offline-heading')).toBeNull();
  });

  it('shows custom cards and an empty story list', async () => {
    await open();
    await flushSnapshot();

    expect([...root.querySelectorAll('.chips li')].map((li) => li.textContent)).toEqual([
      'S',
      'M',
      'L',
    ]);
    expect(text(fixture)).toContain('No stories yet.');
  });

  it('lists stories when there are some', async () => {
    await open();
    http.expectOne('/api/rooms/ABC234').flush({
      ...snapshot,
      stories: [
        { id: 's1', title: 'Login page', status: 'Pending', sortOrder: 1, currentRound: 1 },
      ],
    });
    await settle(fixture);

    expect(root.querySelector('.stories')?.textContent).toContain('Login page');
    expect(text(fixture)).not.toContain('No stories yet.');
  });

  it('marks a closed room', async () => {
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush({ ...snapshot, room: { ...snapshot.room, status: 'Closed' } });
    await settle(fixture);

    expect(root.querySelector('.badge')?.textContent).toContain('Closed');
    expect(root.querySelector('.badge')?.classList).toContain('badge-closed');
  });

  it('offers to join when the visitor is not a participant (401), then shows the room', async () => {
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush({ title: 'Not a participant' }, { status: 401, statusText: 'Unauthorized' });
    await settle(fixture);

    expect(text(fixture)).toContain('Join room ABC234');
    expect(root.querySelector('#join-code')).toBeNull();

    typeInto(root, '#join-display-name', 'Grace');
    submit(root);
    await settle(fixture);
    http
      .expectOne('/api/rooms/ABC234/join')
      .flush({ ...session, displayName: 'Grace', role: 'Voter' });
    await tick();
    fixture.detectChanges(); // the join triggers a reload; the app is not stable until it is answered

    // Joining reloads the snapshot, now authorized by the cookie the API set.
    await flushSnapshot();
    expect(root.querySelector('h1')?.textContent).toContain('Sprint 42');
  });

  it('says so when the room does not exist (404)', async () => {
    await open('ZZZZZZ');
    http
      .expectOne('/api/rooms/ZZZZZZ')
      .flush({ title: 'Room not found' }, { status: 404, statusText: 'Not Found' });
    await settle(fixture);

    expect(root.querySelector('h1')?.textContent).toContain('Room not found');
    expect(text(fixture)).toContain('ZZZZZZ');
    expect(root.querySelector('a[href="/"]')).not.toBeNull();
  });

  it('shows other failures and retries on request', async () => {
    await open();
    http
      .expectOne('/api/rooms/ABC234')
      .flush({ title: 'The server had a problem' }, { status: 500, statusText: 'Server Error' });
    await settle(fixture);
    expect(text(fixture)).toContain('The server had a problem');

    click(root, 'button');
    await tick();
    await flushSnapshot();

    expect(root.querySelector('h1')?.textContent).toContain('Sprint 42');
  });

  describe('access token', () => {
    it('is shown once for the room just created or joined, and can be dismissed', async () => {
      TestBed.inject(SessionStore).remember(session);
      await open();
      await flushSnapshot();

      const input = root.querySelector<HTMLInputElement>('#access-token');
      expect(input?.value).toBe('token-value-123');
      expect(input?.readOnly).toBe(true);
      expect(text(fixture)).toContain('cannot be recovered');

      click(root, '.token-panel button:last-of-type');
      await settle(fixture);

      expect(root.querySelector('#access-token')).toBeNull();
      expect(TestBed.inject(SessionStore).latest()).toBeNull();
    });

    it('is not shown for a different room or when nothing was issued', async () => {
      TestBed.inject(SessionStore).remember({ ...session, code: 'QQQQQQ' });
      await open();
      await flushSnapshot();

      expect(root.querySelector('#access-token')).toBeNull();
    });
  });

  describe('copying', () => {
    let writeText: ReturnType<typeof vi.fn>;

    beforeEach(() => {
      writeText = vi.fn().mockResolvedValue(undefined);
      Object.defineProperty(navigator, 'clipboard', {
        value: { writeText },
        configurable: true,
      });
    });

    it('copies the invite link for the room', async () => {
      await open();
      await flushSnapshot();

      click(root, '.invite button');
      await settle(fixture);

      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/r/ABC234`);
      expect(root.querySelector('[role="status"]')?.textContent).toContain('Invite link copied');
    });

    it('explains when copying is unavailable', async () => {
      writeText.mockRejectedValue(new Error('denied'));
      await open();
      await flushSnapshot();

      click(root, '.invite button');
      await settle(fixture);

      expect(text(fixture)).toContain('Copy is not available here');
    });
  });

  describe('live updates', () => {
    const roomWith = (participants = snapshot.participants): RoomSnapshot => ({
      ...snapshot,
      participants,
    });

    async function openLive(
      participants = [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
    ) {
      await open();
      http.expectOne('/api/rooms/ABC234').flush(roomWith(participants));
      await settle(fixture);
    }

    it('connects to the room hub once the room has loaded, and says it is live', async () => {
      await openLive();

      expect(hubs.created.map((c) => c.code)).toEqual(['ABC234']);
      expect(text(fixture)).toContain('Live');
    });

    it('does not connect when the visitor must join first or the room does not exist', async () => {
      await open();
      http
        .expectOne('/api/rooms/ABC234')
        .flush({ title: 'Not a participant' }, { status: 401, statusText: 'Unauthorized' });
      await settle(fixture);

      expect(hubs.created).toEqual([]);
    });

    it('shows a participant who joins, without a refresh', async () => {
      await openLive([person('p-2', 'Grace', true)]);

      hubs
        .last()
        .emit('participantJoined', person('p-3', 'Linus', false, '2026-12-04T03:05:00+00:00'));
      await settle(fixture);

      expect(text(fixture)).toContain('Linus');
      expect(root.querySelector('#offline-heading')?.textContent).toContain('Offline (1)');
      expect(root.querySelector('[aria-live="polite"]')?.textContent).toContain('Linus joined');
    });

    it('moves a participant between Online and Offline as they connect and disconnect', async () => {
      await openLive();
      expect(root.querySelector('#participants-heading')?.textContent).toContain('Online (2)');

      hubs.last().emit('presenceChanged', { participantId: 'p-1', isConnected: false, at: 'x' });
      await settle(fixture);

      expect(root.querySelector('#participants-heading')?.textContent).toContain('Online (1)');
      expect(root.querySelector('#offline-heading')?.textContent).toContain('Offline (1)');
      expect(root.querySelector('.participants-offline')?.textContent).toContain('Ada');
      expect(root.querySelector('[aria-live="polite"]')?.textContent).toContain('Ada is offline');

      hubs.last().emit('presenceChanged', { participantId: 'p-1', isConnected: true, at: 'y' });
      await settle(fixture);

      expect(root.querySelector('#participants-heading')?.textContent).toContain('Online (2)');
      expect(root.querySelector('#offline-heading')).toBeNull();
    });

    it('replaces what it shows with the snapshot the server pushes', async () => {
      await openLive([person('p-2', 'Grace', false)]);
      expect(text(fixture)).toContain('Nobody is connected right now.');

      hubs
        .last()
        .emit('snapshot', roomWith([person('p-1', 'Ada', true), person('p-2', 'Grace', true)]));
      await settle(fixture);

      expect(text(fixture)).not.toContain('Nobody is connected');
      expect(root.querySelector('#participants-heading')?.textContent).toContain('Online (2)');
    });

    it('tells the user when the connection drops, and offers to reconnect', async () => {
      await openLive();

      hubs.last().dropAndRetry();
      await settle(fixture);
      expect(text(fixture)).toContain('Trying to reconnect');

      hubs.last().giveUp();
      await settle(fixture);
      expect(text(fixture)).toContain('will not update');

      click(root, '.live-status button');
      await settle(fixture);

      expect(hubs.created).toHaveLength(2);
      expect(text(fixture)).toContain('Live');
    });

    it('closes the connection when the page is left', async () => {
      await openLive();
      const hub = hubs.last();

      fixture.destroy();

      expect(hub.stopped).toBe(1);
    });

    it('does not use the token or any browser storage for the connection', async () => {
      TestBed.inject(SessionStore).remember(session);
      await openLive();

      expect(hubs.created.map((c) => c.code)).toEqual(['ABC234']);
      expect(window.localStorage.length).toBe(0);
      expect(window.sessionStorage.length).toBe(0);
    });
  });
});
