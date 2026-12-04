import { Injectable, OnDestroy, inject, signal } from '@angular/core';
import { HUB_CONNECTION_FACTORY, HubConnectionLike } from './room-hub';
import {
  DeckChangedEvent,
  GitHubRepositoryChangedEvent,
  FacilitatorActivity,
  FacilitatorChangedEvent,
  ParticipantInfo,
  RevealedResult,
  RoomSnapshot,
  RoundReset,
  StoriesChangedEvent,
  RoomClosedEvent,
  TimerChangedEvent,
  TimerInfo,
  VoteCastEvent,
} from './models';

/** Where the live connection stands. `idle` means nothing was started yet (or it was stopped on purpose). */
export type LiveStatus = 'idle' | 'connecting' | 'live' | 'reconnecting' | 'offline';

interface PresenceChange {
  participantId: string;
  isConnected: boolean;
  at: string;
}

const ACTIVITY_LENGTH = 10;

/** One sentence for a facilitator change, from the point of view of `you`. */
export function describeFacilitatorChange(change: FacilitatorActivity, you: string): string {
  if (change.toParticipantId === you) {
    return change.kind === 'Assigned'
      ? `${change.byName} made you the facilitator`
      : 'You are now the facilitator';
  }
  if (change.kind === 'Assigned') {
    return `${change.byName} made ${change.toName} the facilitator`;
  }
  return `${change.toName} is now the facilitator`;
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
 * after every automatic reconnect), and small `participantJoined` / `presenceChanged` / `voteCast` / `revealed`
 * / `roundReset` / `deckChanged` / `gitHubRepositoryChanged` / `storiesChanged` / `timerChanged` / `timerExpired` / `roomClosed` events after that. `voteCast` carries who voted, never the card.
 */
@Injectable()
export class RoomLive implements OnDestroy {
  private readonly createConnection = inject(HUB_CONNECTION_FACTORY);
  private readonly state = signal<RoomSnapshot | null>(null);
  private readonly connectionStatus = signal<LiveStatus>('idle');
  private readonly note = signal('');
  private readonly revision = signal(0);
  private readonly accessRemoved = signal(false);

  private connection: HubConnectionLike | null = null;
  private code: string | null = null;

  /** The latest room state, or null before `start`. */
  readonly snapshot = this.state.asReadonly();
  readonly status = this.connectionStatus.asReadonly();
  /** A short sentence about the latest change ("Grace is online"), for a screen-reader live region. */
  readonly announcement = this.note.asReadonly();
  /**
   * Goes up each time a story-list change arrives, even one the Active list already shows. Finished stories are
   * not in the snapshot, so a view that pages them reloads when this changes.
   */
  readonly storiesRevision = this.revision.asReadonly();
  /** True once the server told us this account lost access to the room (for example it left the organization). */
  readonly revoked = this.accessRemoved.asReadonly();

