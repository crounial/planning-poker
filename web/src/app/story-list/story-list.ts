import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { ApiError } from '../rooms/api-error';
import { RoomSnapshot, StoriesChangedEvent, StoryInfo } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';

const maxTitleLength = 200;
const maxDescriptionLength = 4000;

/**
 * The room's backlog. Everyone sees titles, status, and estimates; only the facilitator can add,
 * edit, reorder, skip, or select the story the board is on.
 */
@Component({
  selector: 'app-story-list',
  imports: [FormsModule],
  templateUrl: './story-list.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StoryList {
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly facilitator = computed(() => this.snapshot().you.role === 'Facilitator');
  protected readonly closed = computed(() => this.snapshot().room.status === 'Closed');
  protected readonly midVote = computed(() => {
    const snapshot = this.snapshot();
    return snapshot.result === null && snapshot.participants.some((person) => person.hasVoted);
  });
  protected readonly selectBlockedReason = computed(() => {
    if (this.closed()) {
      return 'The room is closed.';
    }
    if (this.midVote()) {
      return 'Finish or skip the current story before estimating another.';
    }
    return null;
  });

  protected readonly addTitle = signal('');
  protected readonly addDescription = signal('');
  protected readonly editingId = signal<string | null>(null);
  protected readonly editTitle = signal('');
  protected readonly editDescription = signal('');
  protected readonly busy = signal(false);
  protected readonly problem = signal<string[]>([]);

  protected startEdit(story: StoryInfo): void {
    this.editingId.set(story.id);
    this.editTitle.set(story.title);
    this.editDescription.set(story.description ?? '');
    this.problem.set([]);
  }

  protected cancelEdit(): void {
    this.editingId.set(null);
  }

  protected add(): void {
    const title = this.addTitle().trim();
    const message = titleProblem(title);
    if (message) {
      this.problem.set([message]);
      return;
    }
    this.send(
      this.api.addStory(this.snapshot().room.code, {
        title,
        description: trimmedOrNull(this.addDescription()),
      }),
    ).then((ok) => {
      if (ok) {
        this.addTitle.set('');
        this.addDescription.set('');
      }
    });
  }

  protected saveEdit(storyId: string): void {
    const title = this.editTitle().trim();
    const message = titleProblem(title);
    if (message) {
      this.problem.set([message]);
      return;
    }
    this.send(
      this.api.editStory(this.snapshot().room.code, storyId, {
        title,
        description: trimmedOrNull(this.editDescription()),
      }),
    ).then((ok) => {
      if (ok) {
        this.editingId.set(null);
      }
    });
  }

  protected select(storyId: string): void {
    void this.send(this.api.selectStory(this.snapshot().room.code, storyId));
  }

  protected skip(storyId: string): void {
    void this.send(this.api.skipStory(this.snapshot().room.code, storyId));
  }

  protected move(storyId: string, direction: -1 | 1): void {
    const ids = this.snapshot().stories.map((story) => story.id);
    const index = ids.indexOf(storyId);
    const swap = index + direction;
    if (index < 0 || swap < 0 || swap >= ids.length) {
      return;
    }
    const next = [...ids];
    const moving = next[index]!;
    next[index] = next[swap]!;
    next[swap] = moving;
    void this.send(this.api.reorderStories(this.snapshot().room.code, { storyIds: next }));
  }

  private send(request: Observable<StoriesChangedEvent>): Promise<boolean> {
    if (this.busy() || this.closed()) {
      return Promise.resolve(false);
    }
    this.busy.set(true);
    this.problem.set([]);
    return new Promise((resolve) => {
      request.subscribe({
        next: (change) => {
          this.live.applyStoriesChanged(change);
          this.busy.set(false);
          resolve(true);
        },
        error: (error: unknown) => {
          this.problem.set(error instanceof ApiError ? error.messages : ['Something went wrong.']);
          this.busy.set(false);
          resolve(false);
        },
      });
    });
  }
}

function titleProblem(title: string): string | null {
  if (title.length === 0 || title.length > maxTitleLength) {
    return `Title is required and must be at most ${maxTitleLength} characters.`;
  }
  return null;
}

function trimmedOrNull(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length === 0 ? null : trimmed.slice(0, maxDescriptionLength);
}
