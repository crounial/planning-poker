import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { SessionStore } from '../rooms/session-store';
import { choose, session, submit, text, typeInto, settle } from '../../testing/test-helpers';
import { CreateRoomForm } from './create-room-form';

describe('CreateRoomForm', () => {
  let fixture: ComponentFixture<CreateRoomForm>;
  let root: HTMLElement;
  let http: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [CreateRoomForm],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(CreateRoomForm);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  });

  afterEach(() => http.verify());

  async function fillValid(): Promise<void> {
    typeInto(root, '#create-name', '  Sprint 42 ');
    typeInto(root, '#create-display-name', ' Ada ');
    await settle(fixture);
  }

  it('shows the fields with labels', () => {
    for (const label of ['Room name', 'Your name', 'Card deck', 'Passphrase']) {
      expect(text(fixture)).toContain(label);
    }
    expect(root.querySelector('#create-custom-deck')).toBeNull();
  });

  it('does not call the API and explains what is missing when empty', async () => {
    submit(root);
    await settle(fixture);

    http.expectNone('/api/rooms');
    const errors = [...root.querySelectorAll('.field-error')].map((e) => e.textContent?.trim());
    expect(errors).toHaveLength(2);
    expect(text(fixture)).toContain('Enter a room name');
    expect(text(fixture)).toContain('Enter the name others will see');
    expect(root.querySelector('#create-name')?.getAttribute('aria-invalid')).toBe('true');
  });

  it('treats whitespace-only names as missing', async () => {
    typeInto(root, '#create-name', '   ');
    typeInto(root, '#create-display-name', '   ');
    submit(root);
    await settle(fixture);

    http.expectNone('/api/rooms');
    expect(root.querySelectorAll('.field-error')).toHaveLength(2);
  });

  it('requires at least 4 characters when a passphrase is set', async () => {
    await fillValid();
    typeInto(root, '#create-passphrase', 'abc');
    submit(root);
    await settle(fixture);

    http.expectNone('/api/rooms');
    expect(text(fixture)).toContain('at least 4 characters');
  });

  it('creates the room, remembers the token, and opens the room page', async () => {
    await fillValid();
    submit(root);
    await settle(fixture);

    const request = http.expectOne('/api/rooms');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      name: 'Sprint 42',
      displayName: 'Ada',
      deckKind: 'Fibonacci',
    });
    request.flush(session);
    await settle(fixture);

    expect(TestBed.inject(SessionStore).latest()).toEqual(session);
    expect(navigate).toHaveBeenCalledWith(['/r', 'ABC234']);
  });

  it('sends a passphrase only when one was typed', async () => {
    await fillValid();
    typeInto(root, '#create-passphrase', 'open sesame');
    submit(root);
    await settle(fixture);

    const request = http.expectOne('/api/rooms');
    expect(request.request.body).toMatchObject({ passphrase: 'open sesame' });
    request.flush(session);
  });

  it('asks for custom cards and sends them parsed', async () => {
    await fillValid();
    choose(root, '#create-deck', 'Custom');
    await settle(fixture);
    expect(root.querySelector('#create-custom-deck')).not.toBeNull();

    typeInto(root, '#create-custom-deck', 'S, M ,L, ?');
    submit(root);
    await settle(fixture);

    const request = http.expectOne('/api/rooms');
    expect(request.request.body).toMatchObject({
      deckKind: 'Custom',
      customDeck: ['S', 'M', 'L', '?'],
    });
    request.flush(session);
  });

  it('rejects an unusable custom deck without calling the API', async () => {
    await fillValid();
    choose(root, '#create-deck', 'Custom');
    await settle(fixture);
    typeInto(root, '#create-custom-deck', 'only-one');
    submit(root);
    await settle(fixture);

    http.expectNone('/api/rooms');
    expect(text(fixture)).toContain('Enter 2 to 20 cards');
  });

  it('does not send cards typed earlier after switching back to a standard deck', async () => {
    await fillValid();
    choose(root, '#create-deck', 'Custom');
    await settle(fixture);
    typeInto(root, '#create-custom-deck', 'S, M');
    choose(root, '#create-deck', 'TShirt');
    await settle(fixture);
    submit(root);
    await settle(fixture);

    const request = http.expectOne('/api/rooms');
    expect(request.request.body).toEqual({
      name: 'Sprint 42',
      displayName: 'Ada',
      deckKind: 'TShirt',
    });
    request.flush(session);
  });

  it('shows the server problem, keeps the form, and does not navigate', async () => {
    await fillValid();
    submit(root);
    await settle(fixture);

    http.expectOne('/api/rooms').flush(
      {
        title: 'One or more validation errors occurred.',
        errors: { Name: ['Name is required.'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle(fixture);

    const alert = root.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Name is required.');
    expect(navigate).not.toHaveBeenCalled();
    expect((root.querySelector('#create-name') as HTMLInputElement).value).toBe('  Sprint 42 ');
  });

  it('disables the button while the request is in flight and re-enables it after', async () => {
    await fillValid();
    submit(root);
    await settle(fixture);

    const button = root.querySelector<HTMLButtonElement>('button[type="submit"]');
    expect(button?.disabled).toBe(true);
    expect(button?.textContent).toContain('Creating');

    http.expectOne('/api/rooms').error(new ProgressEvent('error'));
    await settle(fixture);

    expect(button?.disabled).toBe(false);
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Cannot reach the server');
  });
});
