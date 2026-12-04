import { Injectable, signal } from '@angular/core';
import { ParticipantRole } from './rooms/models';

/**
 * Who the signed-in participant is in the room being shown, for the app header. The room page sets it while it
 * shows a room and clears it when it goes. It holds a name and a role only, never a token.
 */
@Injectable({ providedIn: 'root' })
export class HeaderIdentity {
  readonly you = signal<{ displayName: string; role: ParticipantRole } | null>(null);
}
