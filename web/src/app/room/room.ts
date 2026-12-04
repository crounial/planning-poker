import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Observable, catchError, map, of } from 'rxjs';
import { JoinForm } from '../join-form/join-form';
import { ApiError } from '../rooms/api-error';
import { RoomSnapshot } from '../rooms/models';
import { RoomsApi, normalizeCode } from '../rooms/rooms-api';
import { SessionStore } from '../rooms/session-store';

type RoomState =
  | { kind: 'ready'; snapshot: RoomSnapshot }
  | { kind: 'needs-join' }
  | { kind: 'not-found' }
  | { kind: 'failed'; error: ApiError };

function toState(error: ApiError): RoomState {
  switch (error.status) {
    case 401:
      return { kind: 'needs-join' };
    case 404:
      return { kind: 'not-found' };
    default:
      return { kind: 'failed', error };
  }
}

@Component({
  selector: 'app-room',
  imports: [JoinForm, RouterLink],
  templateUrl: './room.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoomPage {
  private readonly api = inject(RoomsApi);
  private readonly sessionStore = inject(SessionStore);

  /** Bound from the `/r/:code` route parameter. */
  readonly code = input.required<string>();

  protected readonly normalizedCode = computed(() => normalizeCode(this.code()));

  private readonly room = rxResource<RoomState, string>({
    params: () => this.normalizedCode(),
    stream: ({ params }) => this.load(params),
  });

  /** Undefined while the first load is in flight. */
  protected readonly state = computed<RoomState | undefined>(() => this.room.value());

  protected readonly issued = computed(() => {
    const session = this.sessionStore.latest();
    return session !== null && session.code === this.normalizedCode() ? session : null;
  });

  protected readonly feedback = signal<string | null>(null);

  protected reload(): void {
    this.room.reload();
  }

  protected onJoined(): void {
    this.room.reload();
  }

  protected dismissToken(): void {
    this.sessionStore.dismiss();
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

  private load(code: string): Observable<RoomState> {
    return this.api.getRoom(code).pipe(
      map((snapshot): RoomState => ({ kind: 'ready', snapshot })),
      catchError((error: ApiError) => of(toState(error))),
    );
  }
}
