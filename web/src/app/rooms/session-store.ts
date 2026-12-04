import { Injectable, signal } from '@angular/core';
import { ParticipantSession } from './models';

/**
 * Holds the token the API returned when the user created or joined a room, in memory only, so the room
 * page can show it once for saving. The API also sets it as an HTTP-only cookie, which is what actually
 * authenticates requests; the token is never written to localStorage or sessionStorage.
 */
@Injectable({ providedIn: 'root' })
export class SessionStore {
  private readonly issued = signal<ParticipantSession | null>(null);

  /** The most recently issued session, until it is dismissed. */
  readonly latest = this.issued.asReadonly();

  remember(session: ParticipantSession): void {
    this.issued.set(session);
  }

  dismiss(): void {
    this.issued.set(null);
  }
}
