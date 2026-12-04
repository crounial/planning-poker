import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { Observable, catchError, map, of } from 'rxjs';
import { Board } from '../board/board';
import { Players } from '../players/players';
import { RoomControls } from '../room-controls/room-controls';
import { SettingsDialog } from '../settings-dialog/settings-dialog';
import { StoryList } from '../story-list/story-list';
import { AuthService, NOT_AN_ORG_MEMBER, loginUrl } from '../auth/auth.service';
import { JoinForm } from '../join-form/join-form';
import { ApiError } from '../rooms/api-error';
import { ROOM_ARCHIVED, RoomSnapshot } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi, normalizeCode } from '../rooms/rooms-api';

type RoomState =
  | { kind: 'ready'; snapshot: RoomSnapshot }
  | { kind: 'signed-out' }
  | { kind: 'needs-join' }
  | { kind: 'not-found' }
  | { kind: 'archived' }
  | { kind: 'removed' }
  | { kind: 'failed'; error: ApiError };

function toState(error: ApiError): RoomState {
  switch (error.status) {
    case 401:
      return { kind: 'signed-out' };
    case 403:
      // Signed in but not in this room yet (join form), unless the account was removed from the organization.
      return error.type === NOT_AN_ORG_MEMBER ? { kind: 'removed' } : { kind: 'needs-join' };
    case 404:
      return { kind: 'not-found' };
    case 410:
      return error.type === ROOM_ARCHIVED || error.type === null
        ? { kind: 'archived' }
        : { kind: 'failed', error };
    default:
      return { kind: 'failed', error };
  }
}

@Component({
  selector: 'app-room',
  imports: [Board, JoinForm, Players, RoomControls, RouterLink, SettingsDialog, StoryList],
  templateUrl: './room.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [RoomLive],
})
export class RoomPage {
  private readonly api = inject(RoomsApi);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly live = inject(RoomLive);

  /** Bound from the `/r/:code` route parameter. */
  readonly code = input.required<string>();

  protected readonly normalizedCode = computed(() => normalizeCode(this.code()));

  private readonly room = rxResource<RoomState, string>({
    params: () => this.normalizedCode(),
    stream: ({ params }) => this.load(params),
  });

  /** Undefined while the first load is in flight. */
  protected readonly state = computed<RoomState | undefined>(() => this.room.value());

  /** The room as last pushed over the live connection, else what the REST call returned. */
  protected readonly view = computed<RoomSnapshot | null>(() => {
    const current = this.state();
    if (current?.kind !== 'ready') {
      return null;
    }
    const pushed = this.live.snapshot();
    return pushed !== null && pushed.room.code === current.snapshot.room.code
      ? pushed
      : current.snapshot;
  });

  /** Where the sign-in page sends you back to. */
  protected readonly signInHref = computed(() => loginUrl(`/r/${this.normalizedCode()}`));

  protected readonly feedback = signal<string | null>(null);
  protected readonly settingsOpen = signal(false);

  constructor() {
    // The account lost its place in the organization: the room closes for it, and the denial page says why.
    effect(() => {
      const removed = this.state()?.kind === 'removed' || this.live.revoked();
      if (removed) {
        untracked(() => void this.leaveForAccessDenied());
      }
    });

    // Go live once the room has loaded; drop the connection when it is not showing a room.
    effect(() => {
      const current = this.state();
      const code = this.normalizedCode();
      untracked(() => {
        if (current?.kind === 'ready') {
          this.live.start(code, current.snapshot);
        } else if (current !== undefined) {
          this.live.stop();
        }
      });
    });
  }

  protected openSettings(): void {
    this.settingsOpen.set(true);
  }

  protected reload(): void {
    this.room.reload();
  }

  protected onJoined(): void {
    this.room.reload();
  }

  protected reconnect(): void {
    this.live.reconnect();
  }

  protected async copy(text: string, message: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.feedback.set(message);
    } catch {
      this.feedback.set('Copy is not available here. Select the text and copy it yourself.');
    }
  }

  protected inviteLink(code: string): string {
    return `${window.location.origin}/r/${code}`;
  }

  protected deckLabel(snapshot: RoomSnapshot): string {
    switch (snapshot.room.deckKind) {
      case 'Fibonacci':
        return 'Fibonacci';
      case 'TShirt':
        return 'T-shirt sizes';
      case 'Custom':
        return 'Custom';
    }
  }

  private async leaveForAccessDenied(): Promise<void> {
    this.live.stop();
    // Ask the server again so the header and the guards agree with it, then show the reason.
    await this.auth.load(true);
    await this.router.navigate(['/access-denied'], { queryParams: { reason: 'not-member' } });
  }

  private load(code: string): Observable<RoomState> {
    return this.api.getRoom(code).pipe(
      map((snapshot): RoomState => ({ kind: 'ready', snapshot })),
      catchError((error: ApiError) => of(toState(error))),
    );
  }
}
