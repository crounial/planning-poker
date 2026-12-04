import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList } from '@angular/cdk/drag-drop';
import {
  CdkFixedSizeVirtualScroll,
  CdkVirtualForOf,
  CdkVirtualScrollViewport,
} from '@angular/cdk/scrolling';
import {
  ChangeDetectionStrategy,
  Component,
  Injector,
  afterNextRender,
  afterRenderEffect,
  computed,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { Observable } from 'rxjs';
import { ApiError } from '../rooms/api-error';
import { RoomSnapshot, StoriesChangedEvent, StoryDraftRequest, StoryInfo } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';
import { STORY_TABS, StoryTab, moveWithin, storiesIn, tabCounts } from '../rooms/story-order';
import { StoryDialog } from '../story-dialog/story-dialog';

/** Every row has this height, which is what lets the list scroll virtually. Keep it in step with the CSS. */
export const STORY_ROW_HEIGHT = 56;
/** The list grows with its rows up to this many, then scrolls. */
const MAX_VISIBLE_ROWS = 7;

/**
 * The room's backlog. Everyone sees titles, status, and estimates, filtered by the Active, Completed, and All
 * tabs. Only the facilitator can add, edit, reorder (by dragging, or with the Move buttons or the arrow keys on
 * a row's handle), skip, or select the story the board is on. The list scrolls virtually, so a long backlog
 * only renders the rows in view.
 */
@Component({
  selector: 'app-story-list',
  imports: [
    CdkDrag,
    CdkDragHandle,
    CdkDropList,
    CdkFixedSizeVirtualScroll,
    CdkVirtualForOf,
    CdkVirtualScrollViewport,
    NgTemplateOutlet,
    StoryDialog,
  ],
  templateUrl: './story-list.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StoryList {
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);
  private readonly injector = inject(Injector);
  private readonly viewport = viewChild(CdkVirtualScrollViewport);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly rowHeight = STORY_ROW_HEIGHT;
  protected readonly tabs = STORY_TABS;
  protected readonly tab = signal<StoryTab>('active');
  protected readonly selectedId = signal<string | null>(null);
  protected readonly dialogOpen = signal(false);
  protected readonly editing = signal<StoryInfo | null>(null);
  protected readonly busy = signal(false);
  protected readonly problem = signal<string[]>([]);
  protected readonly announcement = signal('');
  /** The order just dragged, shown until the server's answer arrives so the row does not jump back. */
  private readonly pendingOrder = signal<string[] | null>(null);

  protected readonly facilitator = computed(() => this.snapshot().you.role === 'Facilitator');
  protected readonly closed = computed(() => this.snapshot().room.status === 'Closed');
  protected readonly canReorder = computed(
    () => this.facilitator() && !this.closed() && !this.busy(),
  );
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

  private readonly ordered = computed<StoryInfo[]>(() => {
    const stories = this.snapshot().stories;
    const pending = this.pendingOrder();
    if (pending === null) {
      return stories;
    }
    const byId = new Map(stories.map((story) => [story.id, story] as const));
    const sorted = pending.map((id) => byId.get(id)).filter((s): s is StoryInfo => s !== undefined);
    return sorted.length === stories.length ? sorted : stories;
  });
  protected readonly counts = computed(() =>
    tabCounts(this.ordered(), this.snapshot().currentStoryId),
  );
  protected readonly shown = computed(() =>
    storiesIn(this.ordered(), this.tab(), this.snapshot().currentStoryId),
  );
  protected readonly viewportHeight = computed(
    // Plus the two border pixels.
    () => Math.min(this.shown().length, MAX_VISIBLE_ROWS) * STORY_ROW_HEIGHT + 2,
  );
  /** The story the action buttons apply to: the one picked, else the one on the board, else the first. */
  protected readonly target = computed<StoryInfo | null>(() => {
    const shown = this.shown();
    const id = this.selectedId();
    return (
      shown.find((story) => story.id === id) ??
      shown.find((story) => story.id === this.snapshot().currentStoryId) ??
      shown[0] ??
      null
    );
  });
  protected readonly targetIndex = computed(() => {
    const target = this.target();
    return target === null ? -1 : this.shown().findIndex((story) => story.id === target.id);
  });

  constructor() {
    // The viewport measures itself on load and when the window resizes, but its height here follows its rows
    // (a story added, a tab changed), so it has to be told to measure again.
    afterRenderEffect(() => {
      this.viewportHeight();
      this.viewport()?.checkViewportSize();
    });
  }

  protected readonly trackId = (_: number, story: StoryInfo): string => story.id;

  protected setTab(tab: StoryTab, focus = false): void {
    this.tab.set(tab);
    if (focus) {
      queueMicrotask(() => document.getElementById(`story-tab-${tab}`)?.focus());
    }
  }

  protected tabKey(event: KeyboardEvent): void {
    const ids = this.tabs.map((entry) => entry.id);
    const at = ids.indexOf(this.tab());
    let next: number;
    switch (event.key) {
      case 'ArrowRight':
        next = (at + 1) % ids.length;
        break;
      case 'ArrowLeft':
        next = (at - 1 + ids.length) % ids.length;
        break;
      case 'Home':
        next = 0;
        break;
      case 'End':
        next = ids.length - 1;
        break;
      default:
        return;
    }
    event.preventDefault();
    this.setTab(ids[next]!, true);
  }

  protected pick(story: StoryInfo): void {
    this.selectedId.set(story.id);
  }

  protected openNew(): void {
    this.editing.set(null);
    this.problem.set([]);
    this.dialogOpen.set(true);
  }

  protected openEdit(story: StoryInfo): void {
    this.editing.set(story);
    this.problem.set([]);
    this.dialogOpen.set(true);
  }

  protected saveStory(draft: StoryDraftRequest): void {
    const story = this.editing();
    const code = this.snapshot().room.code;
    const request = story
      ? this.api.editStory(code, story.id, draft)
      : this.api.addStory(code, draft);
    void this.send(request).then((ok) => {
      if (ok) {
        this.dialogOpen.set(false);
      }
    });
  }

  protected select(storyId: string): void {
    void this.send(this.api.selectStory(this.snapshot().room.code, storyId));
  }

  protected skip(storyId: string): void {
    void this.send(this.api.skipStory(this.snapshot().room.code, storyId));
  }

  /** One step up or down among the stories this tab shows. */
  protected move(storyId: string, direction: -1 | 1): Promise<void> {
    const index = this.shown().findIndex((story) => story.id === storyId);
    return this.reorder(index, index + direction);
  }

  protected handleKey(event: KeyboardEvent, story: StoryInfo): void {
    if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
      event.preventDefault();
      this.selectedId.set(story.id);
      void this.move(story.id, event.key === 'ArrowUp' ? -1 : 1).then(() =>
        this.refocusHandle(story.id),
      );
    }
  }

  /** Moving a row re-inserts it in the page, which drops keyboard focus; put focus back on its handle. */
  private refocusHandle(storyId: string): void {
    afterNextRender(
      () =>
        requestAnimationFrame(() =>
          document
            .querySelector<HTMLElement>(`.story-handle[data-story-id="${CSS.escape(storyId)}"]`)
            ?.focus(),
        ),
      { injector: this.injector },
    );
  }

  protected dropped(event: CdkDragDrop<string>): void {
    // The drop indexes count only the rows that are rendered, a window onto the whole list, so use how far the
    // row moved (a difference, which the window does not change) from where the row really is.
    const movingId = event.item.data;
    const from = this.shown().findIndex((story) => story.id === movingId);
    this.selectedId.set(movingId);
    void this.reorder(from, from + (event.currentIndex - event.previousIndex));
  }

  private async reorder(from: number, to: number): Promise<void> {
    if (!this.canReorder()) {
      return;
    }
    const visible = this.shown();
    const order = moveWithin(
      this.ordered().map((story) => story.id),
      visible.map((story) => story.id),
      from,
      to,
    );
    const moved = visible[from];
    if (order === null || !moved) {
      return;
    }
    this.pendingOrder.set(order);
    this.announcement.set(`Moved ${moved.title} to position ${to + 1} of ${visible.length}.`);
    this.reveal(to);
    await this.send(this.api.reorderStories(this.snapshot().room.code, { storyIds: order }));
  }

  /** Scrolls just far enough to bring a row into view. */
  private reveal(index: number): void {
    const viewport = this.viewport();
    if (!viewport) {
      return;
    }
    const top = index * STORY_ROW_HEIGHT;
    const scrolled = viewport.measureScrollOffset('top');
    const size = viewport.getViewportSize();
    if (top < scrolled) {
      viewport.scrollToOffset(top);
    } else if (top + STORY_ROW_HEIGHT > scrolled + size && size > 0) {
      viewport.scrollToOffset(top + STORY_ROW_HEIGHT - size);
    }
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
          this.pendingOrder.set(null);
          this.busy.set(false);
          resolve(true);
        },
        error: (error: unknown) => {
          this.pendingOrder.set(null);
          this.problem.set(error instanceof ApiError ? error.lines : ['Something went wrong.']);
          this.busy.set(false);
          resolve(false);
        },
      });
    });
  }
}
