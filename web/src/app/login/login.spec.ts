import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ada, settle } from '../../testing/test-helpers';
import { LoginPage } from './login';

describe('LoginPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  async function render(me: object, returnUrl?: string) {
    const fixture = TestBed.createComponent(LoginPage);
    if (returnUrl) {
      fixture.componentRef.setInput('returnUrl', returnUrl);
    }
    await settle(fixture);
    http.expectOne('/api/auth/me').flush(me);
    await settle(fixture);
    return fixture.nativeElement as HTMLElement;
  }

  it('offers Sign in with GitHub as a plain link to the API, naming the organization', async () => {
    const root = await render(
      {
        enabled: true,
        organization: 'fake-org',
        signedIn: false,
        sessionEnded: false,
        account: null,
      },
      '/r/ABC234',
    );

    expect(root.querySelector('h1')?.textContent).toBe('Sign in');
    expect(root.textContent).toContain('fake-org');
    const link = root.querySelector('a.github-button');
    expect(link?.textContent).toContain('Sign in with GitHub');
    expect(link?.getAttribute('href')).toBe('/api/auth/github/login?returnUrl=%2Fr%2FABC234');
  });

  it('will not carry an off-site return address into the link', async () => {
    const root = await render(
      { enabled: true, organization: 'o', signedIn: false, sessionEnded: false, account: null },
      'https://evil.example',
    );

    expect(root.querySelector('a.github-button')?.getAttribute('href')).toBe(
      '/api/auth/github/login?returnUrl=%2F',
    );
  });

  it('explains that sign-in is not set up when the server has no GitHub settings', async () => {
    const root = await render({
      enabled: false,
      organization: null,
      signedIn: false,
      sessionEnded: false,
      account: null,
    });

    expect(root.querySelector('a.github-button')).toBeNull();
    expect(root.textContent).toContain('not set up');
  });

  it('tells someone already signed in and lets them continue', async () => {
    const root = await render(
      { enabled: true, organization: 'o', signedIn: true, sessionEnded: false, account: ada },
      '/r/ABC234',
    );

    expect(root.textContent).toContain('signed in as Ada Lovelace');
    expect(root.querySelector('a.primary')?.getAttribute('href')).toBe('/r/ABC234');
  });

  it('says when a sign-in ended because it could not be confirmed', async () => {
    const root = await render({
      enabled: true,
      organization: 'o',
      signedIn: false,
      sessionEnded: true,
      account: null,
    });

    expect(root.querySelector('[role="status"]')?.textContent).toContain('ended');
  });
});
