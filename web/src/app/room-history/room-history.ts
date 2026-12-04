import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ApiError } from '../rooms/api-error';
import { safeGitHubUrl } from '../rooms/github-link';
import { RoomSnapshot } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';

function historyKey(snapshot: RoomSnapshot): string {
  const stories = snapshot.stories
    .map(
      (story) => `${story.id}:${story.status}:${story.currentRound}:${story.finalEstimate ?? ''}`,
    )
    .join('|');
  return `${snapshot.room.status}:${snapshot.result?.round ?? ''}:${stories}`;
}

/**
 * Story-by-story results, including earlier re-vote rounds. Everyone in the room can read it,
 * including after the room is closed. Only the facilitator can export or close the room.
 */
@Component({
  selector: 'app-room-history',
  imports: [DatePipe],
  templateUrl: './room-history.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoomHistory {
  /** Only a github.com address is ever linked. */
  protected readonly githubUrl = safeGitHubUrl;
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly history = rxResource({
    // A string, not a new object, so change detection does not retrigger a load.
    params: () => `${this.snapshot().room.code}:${historyKey(this.snapshot())}`,
    stream: () => this.api.getHistory(this.snapshot().room.code),
  });

  protected readonly isFacilitator = computed(() => this.snapshot().you.role === 'Facilitator');
  protected readonly isOpen = computed(() => this.snapshot().room.status === 'Open');
  protected readonly loadError = computed(() => {
    const error = this.history.error();
    return error instanceof ApiError ? error.lines : error ? ['Could not load history.'] : [];
  });
  protected readonly busy = signal(false);
  protected readonly problem = signal<string[]>([]);

  protected export(format: 'csv' | 'json'): void {
    if (this.busy() || !this.isFacilitator()) {
      return;
    }
    this.busy.set(true);
    this.problem.set([]);
    this.api.exportRoom(this.snapshot().room.code, format).subscribe({
      next: (file) => {
        this.busy.set(false);
        saveFile(file.blob, file.fileName);
      },
      error: (error: ApiError) => this.fail(error),
    });
  }

  protected close(): void {
    if (this.busy() || !this.isFacilitator() || !this.isOpen()) {
      return;
    }
    this.busy.set(true);
    this.problem.set([]);
    this.api.closeRoom(this.snapshot().room.code).subscribe({
      next: (change) => {
        this.busy.set(false);
        this.live.applyRoomClosed(change);
      },
      error: (error: ApiError) => this.fail(error),
    });
  }

  private fail(error: ApiError): void {
    this.busy.set(false);
    this.problem.set(error.lines);
  }
}

/** Starts a same-tab download. Extracted so tests can assert the API call without clicking a real link. */
export function saveFile(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.rel = 'noopener';
  document.body.append(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}
