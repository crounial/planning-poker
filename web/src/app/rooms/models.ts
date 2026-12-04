// Shapes of the chunk 3 rooms API (see README "Rooms API"). Enum values are the API's strings.

export type DeckKind = 'Fibonacci' | 'TShirt' | 'Custom';
export type ParticipantRole = 'Facilitator' | 'Voter' | 'Observer';
/** Roles a person may pick when joining; only the room creator is the Facilitator. */
export type JoinRole = Exclude<ParticipantRole, 'Facilitator'>;
export type RoomStatus = 'Open' | 'Closed';
export type StoryStatus = 'Pending' | 'Voting' | 'Revealed' | 'Skipped';

export interface CreateRoomRequest {
  name: string;
  displayName: string;
  deckKind: DeckKind;
  customDeck?: string[];
  passphrase?: string;
}

export interface JoinRoomRequest {
  displayName: string;
  role: JoinRole;
  passphrase?: string;
}

/** Returned once on create/join. The token is also set as an HTTP-only cookie by the API. */
export interface ParticipantSession {
  code: string;
  participantId: string;
  displayName: string;
  role: ParticipantRole;
  token: string;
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
}

export interface YouInfo {
  participantId: string;
  displayName: string;
  role: ParticipantRole;
}

export interface ParticipantInfo {
  id: string;
  displayName: string;
  role: ParticipantRole;
  isConnected: boolean;
  joinedAt: string;
}

export interface StoryInfo {
  id: string;
  title: string;
  status: StoryStatus;
  sortOrder: number;
  currentRound: number;
}

export interface RoomSnapshot {
  room: RoomInfo;
  you: YouInfo;
  participants: ParticipantInfo[];
  stories: StoryInfo[];
}