  /** Connects for `code`, seeded with `initial`. Does nothing if that room is already connected. */
  start(code: string, initial: RoomSnapshot): void {
    if (this.connection && this.code === code) {
      return;
    }
    this.stop();
    this.code = code;
    this.accessRemoved.set(false);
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

  /** Remembers the card you just sent, so the table shows it before the next push. */
  recordMyVote(card: string): void {
    const snapshot = this.state();
    if (snapshot === null) {
      return;
    }
    const me = snapshot.you.participantId;
    const first = snapshot.participants.some((p) => p.id === me && !p.hasVoted);
    this.state.set({
      ...snapshot,
      you: { ...snapshot.you, vote: card },
      participants: snapshot.participants.map((p) => (p.id === me ? { ...p, hasVoted: true } : p)),
      // A first card for the round is one more card on the story; changing it is not.
      stories: first
        ? snapshot.stories.map((s) =>
            s.id === snapshot.currentStoryId ? { ...s, voteCount: s.voteCount + 1 } : s,
          )
        : snapshot.stories,
    });
  }

  /** Applies a revealed round (from the hub, or from the reveal call's own response). */
  applyRevealed(result: RevealedResult): void {
    const snapshot = this.state();
    if (
      snapshot === null ||
      (snapshot.result?.storyId === result.storyId && snapshot.result.round === result.round)
    ) {
      return;
    }
    this.state.set({
      ...snapshot,
      currentStoryId: result.storyId,
      result,
      stories: snapshot.stories.map((s) =>
        s.id === result.storyId
          ? { ...s, status: 'Revealed', finalEstimate: result.finalEstimate }
          : s,
      ),
      timer: idleTimer(snapshot.timer, snapshot.room.timerSecondsDefault),
    });
    this.note.set('The cards were revealed');
  }

  /** Starts a fresh round on the same story (from the hub, or from the re-vote call's own response). */
  applyRoundReset(reset: RoundReset): void {
    const snapshot = this.state();
    // A clear keeps the round number, so the round's start time is what tells a new reset from one already applied.
    const already = snapshot?.stories.some(
      (s) =>
        s.id === reset.storyId &&
        s.currentRound === reset.round &&
        s.status === 'Voting' &&
        ((reset.roundStartedAt ?? null) === null || s.roundStartedAt === reset.roundStartedAt),
    );
    if (snapshot === null || (snapshot.result === null && already)) {
      return;
    }
    // Clearing in place removes this round's cards; a re-vote opens an empty round and keeps the old ones.
    const cleared = snapshot.participants.filter((p) => p.hasVoted).length;
    this.state.set({
      ...snapshot,
      currentStoryId: reset.storyId,
      result: null,
      you: { ...snapshot.you, vote: null },
      participants: snapshot.participants.map((p) => ({
        ...p,
        hasVoted: false,
        voteLatencySeconds: null,
      })),
      stories: snapshot.stories.map((s) =>
        s.id === reset.storyId
          ? {
              ...s,
              status: 'Voting',
              finalEstimate: null,
              roundStartedAt: reset.roundStartedAt ?? null,
              voteCount:
                s.currentRound === reset.round && s.status === 'Voting'
                  ? Math.max(0, s.voteCount - cleared)
                  : s.voteCount,
              currentRound: reset.round,
            }
          : s,
      ),
      timer: idleTimer(snapshot.timer, snapshot.room.timerSecondsDefault),
    });
    this.note.set('A new voting round has started');
  }

  /** Applies a backlog or current-story change from the hub or from a story-list call's own response. */
  applyStoriesChanged(change: StoriesChangedEvent): void {
    const snapshot = this.state();
    if (snapshot === null) {
      return;
    }
    this.revision.update((value) => value + 1);
    if (storiesUnchanged(snapshot, change)) {
      return;
    }

    const currentChanged = snapshot.currentStoryId !== change.currentStoryId;
    const resultChanged = resultKey(snapshot.result) !== resultKey(change.result);
    let you = snapshot.you;
    let participants = snapshot.participants;
    if (currentChanged || resultChanged) {
      if (change.result) {
        const voters = new Set(change.result.votes.map((vote) => vote.participantId));
        const mine = change.result.votes.find(
          (vote) => vote.participantId === snapshot.you.participantId,
        );
        you = { ...you, vote: mine?.card ?? null };
        participants = participants.map((person) => ({
          ...person,
          hasVoted: voters.has(person.id),
        }));
      } else {
        you = { ...you, vote: null };
        participants = participants.map((person) => ({
          ...person,
          hasVoted: false,
          voteLatencySeconds: null,
        }));
      }
    }

    this.state.set({
      ...snapshot,
      stories: change.stories,
      storyCounts: change.storyCounts,
      currentStoryId: change.currentStoryId,
      result: change.result,
      you,
      participants,
      timer: currentChanged
        ? idleTimer(snapshot.timer, snapshot.room.timerSecondsDefault)
        : snapshot.timer,
    });
    this.note.set('The story list was updated');
  }

  /** Applies a countdown change from the hub or from a timer call's own response. */
  applyTimerChanged(change: TimerChangedEvent, expired = false): void {
    const snapshot = this.state();
    if (snapshot === null || timerUnchanged(snapshot.timer, change.timer)) {
      return;
    }

    this.state.set({ ...snapshot, timer: change.timer });
    this.note.set(
      expired || change.timer.status === 'Expired' ? 'Time is up' : timerNote(change.timer.status),
    );
  }

  /**
   * Applies a facilitator change (from the hub): the old facilitator becomes a voter, the new one the facilitator,
   * and the activity list gets the new line. A change that was already applied (older revision) is ignored.
   */
  applyFacilitatorChanged(event: FacilitatorChangedEvent): void {
    const snapshot = this.state();
    if (snapshot === null || event.revision <= snapshot.facilitatorRevision) {
      return;
    }
    const { change } = event;
    const mine = snapshot.you.participantId;
    this.state.set({
      ...snapshot,
      you:
        mine === change.toParticipantId
          ? { ...snapshot.you, role: 'Facilitator' }
          : snapshot.you.role === 'Facilitator'
            ? { ...snapshot.you, role: 'Voter' }
            : snapshot.you,
      participants: snapshot.participants.map((person) =>
        person.id === change.toParticipantId
          ? { ...person, role: 'Facilitator' }
          : person.role === 'Facilitator'
            ? { ...person, role: 'Voter' }
            : person,
      ),
      facilitatorActivity: [change, ...snapshot.facilitatorActivity].slice(0, ACTIVITY_LENGTH),
      facilitatorRevision: event.revision,
    });
    this.note.set(describeFacilitatorChange(change, mine));
  }

  /** Replaces the state with a fresh snapshot of this participant (the answer of a facilitator change). */
  applySnapshot(fresh: RoomSnapshot): void {
    const snapshot = this.state();
    if (
      snapshot === null ||
      fresh.room.code !== snapshot.room.code ||
      fresh.facilitatorRevision < snapshot.facilitatorRevision
    ) {
      return;
    }
    this.state.set(fresh);
    if (fresh.facilitatorRevision > snapshot.facilitatorRevision) {
      const latest = fresh.facilitatorActivity[0];
      if (latest) {
        this.note.set(describeFacilitatorChange(latest, fresh.you.participantId));
      }
    }
  }

  /** Marks the room closed (from the hub or from the close call's own response). */
  applyRoomClosed(change: RoomClosedEvent): void {
    const snapshot = this.state();
    if (snapshot === null || snapshot.room.status === 'Closed') {
      return;
    }

    this.state.set({
      ...snapshot,
      room: { ...snapshot.room, status: 'Closed', closedAt: change.closedAt },
    });
    this.note.set('The room was closed');
  }

  /** Applies a new default repository from the hub or from the change call's own response. */
  applyGitHubRepositoryChanged(change: GitHubRepositoryChangedEvent): void {
    const snapshot = this.state();
    if (
      snapshot === null ||
      (snapshot.room.defaultGitHubRepository ?? null) === change.repository
    ) {
      return;
    }
    this.state.set({
      ...snapshot,
      room: { ...snapshot.room, defaultGitHubRepository: change.repository },
    });
  }

  /** Applies a deck change from the hub or from the change-deck call's own response. */
  applyDeckChanged(change: DeckChangedEvent): void {
    const snapshot = this.state();
    if (
      snapshot === null ||
      (snapshot.room.deckKind === change.deckKind && arraysEqual(snapshot.room.cards, change.cards))
    ) {
      return;
    }
    this.state.set({
      ...snapshot,
      room: {
        ...snapshot.room,
        deckKind: change.deckKind,
        customDeck: change.customDeck,
        cards: change.cards,
      },
    });
    this.note.set('The facilitator changed the deck');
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
    connection.on('voteCast', (...args) => {
      if (current()) {
        this.applyVoteCast(args[0] as VoteCastEvent);
      }
    });
    connection.on('revealed', (...args) => {
      if (current()) {
        this.applyRevealed(args[0] as RevealedResult);
      }
    });
    connection.on('roundReset', (...args) => {
      if (current()) {
        this.applyRoundReset(args[0] as RoundReset);
      }
    });
    connection.on('deckChanged', (...args) => {
      if (current()) {
        this.applyDeckChanged(args[0] as DeckChangedEvent);
      }
    });
    connection.on('gitHubRepositoryChanged', (...args) => {
      if (current() && typeof args[0] === 'object' && args[0] !== null) {
        this.applyGitHubRepositoryChanged(args[0] as GitHubRepositoryChangedEvent);
      }
    });
    connection.on('storiesChanged', (...args) => {
      if (current()) {
        this.applyStoriesChanged(args[0] as StoriesChangedEvent);
      }
    });
    connection.on('timerChanged', (...args) => {
      if (typeof args[0] === 'object' && args[0] !== null) {
        this.applyTimerChanged(args[0] as TimerChangedEvent);
      }
    });
    connection.on('timerExpired', (...args) => {
      if (typeof args[0] === 'object' && args[0] !== null) {
        this.applyTimerChanged(args[0] as TimerChangedEvent, true);
      }
    });
    connection.on('facilitatorChanged', (...args) => {
      if (typeof args[0] === 'object' && args[0] !== null) {
        this.applyFacilitatorChanged(args[0] as FacilitatorChangedEvent);
      }
    });
    connection.on('accessRevoked', () => {
      if (current()) {
        this.accessRemoved.set(true);
        this.connectionStatus.set('offline');
        this.connection = null;
        connection.stop().catch(() => undefined);
      }
    });
    connection.on('roomClosed', (...args) => {
      if (typeof args[0] === 'object' && args[0] !== null) {
        this.applyRoomClosed(args[0] as RoomClosedEvent);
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

  private applyVoteCast(event: VoteCastEvent): void {
    const snapshot = this.state();
    const person = snapshot?.participants.find((p) => p.id === event.participantId);
    if (snapshot === null || !person || event.storyId !== snapshot.currentStoryId) {
      return;
    }
    if (snapshot.result !== null) {
      return;
    }
    if (person.hasVoted) {
      // Already counted (their own card is recorded on send); a changed card only moves their time.
      const latency = event.voteLatencySeconds ?? null;
      if (latency !== person.voteLatencySeconds) {
        this.state.set({
          ...snapshot,
          participants: snapshot.participants.map((p) =>
            p.id === event.participantId ? { ...p, voteLatencySeconds: latency } : p,
          ),
        });
      }
      return;
    }
    this.state.set({
      ...snapshot,
      participants: snapshot.participants.map((p) =>
        p.id === event.participantId
          ? { ...p, hasVoted: true, voteLatencySeconds: event.voteLatencySeconds ?? null }
          : p,
      ),
      stories: snapshot.stories.map((s) =>
        s.id === event.storyId ? { ...s, voteCount: s.voteCount + 1 } : s,
      ),
    });
    this.note.set(`${person.displayName} voted`);
  }
}

function arraysEqual(a: readonly string[], b: readonly string[]): boolean {
  return a.length === b.length && a.every((value, i) => value === b[i]);
}

function resultKey(result: RevealedResult | null): string {
  return result === null ? '' : `${result.storyId}:${result.round}`;
}

function storiesUnchanged(snapshot: RoomSnapshot, change: StoriesChangedEvent): boolean {
  if (
    snapshot.currentStoryId !== change.currentStoryId ||
    resultKey(snapshot.result) !== resultKey(change.result) ||
    snapshot.stories.length !== change.stories.length ||
    snapshot.storyCounts.active !== change.storyCounts.active ||
    snapshot.storyCounts.completed !== change.storyCounts.completed ||
    snapshot.storyCounts.all !== change.storyCounts.all
  ) {
    return false;
  }

  return snapshot.stories.every((story, index) => {
    const next = change.stories[index];
    return (
      story.id === next.id &&
      story.title === next.title &&
      story.description === next.description &&
      story.status === next.status &&
      story.sortOrder === next.sortOrder &&
      story.currentRound === next.currentRound &&
      story.finalEstimate === next.finalEstimate &&
      story.voteCount === next.voteCount &&
      story.roundStartedAt === next.roundStartedAt &&
      story.source === next.source &&
      story.externalKey === next.externalKey &&
      story.externalUrl === next.externalUrl &&
      story.issueState === next.issueState &&
      story.issueKind === next.issueKind &&
      story.hasBody === next.hasBody &&
      story.bodyVersion === next.bodyVersion &&
      story.bodyTruncated === next.bodyTruncated &&
      story.fetchStatus === next.fetchStatus &&
      story.fetchedAt === next.fetchedAt
    );
  });
}

function timerUnchanged(current: TimerInfo, next: TimerInfo): boolean {
  return (
    current.status === next.status &&
    current.durationSeconds === next.durationSeconds &&
    current.remainingSeconds === next.remainingSeconds &&
    current.endsAt === next.endsAt
  );
}

function timerNote(status: TimerInfo['status']): string {
  switch (status) {
    case 'Running':
      return 'The timer is running';
    case 'Paused':
      return 'The timer was paused';
    case 'Expired':
      return 'Time is up';
    default:
      return 'The timer was reset';
  }
}

function idleTimer(timer: TimerInfo, defaultSeconds: number): TimerInfo {
  if (timer.status === 'Idle') {
    return timer;
  }

  return {
    status: 'Idle',
    durationSeconds: defaultSeconds,
    remainingSeconds: defaultSeconds,
    endsAt: null,
    serverNow: timer.serverNow,
  };
}
