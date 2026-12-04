import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { settle } from '../testing/test-helpers';
import { App } from './app';
import { HeaderIdentity } from './identity';
import { routes } from './app.routes';

@Component({ template: '<p>Page</p>' })
class Blank {}

describe('App', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
  });

  it('has a brand link home and a skip link to the content', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;

    expect(root.querySelector('a.brand')?.textContent).toContain('Planning Poker');
    expect(root.querySelector('a.skip-link')?.getAttribute('href')).toBe('#main');
    expect(root.querySelector('main#main')).not.toBeNull();
  });

  it('shows your name and avatar in the header only while you are in a room', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.who')).toBeNull();

    TestBed.inject(HeaderIdentity).you.set({ displayName: 'Blake', role: 'Facilitator' });
    await fixture.whenStable();
    expect(root.querySelector('.who-name')?.textContent).toBe('Blake');
    expect(root.querySelector('.who .avatar')?.textContent).toContain('B');
    expect(root.querySelector('.who')?.getAttribute('title')).toBe('Facilitator');
    expect(root.querySelector('.header-end app-theme-toggle')).not.toBeNull();

    TestBed.inject(HeaderIdentity).you.set(null);
    await fixture.whenStable();
    expect(root.querySelector('.who')).toBeNull();
  });

  it('shows the landing page at the root', async () => {
    const harness = await RouterTestingHarness.create();
    const landing = await harness.navigateByUrl('/');

    expect(landing).toBeTruthy();
    expect((harness.routeNativeElement as HTMLElement).textContent).toContain('Start a room');
  });

  it('sends unknown paths back to the landing page', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/nothing/here');

    expect(TestBed.inject(Router).url).toBe('/');
  });

  it('moves focus to the main content after navigating, but not on the first load', async () => {
    const fixture = TestBed.createComponent(App);
    document.body.append(fixture.nativeElement as HTMLElement);
    const router = TestBed.inject(Router);
    router.resetConfig([
      { path: '', component: Blank },
      { path: 'other', component: Blank },
    ]);
    await router.navigateByUrl('/');
    await fixture.whenStable();
    expect(document.activeElement?.id).not.toBe('main');

    await router.navigateByUrl('/other');
    await fixture.whenStable();
    expect(document.activeElement?.id).toBe('main');
    (fixture.nativeElement as HTMLElement).remove();
  });

  describe('GitHub sign-in', () => {
    const me = (overrides: object) => ({
      enabled: true,
      organization: 'fake-org',
      signedIn: false,
      sessionEnded: false,
      account: null,
      ...overrides,
    });

    async function start(answer: object, status = 200) {
      const http = TestBed.inject(HttpTestingController);
      const fixture = TestBed.createComponent(App);
      await settle(fixture);
      const request = http.expectOne('/api/auth/me');
      if (status === 200) {
        request.flush(answer);
      } else {
        request.flush(answer, { status, statusText: 'x' });
      }
      await settle(fixture);
      return { fixture, root: fixture.nativeElement as HTMLElement };
    }

    it('shows nothing about sign-in when the server has no GitHub settings', async () => {
      const { root } = await start(me({ enabled: false, organization: null }));

      expect(root.querySelector('.header-link')).toBeNull();
      expect(root.querySelector('app-account-chip')).toBeNull();
    });

    it('offers Sign in to a signed-out visitor', async () => {
      const { root } = await start(me({}));

      expect(root.querySelector('.header-end a.header-link')?.textContent).toContain('Sign in');
      expect(root.querySelector('app-account-chip')).toBeNull();
    });

    it('shows the signed-in account in the header', async () => {
      const { root } = await start(
        me({
          signedIn: true,
          account: {
            id: 'u-1',
            login: 'ada',
            name: 'Ada Lovelace',
            displayName: 'Ada Lovelace',
            avatarUrl: 'https://avatars.githubusercontent.com/u/1001?v=4',
          },
        }),
      );

      expect(root.querySelector('.header-end app-account-chip .who-name')?.textContent).toBe(
        'Ada Lovelace',
      );
      expect(root.querySelector('.header-link')).toBeNull();
    });

    it('tells the visitor when their sign-in ended', async () => {
      const { root } = await start(me({ sessionEnded: true }));

      expect(root.querySelector('main .session-ended')?.textContent).toContain('sign-in ended');
    });

    it('shows the access-denied page when the account was removed from the organization', async () => {
      const router = TestBed.inject(Router);
      const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);

      await start({ type: 'urn:planning-poker:not-an-org-member', organization: 'fake-org' }, 403);

      expect(navigate).toHaveBeenCalledWith(['/access-denied'], {
        queryParams: { reason: 'not-member' },
        replaceUrl: true,
      });
    });
  });
});
