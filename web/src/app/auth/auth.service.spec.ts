import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ada } from '../../testing/test-helpers';
import { AuthService, NOT_AN_ORG_MEMBER, loginUrl, safeReturnUrl } from './auth.service';

describe('AuthService', () => {
  let http: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => http.verify());

  it('loads who is signed in, once, and shares one request between callers', async () => {
    const first = auth.load();
    const second = auth.load();
    http.expectOne('/api/auth/me').flush({
      enabled: true,
      organization: 'fake-org',
      signedIn: true,
      sessionEnded: false,
      account: ada,
    });
    await Promise.all([first, second]);

    expect(auth.enabled()).toBe(true);
    expect(auth.organization()).toBe('fake-org');
    expect(auth.account()?.login).toBe('ada');
    expect(auth.signedIn()).toBe(true);
    await auth.load();
    http.expectNone('/api/auth/me');
  });

  it('reads as signed out and switched off when GitHub is not configured', async () => {
    const loading = auth.load();
    http.expectOne('/api/auth/me').flush({
      enabled: false,
      organization: null,
      signedIn: false,
      sessionEnded: false,
      account: null,
    });
    await loading;

    expect(auth.enabled()).toBe(false);
    expect(auth.account()).toBeNull();
  });

  it('notes that a session ended', async () => {
    const loading = auth.load();
    http.expectOne('/api/auth/me').flush({
      enabled: true,
      organization: 'fake-org',
      signedIn: false,
      sessionEnded: true,
      account: null,
    });
    await loading;

    expect(auth.sessionEnded()).toBe(true);
  });

  it('notes removal from the organization when the server answers 403 with the problem type', async () => {
    const loading = auth.load();
    http
      .expectOne('/api/auth/me')
      .flush(
        { type: NOT_AN_ORG_MEMBER, title: 'No longer a member', organization: 'fake-org' },
        { status: 403, statusText: 'Forbidden' },
      );
    await loading;

    expect(auth.removedFromOrganization()).toBe(true);
    expect(auth.organization()).toBe('fake-org');
    expect(auth.account()).toBeNull();
  });

  it('treats an unreachable server as not signed in without caching that answer', async () => {
    const loading = auth.load();
    http.expectOne('/api/auth/me').error(new ProgressEvent('error'));
    const me = await loading;

    expect(me.signedIn).toBe(false);
    expect(auth.loaded()).toBe(false);
    const again = auth.load();
    http.expectOne('/api/auth/me').flush({
      enabled: true,
      organization: 'o',
      signedIn: false,
      sessionEnded: false,
      account: null,
    });
    await again;
    expect(auth.loaded()).toBe(true);
  });

  it('signs out with a POST that carries the XSRF header from the cookie, then reads as signed out', async () => {
    document.cookie = 'XSRF-TOKEN=fake-xsrf-value; path=/';
    const loading = auth.load();
    http.expectOne('/api/auth/me').flush({
      enabled: true,
      organization: 'o',
      signedIn: true,
      sessionEnded: false,
      account: ada,
    });
    await loading;

    const done = auth.signOut();
    const request = http.expectOne('/api/auth/logout');
    expect(request.request.method).toBe('POST');
    expect(request.request.headers.get('X-XSRF-TOKEN')).toBe('fake-xsrf-value');
    request.flush(null, { status: 204, statusText: 'No Content' });
    await done;
    document.cookie = 'XSRF-TOKEN=; path=/; max-age=0';

    expect(auth.account()).toBeNull();
    expect(auth.signedIn()).toBe(false);
    expect(auth.enabled()).toBe(true);
  });
});

describe('return addresses', () => {
  it.each(['/', '/r/ABC234', '/r/ABC234?x=1'])('keeps the path %s', (path) => {
    expect(safeReturnUrl(path)).toBe(path);
  });

  it.each([
    undefined,
    null,
    '',
    'https://evil.example/',
    '//evil.example',
    '/\\evil.example',
    'javascript:alert(1)',
    '/api/auth/me',
    '/hubs/room',
    '/a\nb',
    '/' + 'a'.repeat(300),
  ])('replaces %s with the start page', (candidate) => {
    expect(safeReturnUrl(candidate)).toBe('/');
  });

  it('builds the sign-in link with an encoded return address, and can ask for the account picker', () => {
    expect(loginUrl('/r/ABC234')).toBe('/api/auth/github/login?returnUrl=%2Fr%2FABC234');
    expect(loginUrl('https://evil.example')).toBe('/api/auth/github/login?returnUrl=%2F');
    expect(loginUrl('/', true)).toBe('/api/auth/github/login?returnUrl=%2F&select=1');
  });
});
