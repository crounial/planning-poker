// Shapes of the rooms and voting API (see README "Rooms API" and "Voting API"). Enum values are the API's strings.

export type DeckKind = 'Fibonacci' | 'TShirt' | 'Custom';
export type ParticipantRole = 'Facilitator' | 'Voter' | 'Observer';
/** Roles a person may pick when joining; only the room creator is the Facilitator. */
export type JoinRole = Exclude<ParticipantRole, 'Facilitator'>;
export type RoomStatus = 'Open' | 'Closed';
export type StoryStatus = 'Pending' | 'Voting' | 'Revealed' | 'Skipped';
export type TimerStatus = 'Idle' | 'Running' | 'Paused' | 'Expired';

/** Problem types the API uses for the cases the UI treats specially. */
export const SIGN_IN_REQUIRED = 'urn:planning-poker:sign-in-required';
export const ROOM_ARCHIVED = 'urn:planning-poker:room-archived';

export interface CreateRoomRequest {
  name: string;
  deckKind: DeckKind;
  customDeck?: string[];
  passphrase?: string;
}

/** Who you are comes from the GitHub sign-in, so joining sends only the role and, if the room has one, the passphrase. */
export interface JoinRoomRequest {
  role: JoinRole;
  passphrase?: string;
}

/** Returned when a room is created (201), joined (201) or rejoined (200). There is no token: the sign-in session is the identity. */
export interface ParticipantSession {
  code: string;
  participantId: string;
  displayName: string;
  role: ParticipantRole;
}

export interface RoomInfo {
  code: string;
  name: string;
  deckKind: DeckKind;
  customDeck: string[] | null;
  timerSecondsDefault: number;
  status: RoomStatus;
  hasPassphrase: boolean;
  createdAt: string;
  closedAt: string | null;
  /** Labels of this room's cards, in display order. */
  cards: string[];
  /** The `owner/repo` that `#123` means when adding GitHub stories, or null (or missing) when none is set. */
  defaultGitHubRepository?: string | null;
}

export interface YouInfo {
  participantId: string;
  displayName: string;
  role: ParticipantRole;
  /** Your own card for the current round, or null. Nobody else's card is ever sent before the reveal. */
  vote: string | null;
  login: string | null;
  avatarUrl: string | null;
}

export interface ParticipantInfo {
  id: string;
  displayName: string;
  role: ParticipantRole;
  isConnected: boolean;
  joinedAt: string;
  /** Whether they have a card in for the current round (never which card). */
  hasVoted: boolean;
  /** Whole seconds from the round opening to their current card; null when unknown or not voted. */
  voteLatencySeconds: number | null;
  /** GitHub login: tells two people with the same display name apart. Null for someone from before sign-in. */
  login: string | null;
  avatarUrl: string | null;
}

export type FacilitatorChangeKind = 'Created' | 'Assigned' | 'TookOver';

/** One line of the room's facilitator history. */
export interface FacilitatorActivity {
  kind: FacilitatorChangeKind;
  at: string;
  fromParticipantId: string | null;
  fromName: string | null;
  toParticipantId: string;
  toName: string;
  byParticipantId: string;
  byName: string;
}

/** Pushed when the facilitator role moves. `revision` counts the changes of the room (the first facilitator is 1). */
export interface FacilitatorChangedEvent {
  revision: number;
  change: FacilitatorActivity;
}

export interface StoryInfo {
  id: string;
  title: string;
  description: string | null;
  status: StoryStatus;
  sortOrder: number;
  currentRound: number;
  finalEstimate: string | null;
  /** Cards cast on this story in every round. A story with none can be deleted. */
  voteCount: number;
  /** When the current round opened, for a story being voted on; otherwise null. */
  roundStartedAt: string | null;
  /** Typed in by hand (`Manual`) or made from a GitHub issue or pull request link. */
  source: StorySource;
  /** For a GitHub story, `owner/repo#123`. */
  externalKey: string | null;
  /** For a GitHub story, GitHub's own address of it. Only ever linked when it starts with https://github.com/. */
  externalUrl: string | null;
  issueState: IssueState | null;
  issueKind: IssueKind | null;
  /** True when a description from GitHub is stored. The body itself is never in a snapshot or an event. */
  hasBody: boolean;
  /** Changes whenever the stored body does, so a client knows to load it again. */
  bodyVersion: number;
  bodyTruncated: boolean;
  /** As of the last fetch: fine, no longer visible to the app, deleted, or failing. */
  fetchStatus: GitHubFetchStatus | null;
  /** When the stored copy was last checked against GitHub. */
  fetchedAt: string | null;
}

export type StorySource = 'Manual' | 'GitHubIssue';
export type IssueState = 'Open' | 'Closed';
export type IssueKind = 'Issue' | 'PullRequest';
export type GitHubFetchStatus = 'Ok' | 'NotFound' | 'Gone' | 'Error';

/** How many stories each tab of the stories panel holds. */
export interface StoryCounts {
  active: number;
  completed: number;
  all: number;
}

/** One page of a tab's stories from `GET /api/rooms/{code}/stories`. */
export interface StoryPage {
  items: StoryInfo[];
  total: number;
  offset: number;
  limit: number;
  counts: StoryCounts;
}

export interface StoryDraftRequest {
  title: string;
  description?: string | null;
}

/**
 * `GET /api/rooms/{code}/stories/{id}/body`: the description of a GitHub story, already sanitized by the server
 * (empty when there is none). Never part of a snapshot or an event.
 */
