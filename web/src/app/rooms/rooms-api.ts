import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, throwError } from 'rxjs';
import { toApiError } from './api-error';
import {
  ChangeDeckRequest,
  CreateRoomRequest,
  DeckChangedEvent,
  JoinRoomRequest,
  ParticipantSession,
  ReorderStoriesRequest,
  RevealedResult,
  RoomSnapshot,
  RoundReset,
  StoriesChangedEvent,
  StoryDraftRequest,
  TimerChangedEvent,
} from './models';

/**
 * Client for the rooms API. Requests are same-origin (`/api/...`): the dev server proxies them to the
 * API, so the API's HTTP-only participant cookie is sent automatically. Errors are mapped to `ApiError`.
 */
@Injectable({ providedIn: 'root' })
export class RoomsApi {
  private readonly http = inject(HttpClient);

  createRoom(request: CreateRoomRequest): Observable<ParticipantSession> {
    return this.http
      .post<ParticipantSession>('/api/rooms', request)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  joinRoom(code: string, request: JoinRoomRequest): Observable<ParticipantSession> {
    return this.http
      .post<ParticipantSession>(`/api/rooms/${encodeURIComponent(code)}/join`, request)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  getRoom(code: string): Observable<RoomSnapshot> {
    return this.http
      .get<RoomSnapshot>(`/api/rooms/${encodeURIComponent(code)}`)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Casts (or replaces) your card for the current round. */
  castVote(code: string, card: string): Observable<void> {
    return this.http
      .post<void>(`/api/rooms/${encodeURIComponent(code)}/votes`, { card })
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Reveals the current round. Facilitator only. */
  reveal(code: string): Observable<RevealedResult> {
    return this.http
      .post<RevealedResult>(`/api/rooms/${encodeURIComponent(code)}/reveal`, {})
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Starts a new voting round on the same story. Facilitator only. */
  revote(code: string): Observable<RoundReset> {
    return this.http
      .post<RoundReset>(`/api/rooms/${encodeURIComponent(code)}/revote`, {})
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Changes the room's card deck. Facilitator only. */
  changeDeck(code: string, request: ChangeDeckRequest): Observable<DeckChangedEvent> {
    return this.http
      .put<DeckChangedEvent>(`/api/rooms/${encodeURIComponent(code)}/deck`, request)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  addStory(code: string, request: StoryDraftRequest): Observable<StoriesChangedEvent> {
    return this.http
      .post<StoriesChangedEvent>(`/api/rooms/${encodeURIComponent(code)}/stories`, request)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  editStory(
    code: string,
    storyId: string,
    request: StoryDraftRequest,
  ): Observable<StoriesChangedEvent> {
    return this.http
      .patch<StoriesChangedEvent>(
        `/api/rooms/${encodeURIComponent(code)}/stories/${encodeURIComponent(storyId)}`,
        request,
      )
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  reorderStories(code: string, request: ReorderStoriesRequest): Observable<StoriesChangedEvent> {
    return this.http
      .put<StoriesChangedEvent>(`/api/rooms/${encodeURIComponent(code)}/stories/order`, request)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  selectStory(code: string, storyId: string): Observable<StoriesChangedEvent> {
    return this.http
      .post<StoriesChangedEvent>(
        `/api/rooms/${encodeURIComponent(code)}/stories/${encodeURIComponent(storyId)}/select`,
        {},
      )
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  skipStory(code: string, storyId: string): Observable<StoriesChangedEvent> {
    return this.http
      .post<StoriesChangedEvent>(
        `/api/rooms/${encodeURIComponent(code)}/stories/${encodeURIComponent(storyId)}/skip`,
        {},
      )
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Starts or resumes the room countdown. Facilitator only. */
  startTimer(code: string, seconds?: number): Observable<TimerChangedEvent> {
    const body = seconds === undefined ? {} : { seconds };
    return this.http
      .post<TimerChangedEvent>(`/api/rooms/${encodeURIComponent(code)}/timer/start`, body)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Pauses a running countdown. Facilitator only. */
  pauseTimer(code: string): Observable<TimerChangedEvent> {
    return this.http
      .post<TimerChangedEvent>(`/api/rooms/${encodeURIComponent(code)}/timer/pause`, {})
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Stops the countdown and restores the room default. Facilitator only. */
  resetTimer(code: string): Observable<TimerChangedEvent> {
    return this.http
      .post<TimerChangedEvent>(`/api/rooms/${encodeURIComponent(code)}/timer/reset`, {})
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }
}

/** Codes are shown upper-case without look-alike characters; accept any case and stray spaces. */
export function normalizeCode(input: string): string {
  return input.trim().toUpperCase();
}
