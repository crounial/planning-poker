import { HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../app/auth/auth.service';
import {
  ParticipantInfo,
  ParticipantSession,
  RoomSnapshot,
  StoryCounts,
  StoryInfo,
} from '../app/rooms/models';
import { HubConnectionFactory, HubConnectionLike } from '../app/rooms/room-hub';

/** The fields of a story typed in by hand that are not about voting. Spread into a story literal. */
export const MANUAL_STORY: Pick<
  StoryInfo,
  | 'source'
  | 'externalKey'
  | 'externalUrl'
  | 'issueState'
  | 'issueKind'
  | 'hasBody'
  | 'bodyVersion'
  | 'bodyTruncated'
  | 'fetchStatus'
  | 'fetchedAt'
> = {
  source: 'Manual',
  externalKey: null,
  externalUrl: null,
  issueState: null,
  issueKind: null,
  hasBody: false,
  bodyVersion: 0,
  bodyTruncated: false,
  fetchStatus: null,
  fetchedAt: null,
};

/** A story made from a GitHub issue, as the server describes it. */
export function githubStory(overrides: Partial<StoryInfo> = {}): StoryInfo {
  return {
    id: 's-gh',
    title: 'Fix the login page',
    description: null,
    status: 'Pending',
    sortOrder: 2,
    currentRound: 1,
    finalEstimate: null,
    voteCount: 0,
    roundStartedAt: null,
    ...MANUAL_STORY,
    source: 'GitHubIssue',
    externalKey: 'acme/app#12',
    externalUrl: 'https://github.com/acme/app/issues/12',
    issueState: 'Open',
    issueKind: 'Issue',
    hasBody: true,
    bodyVersion: 1,
    fetchStatus: 'Ok',
    fetchedAt: '2026-12-04T03:00:00+00:00',
    ...overrides,
  };
}

/** Types into a text/password input the way a user would, so Angular forms see it. */
export function typeInto(root: HTMLElement, selector: string, value: string): void {
  const input = root.querySelector<HTMLInputElement>(selector);
  if (!input) {
    throw new Error(`No input matches ${selector}`);
  }
  input.value = value;
  input.dispatchEvent(new Event('input', { bubbles: true }));
}

export function choose(root: HTMLElement, selector: string, value: string): void {
  const select = root.querySelector<HTMLSelectElement>(selector);
  if (!select) {
    throw new Error(`No select matches ${selector}`);
  }
  select.value = value;
  select.dispatchEvent(new Event('change', { bubbles: true }));
}

export function click(root: HTMLElement, selector: string): void {
  const element = root.querySelector<HTMLElement>(selector);
  if (!element) {
    throw new Error(`No element matches ${selector}`);
  }
  element.click();
}

export function submit(root: HTMLElement): void {
  const form = root.querySelector('form');
  if (!form) {
    throw new Error('No form found');
  }
  form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
}

export function text(fixture: ComponentFixture<unknown>): string {
  return (fixture.nativeElement as HTMLElement).textContent ?? '';
}

export const session: ParticipantSession = {
  code: 'ABC234',
  participantId: 'p-1',
  displayName: 'Ada',
  role: 'Facilitator',
};

export const snapshot: RoomSnapshot = {
  room: {
    code: 'ABC234',
    name: 'Sprint 42',
    deckKind: 'Custom',
    customDeck: ['S', 'M', 'L'],
    timerSecondsDefault: 0,
    status: 'Open',
    hasPassphrase: true,
    createdAt: '2026-12-04T03:00:00+00:00',
    closedAt: null,
    cards: ['S', 'M', 'L'],
  },
  you: {
    participantId: 'p-2',
    displayName: 'Grace',
    role: 'Voter',
    vote: null,
    login: 'grace',
    avatarUrl: null,
  },
  participants: [
    {
      id: 'p-1',
      displayName: 'Ada',
      role: 'Facilitator',
      isConnected: false,
      joinedAt: '2026-12-04T03:00:00+00:00',
      hasVoted: false,
      voteLatencySeconds: null,
      login: 'ada',
      avatarUrl: null,
    },
    {
      id: 'p-2',
      displayName: 'Grace',
      role: 'Voter',
      isConnected: false,
      joinedAt: '2026-12-04T03:01:00+00:00',
      hasVoted: false,
      voteLatencySeconds: null,
      login: 'grace',
      avatarUrl: null,
    },
  ],
  stories: [
    {
      id: 's-1',
      title: 'Story 1',
      description: null,
      status: 'Voting',
      sortOrder: 1,
      currentRound: 1,
      finalEstimate: null,
      voteCount: 0,
      roundStartedAt: null,
      ...MANUAL_STORY,
    },
  ],
  storyCounts: { active: 1, completed: 0, all: 1 },
  currentStoryId: 's-1',
  result: null,
  timer: {
    status: 'Idle',
    durationSeconds: 0,
    remainingSeconds: 0,
    endsAt: null,
    serverNow: '2026-12-04T03:00:00+00:00',
  },
  facilitatorActivity: [
    {
      kind: 'Created',
      at: '2026-12-04T03:00:00+00:00',
      fromParticipantId: null,
      fromName: null,
      toParticipantId: 'p-1',
      toName: 'Ada',
      byParticipantId: 'p-1',
      byName: 'Ada',
    },
  ],
  facilitatorRevision: 1,
};

/** Lets pending promise continuations and macrotasks run (a request's response, a resource reload). */
export function tick(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

/** Waits until the component has finished everything it started. Do not use while a resource is loading. */
export async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  await fixture.whenStable();
  await tick();
  await fixture.whenStable();
}

/** A stand-in for a SignalR connection: the test pushes server events with `emit` and drops the link with `lose`. */
export class FakeHub implements HubConnectionLike {
  readonly handlers = new Map<string, (...args: unknown[]) => void>();
  started = 0;
  stopped = 0;
  failStart = false;

  private reconnecting: ((error?: Error) => void) | null = null;
  private reconnected: ((connectionId?: string) => void) | null = null;
  private closed: ((error?: Error) => void) | null = null;

  on(methodName: string, handler: (...args: unknown[]) => void): void {
    // SignalR matches event names case-insensitively.
    this.handlers.set(methodName.toLowerCase(), handler);
  }

  onreconnecting(handler: (error?: Error) => void): void {
    this.reconnecting = handler;
  }

  onreconnected(handler: (connectionId?: string) => void): void {
    this.reconnected = handler;
  }

  onclose(handler: (error?: Error) => void): void {
    this.closed = handler;
  }

  start(): Promise<void> {
    this.started++;
    return this.failStart ? Promise.reject(new Error('refused')) : Promise.resolve();
  }

  stop(): Promise<void> {
    this.stopped++;
    return Promise.resolve();
  }

  /** Delivers a server push, for example `emit('snapshot', snapshot)`. */
  emit(eventName: string, ...args: unknown[]): void {
    const handler = this.handlers.get(eventName.toLowerCase());
    if (!handler) {
      throw new Error(`Nothing is listening for ${eventName}`);
    }
    handler(...args);
  }

  dropAndRetry(): void {
    this.reconnecting?.(new Error('lost'));
  }

  recover(): void {
    this.reconnected?.('new-connection');
  }

  giveUp(): void {
    this.closed?.(new Error('closed'));
  }
}

/** A hub factory that records what it was asked to connect to. */
export function fakeHubFactory(): {
  factory: HubConnectionFactory;
  created: { code: string; hub: FakeHub }[];
  last: () => FakeHub;
} {
  const created: { code: string; hub: FakeHub }[] = [];
  return {
    factory: (code) => {
      const hub = new FakeHub();
      created.push({ code, hub });
      return hub;
    },
    created,
    last: () => {
      const entry = created.at(-1);
      if (!entry) {
        throw new Error('No hub connection was created');
      }
      return entry.hub;
    },
  };
}

/** One participant for building snapshots in tests. */
export function person(
  id: string,
  displayName: string,
  isConnected: boolean,
  joinedAt = '2026-12-04T03:00:00+00:00',
): ParticipantInfo {
  return {
    id,
    displayName,
    role: 'Voter',
    isConnected,
    joinedAt,
    hasVoted: false,
    voteLatencySeconds: null,
    login: displayName.toLowerCase(),
    avatarUrl: null,
  };
}

/** Answers the app's first `/api/auth/me` as a signed-in member, so route guards let a test through. */
export async function signInForTest(): Promise<void> {
  const http = TestBed.inject(HttpTestingController);
  const pending = TestBed.inject(AuthService).load();
  http.expectOne('/api/auth/me').flush({
    enabled: true,
    organization: 'fake-org',
    signedIn: true,
    sessionEnded: false,
    account: {
      id: 'u-1',
      login: 'grace',
      name: 'Grace',
      displayName: 'Grace',
      avatarUrl: 'https://avatars.githubusercontent.com/u/1002?v=4',
    },
  });
  await pending;
}

/** Tab counts for a list of stories the way the server works them out (for building snapshots in tests). */
export function countsFor(
  stories: readonly StoryInfo[],
  currentStoryId: string | null,
): StoryCounts {
  const active = stories.filter(
    (story) =>
      story.id === currentStoryId || story.status === 'Pending' || story.status === 'Voting',
  ).length;
  return { active, completed: stories.length - active, all: stories.length };
}

/** A signed-in GitHub account as `/api/auth/me` returns it. Fake values only. */
export const ada = {
  id: 'u-1',
  login: 'ada',
  name: 'Ada Lovelace',
  displayName: 'Ada Lovelace',
  avatarUrl: 'https://avatars.githubusercontent.com/u/1001?v=4',
};