export interface StoryBody {
  storyId: string;
  bodyVersion: number;
  html: string;
  truncated: boolean;
}

/** Body of `POST /api/rooms/{code}/stories/github` for one link. */
export interface AddGitHubStoryRequest {
  link: string;
}

/** Body of the same call for a bulk add: up to 50 links, added one at a time in this order. */
export interface AddGitHubStoriesRequest {
  links: string[];
}

export type BulkLinkStatus =
  'Added' | 'Duplicate' | 'Invalid' | 'NotFound' | 'Gone' | 'RateLimited' | 'Error';

/** How one link of a bulk add ended. */
export interface BulkLinkResult {
  input: string;
  status: BulkLinkStatus;
  message?: string | null;
  /** The new story (Added) or the story it already is (Duplicate). */
  storyId?: string | null;
  /** For a duplicate: its place in the room (1 is first). */
  position?: number | null;
  /** For Added: `owner/repo#123`. */
  key?: string | null;
  title?: string | null;
  /** For RateLimited: seconds to wait. */
  retryAfterSeconds?: number | null;
}

export interface BulkAddResponse {
  results: BulkLinkResult[];
  added: number;
  change: StoriesChangedEvent | null;
}

export interface GitHubRepositoryChangedEvent {
  repository: string | null;
}

export interface ReorderStoriesRequest {
  storyIds: string[];
}

export interface RoomSnapshot {
  room: RoomInfo;
  you: YouInfo;
  participants: ParticipantInfo[];
  /** The Active tab: stories still to do plus the one on the board. Finished ones are paged. */
  stories: StoryInfo[];
  storyCounts: StoryCounts;
  /** The story being estimated, or null. */
  currentStoryId: string | null;
  /** Present once the current story is revealed. */
  result: RevealedResult | null;
  /** The room countdown, as of serverNow. */
  timer: TimerInfo;
  /** The latest facilitator changes, newest first. */
  facilitatorActivity: FacilitatorActivity[];
  /** How many facilitator changes the room has had. */
  facilitatorRevision: number;
}

export interface TimerInfo {
  status: TimerStatus;
  durationSeconds: number;
  remainingSeconds: number;
  endsAt: string | null;
  serverNow: string;
}

export interface StartTimerRequest {
  seconds?: number;
}

export interface TimerChangedEvent {
  timer: TimerInfo;
}

export type Consensus = 'None' | 'Full' | 'Near';

export interface CardCount {
  card: string;
  count: number;
}

export interface VoteStats {
  count: number;
  /** Votes per card in deck order; cards nobody chose are left out. */
  distribution: CardCount[];
  numericCount: number;
  /** Null when no vote was a number (for example a T-shirt deck). */
  average: number | null;
  median: number | null;
  consensus: Consensus;
  consensusCard: string | null;
  nearCards: string[];
}

export interface RevealedVote {
  participantId: string;
  displayName: string;
  card: string;
}

export interface RevealedResult {
  storyId: string;
  round: number;
  votes: RevealedVote[];
  stats: VoteStats;
  finalEstimate: string | null;
}

/** Pushed when someone votes: who, never which card. */

/** Pushed (and returned) when the backlog or the current story changes. */
export interface StoriesChangedEvent {
  stories: StoryInfo[];
  storyCounts: StoryCounts;
  currentStoryId: string | null;
  result: RevealedResult | null;
}

export interface VoteCastEvent {
  participantId: string;
  storyId: string;
  round: number;
  /** Seconds from the round opening to this card; null when unknown. */
  voteLatencySeconds: number | null;
}

/**
 * Pushed (and returned) when the facilitator starts a new round (Re-vote) or wipes the hidden cards in place
 * (Clear votes: same round number). Either way every card is gone and the round's clock restarts.
 */
export interface RoundReset {
  storyId: string;
  round: number;
  roundStartedAt: string | null;
}

/** Pushed (and returned) when the facilitator changes the room's deck. */
export interface DeckChangedEvent {
  deckKind: DeckKind;
  customDeck: string[] | null;
  cards: string[];
}

export interface ChangeDeckRequest {
  deckKind: DeckKind;
  customDeck?: string[];
}

export interface RoomClosedEvent {
  closedAt: string;
}

export interface RoomHistory {
  room: HistoryRoomInfo;
  stories: HistoryStory[];
  facilitatorChanges: FacilitatorActivity[];
}

export interface HistoryRoomInfo {
  code: string;
  name: string;
  deckKind: DeckKind;
  customDeck: string[] | null;
  cards: string[];
  status: RoomStatus;
  createdAt: string;
  closedAt: string | null;
}

export interface HistoryStory {
  id: string;
  title: string;
  description: string | null;
  status: StoryStatus;
  sortOrder: number;
  currentRound: number;
  finalEstimate: string | null;
  createdAt: string;
  estimatedAt: string | null;
  rounds: HistoryRound[];
  /** For a GitHub story: `owner/repo#123`. */
  externalKey?: string | null;
  /** For a GitHub story: the issue's github.com address. */
  externalUrl?: string | null;
}

export interface HistoryRound {
  round: number;
  revealed: boolean;
  revealedAt: string | null;
  finalEstimate: string | null;
  stats: VoteStats | null;
  votes: HistoryVote[];
}

export interface HistoryVote {
  participantId: string;
  displayName: string;
  role: ParticipantRole;
  /** Null until this round has been revealed. */
  card: string | null;
  submittedAt: string;
  login: string | null;
}
