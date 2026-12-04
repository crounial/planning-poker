import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** The signed-in GitHub account. Holds no token: the browser never sees GitHub's token or ours. */
export interface Account {
  id: string;
  login: string;
  name: string | null;
  displayName: string;
  avatarUrl: string;
}

/** Answer of `GET /api/auth/me`. */
export interface Me {
  /** False when the server has no GitHub settings: rooms work the old way and there is nothing to sign in to. */
  enabled: boolean;
  organization: string | null;
  signedIn: boolean;
  /** A session existed but could not be confirmed any more (for example GitHub was unreachable for hours). */
  sessionEnded: boolean;
  account: Account | null;
}

const NOT_SIGNED_IN: Me = {
  enabled: false,
  organization: null,
  signedIn: false,
  sessionEnded: false,
  account: null,
};

/** Problem type the API uses when the person was removed from the organization. */
export const NOT_AN_ORG_MEMBER = 'urn:planning-poker:not-an-org-member';

/**
 * Who is signed in with GitHub. Loaded once at start-up (`load`) and again after sign-out. The sign-in itself is a
 * full-page trip to GitHub and back, so there is no sign-in method here, only links built by `loginUrl`.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly state = signal<Me | null>(null);
  private readonly removed = signal(false);
  private pending: Promise<Me> | null = null;

  readonly loaded = computed(() => this.state() !== null);
  readonly enabled = computed(() => this.state()?.enabled ?? false);
  readonly organization = computed(() => this.state()?.organization ?? null);
  readonly account = computed(() => this.state()?.account ?? null);
  readonly signedIn = computed(() => this.state()?.signedIn ?? false);
  readonly sessionEnded = computed(() => this.state()?.sessionEnded ?? false);
  /** True when the server says this browser's account is no longer a member of the organization. */
  readonly removedFromOrganization = this.removed.asReadonly();

  /** Reads `/api/auth/me` (once, unless `force`). Never rejects: an unreachable server reads as "not signed in". */
  load(force = false): Promise<Me> {
    const current = this.state();
    if (current && !force) {
      return Promise.resolve(current);
    }
    this.pending ??= this.fetch().finally(() => (this.pending = null));
    return this.pending;
  }

  /** Ends the session. The XSRF header is added by Angular's built-in interceptor from the XSRF-TOKEN cookie. */
  async signOut(): Promise<void> {
    await firstValueFrom(this.http.post<void>('/api/auth/logout', null));
    const current = this.state();
    this.state.set({
      ...(current ?? NOT_SIGNED_IN),
      signedIn: false,
      sessionEnded: false,
      account: null,
    });
  }

  private async fetch(): Promise<Me> {
    try {
      const me = await firstValueFrom(this.http.get<Me>('/api/auth/me'));
      this.removed.set(false);
      this.state.set(me);
      return me;
    } catch (error) {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 403 &&
        (error.error as { type?: string } | null)?.type === NOT_AN_ORG_MEMBER
      ) {
        const organization = (error.error as { organization?: string }).organization ?? null;
        const me: Me = { ...NOT_SIGNED_IN, enabled: true, organization };
        this.removed.set(true);
        this.state.set(me);
        return me;
      }
      return NOT_SIGNED_IN;
    }
  }
}

/** Only a path on this site may be used as the place to return to (the server checks again). */
export function safeReturnUrl(candidate: string | null | undefined): string {
  if (
    !candidate ||
    candidate.length > 200 ||
    !candidate.startsWith('/') ||
    candidate.startsWith('//') ||
    candidate.includes('\\') ||
    // eslint-disable-next-line no-control-regex
    /[\u0000-\u001f\u007f]/.test(candidate) ||
    /^\/(api|hubs)\//i.test(candidate)
  ) {
    return '/';
  }
  return candidate;
}

/** The address that starts the GitHub sign-in (a full-page navigation, so it is a plain link, not a route). */
export function loginUrl(returnUrl?: string | null, chooseAccount = false): string {
  const parts = [`returnUrl=${encodeURIComponent(safeReturnUrl(returnUrl))}`];
  if (chooseAccount) {
    parts.push('select=1');
  }
  return `/api/auth/github/login?${parts.join('&')}`;
}
