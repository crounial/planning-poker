import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, throwError } from 'rxjs';
import { ApiError, toApiError } from './api-error';
import {
  AddGitHubStoriesRequest,
  AddGitHubStoryRequest,
  BulkAddResponse,
  GitHubRepositoryChangedEvent,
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
  StoryBody,
  StoryDraftRequest,
  StoryPage,
  RoomClosedEvent,
  RoomHistory,
  TimerChangedEvent,
} from './models';

/**
 * Client for the rooms API. Requests are same-origin (`/api/...`): the dev server proxies them to the
 * API, so the HTTP-only GitHub session cookie is sent automatically (and Angular adds the XSRF header to every
 * unsafe call). Errors are mapped to `ApiError`.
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

  /**
   * Takes the facilitator role (no `participantId`, or your own), or hands it to another online player (the
   * current facilitator only). Answers with your fresh snapshot.
   */
  changeFacilitator(code: string, participantId?: string): Observable<RoomSnapshot> {
    const body = participantId === undefined ? {} : { participantId };
    return this.http
      .post<RoomSnapshot>(`/api/rooms/${encodeURIComponent(code)}/facilitator`, body)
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

  /** Wipes the hidden cards of the current round and restarts its clock. Facilitator only. */
  clearVotes(code: string): Observable<RoundReset> {
    return this.http
      .post<RoundReset>(`/api/rooms/${encodeURIComponent(code)}/clear-votes`, {})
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

  /** Adds a story from a GitHub issue or pull request link. The server reads the issue and answers with the new list. */
  addGitHubStory(code: string, link: string): Observable<StoriesChangedEvent> {
    const body: AddGitHubStoryRequest = { link };
    return this.http
      .post<StoriesChangedEvent>(`/api/rooms/${encodeURIComponent(code)}/stories/github`, body)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /**
   * Adds up to 50 GitHub links, one at a time in the order given. The room's list fills as each lands (the hub tells
   * everyone); the answer has one result per link, so a partial success is normal.
   */
  addGitHubStories(code: string, links: string[]): Observable<BulkAddResponse> {
    const body: AddGitHubStoriesRequest = { links };
    return this.http
      .post<BulkAddResponse>(`/api/rooms/${encodeURIComponent(code)}/stories/github`, body)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Sets (or, with an empty text, clears) the repository that `#123` means in this room. Facilitator only. */
  changeGitHubRepository(
    code: string,
    repository: string | null,
  ): Observable<GitHubRepositoryChangedEvent> {
    return this.http
      .put<GitHubRepositoryChangedEvent>(
        `/api/rooms/${encodeURIComponent(code)}/github-repository`,
        { repository },
      )
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** The stored description of a story made from an issue. The browser revalidates it with the ETag. */
  getStoryBody(code: string, storyId: string): Observable<StoryBody> {
    return this.http
      .get<StoryBody>(
        `/api/rooms/${encodeURIComponent(code)}/stories/${encodeURIComponent(storyId)}/body`,
      )
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Checks GitHub for changes to a story made from an issue. Facilitator only. */
  refreshStory(code: string, storyId: string): Observable<StoriesChangedEvent> {
    return this.http
      .post<StoriesChangedEvent>(
        `/api/rooms/${encodeURIComponent(code)}/stories/${encodeURIComponent(storyId)}/refresh`,
        {},
      )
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

  /** One page of a tab's stories (the Active tab is already in the snapshot). */
  getStories(
    code: string,
    tab: 'active' | 'completed' | 'all',
    offset: number,
    limit: number,
  ): Observable<StoryPage> {
    return this.http
      .get<StoryPage>(`/api/rooms/${encodeURIComponent(code)}/stories`, {
        params: { tab, offset, limit },
      })
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Deletes a story nobody has voted on. Facilitator only. */
  deleteStory(code: string, storyId: string): Observable<StoriesChangedEvent> {
    return this.http
      .delete<StoriesChangedEvent>(
        `/api/rooms/${encodeURIComponent(code)}/stories/${encodeURIComponent(storyId)}`,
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

  getHistory(code: string): Observable<RoomHistory> {
    return this.http
      .get<RoomHistory>(`/api/rooms/${encodeURIComponent(code)}/history`)
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }

  /** Downloads the session as CSV or JSON. Facilitator only. */
  exportRoom(code: string, format: 'csv' | 'json'): Observable<ExportedFile> {
    const extension = format;
    return this.http
      .get(`/api/rooms/${encodeURIComponent(code)}/export.${extension}`, {
        observe: 'response',
        responseType: 'blob',
      })
      .pipe(
        map((response) => toExportedFile(response, `planning-poker-${code}.${extension}`)),
        catchError((error: unknown) => throwError(() => toApiError(blobError(error)))),
      );
  }

  /** Closes the room. History and exports stay available. Facilitator only. */
  closeRoom(code: string): Observable<RoomClosedEvent> {
    return this.http
      .post<RoomClosedEvent>(`/api/rooms/${encodeURIComponent(code)}/close`, {})
      .pipe(catchError((error: unknown) => throwError(() => toApiError(error))));
  }
}

export interface ExportedFile {
  blob: Blob;
  fileName: string;
}

/** Picks a filename from Content-Disposition, or `fallback` when the header is missing. */
export function fileNameFromDisposition(header: string | null, fallback: string): string {
  if (!header) {
    return fallback;
  }

  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(header);
  if (encoded) {
    return decodeURIComponent(encoded[1].trim().replace(/^"|"$/g, ''));
  }

  const basic = /filename=(?:"([^"]+)"|([^;]+))/i.exec(header);
  if (basic) {
    return (basic[1] ?? basic[2]).trim();
  }

  return fallback;
}

function toExportedFile(response: HttpResponse<Blob>, fallback: string): ExportedFile {
  const blob = response.body;
  if (blob === null) {
    throw new ApiError(-1, 'The export was empty', 'The server sent no file.');
  }

  return {
    blob,
    fileName: fileNameFromDisposition(response.headers.get('Content-Disposition'), fallback),
  };
}

function blobError(error: unknown): unknown {
  if (error instanceof HttpErrorResponse && error.error instanceof Blob) {
    return new HttpErrorResponse({
      status: error.status,
      statusText: error.statusText,
      url: error.url ?? undefined,
      error: {
        title: error.status === 403 ? 'Only the facilitator can export' : 'The request failed',
      },
    });
  }

  return error;
}

/** Codes are shown upper-case without look-alike characters; accept any case and stray spaces. */
export function normalizeCode(input: string): string {
  return input.trim().toUpperCase();
}
