import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { settle } from '../../testing/test-helpers';
import { AccessDeniedPage } from './access-denied';

describe('AccessDeniedPage', () => {
  async function render(
    inputs: { reason?: string; login?: string },
    organization: string | null = 'fake-org',
  ) {
    TestBed.configureTestingModule({
      imports: [AccessDeniedPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const fixture = TestBed.createComponent(AccessDeniedPage);
    for (const [name, value] of Object.entries(inputs)) {
      fixture.componentRef.setInput(name, value);
    }
    await settle(fixture);
    TestBed.inject(HttpTestingController)
      .expectOne('/api/auth/me')
      .flush({ enabled: true, organization, signedIn: false, sessionEnded: false, account: null });
    await settle(fixture);
    return fixture.nativeElement as HTMLElement;
  }

  it('says the account is not a member, naming the organization and the account', async () => {
    const root = await render({ reason: 'not-member', login: 'grace' });

    expect(root.querySelector('h1')?.textContent).toBe('You are not a member of fake-org');
    expect(root.textContent).toContain('You signed in as grace.');
    expect(root.querySelector('section')?.getAttribute('data-reason')).toBe('not-member');
  });

  it('offers a different account (through the account picker) and no retry for a non-member', async () => {
    const root = await render({ reason: 'not-member' });

    const links = [...root.querySelectorAll('a')].map((a) => [
      a.textContent?.trim(),
      a.getAttribute('href'),
    ]);
    expect(links).toEqual([
      ['Sign in with a different account', '/api/auth/github/login?returnUrl=%2F&select=1'],
    ]);
  });

  it('offers Try again where waiting can fix it', async () => {
    const root = await render({ reason: 'pending' });

    const links = [...root.querySelectorAll('a')].map((a) => a.textContent?.trim());
    expect(links).toEqual(['Try again', 'Sign in with a different account']);
  });

  it('shows plain text for a made-up reason or login rather than anything from the address', async () => {
    const root = await render({ reason: '<img src=x onerror=alert(1)>', login: '<b>x</b>' });

    expect(root.querySelector('h1')?.textContent).toBe('We could not check your membership');
    expect(root.querySelector('img')).toBeNull();
    expect(root.querySelector('b')).toBeNull();
  });
});
