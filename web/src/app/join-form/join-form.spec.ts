import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ParticipantSession } from '../rooms/models';
import { SessionStore } from '../rooms/session-store';
import { click, session, submit, text, typeInto, settle } from '../../testing/test-helpers';
import { JoinForm } from './join-form';

describe('JoinForm', () => {
  let fixture: ComponentFixture<JoinForm>;
  let root: HTMLElement;
  let http: HttpTestingController;
  let joined: ParticipantSession[];

  async function create(fixedCode: string | null): Promise<void> {
    TestBed.configureTestingModule({
      imports: [JoinForm],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(JoinForm);
    fixture.componentRef.setInput('fixedCode', fixedCode);
    joined = [];
    fixture.componentInstance.joined.subscribe((s) => joined.push(s));
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  afterEach(() => http.verify());

  describe('on the landing page (code typed by the user)', () => {
    beforeEach(() => create(null));

    it('asks for the code', () => {
      expect(root.querySelector('#join-code')).not.toBeNull();
      expect(text(fixture)).toContain('Join a room');
    });

    it('rejects a malformed code without calling the API', async () => {
      typeInto(root, '#join-code', 'ABC10O');
      typeInto(root, '#join-display-name', 'Grace');
      submit(root);
      await settle(fixture);

      http.expectNone(() => true);
      expect(text(fixture)).toContain('Codes have 6 letters or digits');
      expect(root.querySelector('#join-code')?.getAttribute('aria-invalid')).toBe('true');
    });

    it('requires a display name', async () => {
      typeInto(root, '#join-code', 'ABC234');
      submit(root);
      await settle(fixture);

      http.expectNone(() => true);
      expect(text(fixture)).toContain('Enter the name others will see');
    });

    it('normalizes the code, joins as a voter, remembers the token, and emits', async () => {
      typeInto(root, '#join-code', '  abc234 ');
      typeInto(root, '#join-display-name', ' Grace ');
      submit(root);
      await settle(fixture);

      const request = http.expectOne('/api/rooms/ABC234/join');
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({ displayName: 'Grace', role: 'Voter' });
      request.flush(session);
      await settle(fixture);

      expect(joined).toEqual([session]);
      expect(TestBed.inject(SessionStore).latest()).toEqual(session);
    });

    it('can join as an observer with a passphrase', async () => {
      typeInto(root, '#join-code', 'ABC234');
      typeInto(root, '#join-display-name', 'Grace');
      typeInto(root, '#join-passphrase', 'open sesame');
      click(root, 'input[type="radio"][value="Observer"]');
      submit(root);
      await settle(fixture);

      const request = http.expectOne('/api/rooms/ABC234/join');
      expect(request.request.body).toEqual({
        displayName: 'Grace',
        role: 'Observer',
        passphrase: 'open sesame',
      });
      request.flush({ ...session, role: 'Observer' });
    });

    it.each([
      [403, 'Passphrase required or incorrect', 'This room needs its passphrase to join.'],
      [409, 'Display name already in use', 'Choose a different one.'],
      [404, 'Room not found', 'No room has that code.'],
    ])('shows the server problem for %i and does not emit', async (status, title, detail) => {
      typeInto(root, '#join-code', 'ABC234');
      typeInto(root, '#join-display-name', 'Grace');
      submit(root);
      await settle(fixture);

      http
        .expectOne('/api/rooms/ABC234/join')
        .flush({ title, detail }, { status, statusText: 'x' });
      await settle(fixture);

      const alert = root.querySelector('[role="alert"]');
      expect(alert?.textContent).toContain(title);
      expect(alert?.textContent).toContain(detail);
      expect(joined).toEqual([]);
    });

    it('clears the previous error when submitting again', async () => {
      typeInto(root, '#join-code', 'ABC234');
      typeInto(root, '#join-display-name', 'Grace');
      submit(root);
      await settle(fixture);
      http
        .expectOne('/api/rooms/ABC234/join')
        .flush({ title: 'Display name already in use' }, { status: 409, statusText: 'x' });
      await settle(fixture);
      expect(root.querySelector('[role="alert"]')).not.toBeNull();

      typeInto(root, '#join-display-name', 'Grace 2');
      submit(root);
      await settle(fixture);
      expect(root.querySelector('[role="alert"]')).toBeNull();
      http.expectOne('/api/rooms/ABC234/join').flush(session);
    });
  });

  describe('on a room page (code from the link)', () => {
    beforeEach(() => create('ABC234'));

    it('does not ask for the code and names the room', () => {
      expect(root.querySelector('#join-code')).toBeNull();
      expect(text(fixture)).toContain('Join room ABC234');
    });

    it('joins the fixed room without a code field', async () => {
      typeInto(root, '#join-display-name', 'Grace');
      submit(root);
      await settle(fixture);

      http.expectOne('/api/rooms/ABC234/join').flush(session);
      await settle(fixture);

      expect(joined).toHaveLength(1);
    });
  });
});
