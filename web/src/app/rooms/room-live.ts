import { Injectable, OnDestroy, inject, signal } from '@angular/core';
import { HUB_CONNECTION_FACTORY, HubConnectionLike } from './room-hub';
import { ParticipantInfo, RoomSnapshot } from './models';

/** Where the live connection stands. `idle` means nothing was started yet (or it was stopped on purpose). */
export type LiveStatus = 'idle' | 'connecting' | 'live' | 'reconnecting' | 'offline';

interface PresenceChange {
  participantId: string;
  isConnected: boolean;
  at: string;
}

function byJoinOrder(a: ParticipantInfo, b: ParticipantInfo): number {
  return a.joinedAt.localeCompare(b.joinedAt) || a.displayName.localeCompare(b.displayName);
}

/**
 * Keeps one room's state up to date from the server's hub events. Provide it per room page (it is not a
 * root service); it closes its connection when that page is destroyed.
 *
 * The page starts it with the snapshot it already loaded over REST, so there is something to show at once.
 * The server then pushes a fresh `snapshot` for this participant as soon as the connection opens (and again
 * after every automatic reconnect), and small `participantJoined` / `presenceChanged` events after that.
 */
@Injectable()
export class RoomLive implements OnDestroy {
  private readonly createConnection = inject(HUB_CONNECTION_FACTORY);
  private readonly state = signal<RoomSnapshot | null>(null);
  private readonly connectionStatus = signal<LiveStatus>('idle');
  private readonly note = signal('');

  private connection: HubConnectionLike | null = null;
  private code: string | null = null;

  /** The latest room state, or null before `start`. */
  readonly snapshot = this.state.asReadonly();
  readonly status = this.connectionStatus.asReadonly();
  /** A short sentence about the latest change ("Grace is online"), for a screen-reader live region. */
  readonly announcement = this.note.asReadonly();

  /** Connects for `code`, seeded with `initial`. Does nothing if that room is already connected. */
  start(code: string, initial: RoomSnapshot): void {
    if (this.connection && this.code === code) {
      return;
    }
    this.stop();
    this.code = code;
    this.state.set(initial);
    this.open(code);
  }

  /** Opens a fresh connection after the previous one gave up. */
  reconnect(): void {
    const code = this.code;
    if (code === null || this.connectionStatus() !== 'offline') {
      return;
    }
    this.connection = null;
    this.open(code);
  }

  stop(): void {
    const connection = this.connection;
    this.connection = null;
    this.code = null;
    this.state.set(null);
    this.connectionStatus.set('idle');
    this.note.set('');
    // Fire and forget: the page is going away, and the server cleans up when the connection drops anyway.
    connection?.stop().catch(() => undefined);
  }

  ngOnDestroy(): void {
    this.stop();
  }

  private open(code: string): void {
    const connection = this.createConnection(code);
    this.connection = connection;
    this.connectionStatus.set('connecting');

    // Ignore callbacks from a connection that was replaced or stopped in the meantime.
    const current = (): boolean => this.connection === connection;

    connection.on('snapshot', (...args) => {
      if (current()) {
        this.state.set(args[0] as RoomSnapshot);
      }
    });
    connection.on('participantJoined', (...args) => {
      if (current()) {
        this.applyJoined(args[0] as ParticipantInfo);
      }
    });
    connection.on('presenceChanged', (...args) => {
      if (current()) {
        this.applyPresence(args[0] as PresenceChange);
      }
    });
    connection.onreconnecting(() => {
      if (current()) {
        this.connectionStatus.set('reconnecting');
      }
    });
    connection.onreconnected(() => {
      if (current()) {
        this.connectionStatus.set('live');
      }
    });
    connection.onclose(() => {
      if (current()) {
        this.connectionStatus.set('offline');
      }
    });

    connection.start().then(
      () => {
        if (current() && this.connectionStatus() === 'connecting') {
          this.connectionStatus.set('live');
        }
      },
      () => {
        if (current()) {
          this.connectionStatus.set('offline');
        }
      },
    );
  }

  private applyJoined(person: ParticipantInfo): void {
    const snapshot = this.state();
    if (snapshot === null || snapshot.participants.some((p) => p.id === person.id)) {
      return;
    }
    this.state.set({
      ...snapshot,
      participants: [...snapshot.participants, person].sort(byJoinOrder),
    });
    this.note.set(`${person.displayName} joined`);
  }

  private applyPresence(change: PresenceChange): void {
    const snapshot = this.state();
    const person = snapshot?.participants.find((p) => p.id === change.participantId);
    if (snapshot === null || !person || person.isConnected === change.isConnected) {
      return;
    }
    this.state.set({
      ...snapshot,
      participants: snapshot.participants.map((p) =>
        p.id === change.participantId ? { ...p, isConnected: change.isConnected } : p,
      ),
    });
    this.note.set(`${person.displayName} is ${change.isConnected ? 'online' : 'offline'}`);
  }
}
