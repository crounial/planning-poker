import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { ada } from '../../testing/test-helpers';
import { NOT_AN_ORG_MEMBER } from './auth.service';
import { authGuard } from './auth.guard';

describe('authGuard', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function run(url: string): Promise<boolean | UrlTree> {
    const result = TestBed.runInInjectionContext(() => authGuard({} as never, { url } as never));
    return Promise.resolve(result as Promise<boolean | UrlTree>);
  }

  async function runWith(url: string, answer: object | null, status = 200) {
    const result = run(url);
    await Promise.resolve();
    const request = http.expectOne('/api/auth/me');
    if (status === 200) {
      request.flush(answer);
    } else {
      request.flush(answer, { status, statusText: 'x' });
    }
    return result;
  }

  it('lets a signed-in member through', async () => {
    expect(
      await runWith('/r/ABC234', {
        enabled: true,
        organization: 'o',
        signedIn: true,
        sessionEnded: false,
        account: ada,
      }),
    ).toBe(true);
  });

  it('lets nobody into rooms when the server has no GitHub settings: the sign-in page explains', async () => {
    const result = await runWith('/r/ABC234', {
      enabled: false,
      organization: null,
      signedIn: false,
      sessionEnded: false,
      account: null,
    });

    expect(result).toBeInstanceOf(UrlTree);
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe(
      '/login?returnUrl=%2Fr%2FABC234',
    );
  });

  it('sends a signed-out visitor to the sign-in page and remembers where they were going', async () => {
    const result = await runWith('/r/ABC234', {
      enabled: true,
      organization: 'o',
      signedIn: false,
      sessionEnded: false,
      account: null,
    });

    expect(result).toBeInstanceOf(UrlTree);
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe(
      '/login?returnUrl=%2Fr%2FABC234',
    );
  });

  it('sends a member who was removed to the access-denied page', async () => {
    const result = await runWith('/r/ABC234', { type: NOT_AN_ORG_MEMBER, organization: 'o' }, 403);

    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe(
      '/access-denied?reason=not-member',
    );
  });
});
