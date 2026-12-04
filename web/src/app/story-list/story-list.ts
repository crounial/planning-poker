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
  effect,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { Observable, firstValueFrom } from 'rxjs';
import { ApiError } from '../rooms/api-error';
import { safeGitHubUrl } from '../rooms/github-link';
import {
  BulkLinkResult,
  RoomSnapshot,
  StoriesChangedEvent,
  StoryDraftRequest,
  StoryInfo,
} from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';
import { STORY_TABS, StoryTab, moveIds } from '../rooms/story-order';
import { BulkView, DuplicateStory, StoryDialog, isRetryable } from '../story-dialog/story-dialog';

/** Every row has this height, which is what lets the list scroll virtually. Keep it in step with the CSS. */
export const STORY_ROW_HEIGHT = 56;
/** The list grows with its rows up to this many, then scrolls. */
const MAX_VISIBLE_ROWS = 7;
/** Completed and All load this many stories at a time. */
export const STORY_PAGE_SIZE = 50;
/** Load the next page when the last rendered row is this close to the end of what is loaded. */
const LOAD_AHEAD_ROWS = 5;

/**
 * The room's backlog. Everyone sees titles, status, and estimates, filtered by the Active, Completed, and All
 * tabs. Active comes with the room; Completed and All load a page at a time from the server (and the next page
 * as you scroll), with the tab counts coming from the server. Only the facilitator can add, edit, reorder (by
 * dragging, or with the Move buttons or the arrow keys on a row's handle), skip, delete (a story with no votes),
 * or select the story the board is on. The list scrolls virtually, so a long backlog only renders the rows in view.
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
  /** The story waiting for "Delete" to be confirmed, or null. */
  protected readonly confirmingDelete = signal<string | null>(null);
  /** Completed and All: the stories loaded so far, and how many the tab holds in all. */
  protected readonly pageItems = signal<StoryInfo[]>([]);
  protected readonly pageTotal = signal(0);
  protected readonly loadingPage = signal(false);
  protected readonly pageProblem = signal<string[]>([]);
  protected readonly problem = signal<string[]>([]);
  /** Set when the link just added is already a story of this room. */
  protected readonly duplicate = signal<DuplicateStory | null>(null);
  protected readonly announcement = signal('');
  /** A bulk add: how many stories the room had when it started, how many links went out, and the results so far. */
  private readonly bulkStart = signal<{ all: number; total: number } | null>(null);
  private readonly bulkResults = signal<readonly BulkLinkResult[] | null>(null);
  protected readonly bulkPhase = signal<'running' | 'done' | null>(null);
  protected readonly repositoryProblem = signal<string | null>(null);
  protected readonly defaultRepository = computed(
    () => this.snapshot().room.defaultGitHubRepository ?? null,
  );
  /** What the dialog shows during and after a bulk add, or null when there is none. */
  protected readonly bulk = computed<BulkView | null>(() => {
    const phase = this.bulkPhase();
    const start = this.bulkStart();
    if (phase === null || start === null) {
      return null;
    }
    const results = this.bulkResults() ?? [];
    const landed = Math.max(0, this.snapshot().storyCounts.all - start.all);
    return {
      phase,
      total: start.total,
      added: phase === 'done' ? results.filter((r) => r.status === 'Added').length : landed,
      results,
    };
  });
  /** The order just dragged, shown until the server's answer arrives so the row does not jump back. */
  private readonly pendingOrder = signal<string[] | null>(null);
  /** Which tab `pageItems` belongs to, and which load is the latest (an older answer is dropped). */
  private pagedTab: StoryTab | null = null;
  private pageToken = 0;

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

  /** What the tab lists before any drag in progress: the room's active stories, or the pages loaded so far. */
  private readonly source = computed<StoryInfo[]>(() =>
    this.tab() === 'active' ? this.snapshot().stories : this.pageItems(),
  );
  protected readonly shown = computed<StoryInfo[]>(() => {
    const stories = this.source();
    const pending = this.pendingOrder();
    if (pending === null) {
      return stories;
    }
    const byId = new Map(stories.map((story) => [story.id, story] as const));
    const sorted = pending.map((id) => byId.get(id)).filter((s): s is StoryInfo => s !== undefined);
    return sorted.length === stories.length ? sorted : stories;
  });
  protected readonly counts = computed(() => {
    const { active, completed, all } = this.snapshot().storyCounts;
    return { active, completed, all };
  });
  protected readonly hasMore = computed(
    () => this.tab() !== 'active' && this.pageItems().length < this.pageTotal(),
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

    // Losing the facilitator role (someone took it over) closes whatever facilitator-only dialog was open.
    effect(() => {
      if (this.facilitator()) {
        return;
      }
      untracked(() => {
        if (this.dialogOpen() || this.editing() !== null || this.confirmingDelete() !== null) {
          this.dialogOpen.set(false);
          this.editing.set(null);
          this.confirmingDelete.set(null);
          this.problem.set(['You are no longer the facilitator, so the open dialog was closed.']);
        }
      });
    });

    // Completed and All come from the server. Load them when the tab opens and again whenever the story list
    // changes (the snapshot carries only the Active stories), keeping at least as many as were already loaded.
    effect(() => {
      const tab = this.tab();
      this.live.storiesRevision();
      const { storyCounts, currentStoryId } = this.snapshot();
      void storyCounts;
      void currentStoryId;
      untracked(() => {
        void this.refreshPages(tab);
      });
    });
  }

  protected readonly trackId = (_: number, story: StoryInfo): string => story.id;

  protected setTab(tab: StoryTab, focus = false): void {
    if (tab !== this.tab()) {
      this.confirmingDelete.set(null);
      this.pendingOrder.set(null);
      this.pageItems.set([]);
      this.pageTotal.set(0);
      this.pageProblem.set([]);
    }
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
    this.confirmingDelete.set(null);
  }

  /** A story can be deleted while nobody has voted on it. The server makes the final call. */
  protected canDelete(story: StoryInfo): boolean {
    const snapshot = this.snapshot();
    const onBoardMidVote = story.id === snapshot.currentStoryId && this.midVote();
    return story.voteCount === 0 && !onBoardMidVote && !this.busy() && !this.closed();
  }

  protected askDelete(story: StoryInfo): void {
    if (this.canDelete(story)) {
      this.confirmingDelete.set(story.id);
      afterNextRender(() => document.getElementById('story-delete-confirm')?.focus(), {
        injector: this.injector,
      });
    }
  }

  protected cancelDelete(story: StoryInfo): void {
    this.confirmingDelete.set(null);
    afterNextRender(() => document.getElementById(`story-delete-${story.id}`)?.focus(), {
      injector: this.injector,
    });
  }

  protected delete(story: StoryInfo): void {
    if (!this.canDelete(story)) {
      return;
    }
    this.confirmingDelete.set(null);
    this.announcement.set(`Deleted ${story.title}.`);
    void this.send(this.api.deleteStory(this.snapshot().room.code, story.id)).then((ok) => {
      if (ok) {
        // The row and the buttons for it are gone, so put focus on the list (or New, when it is empty).
        afterNextRender(
          () =>
            (
              document.querySelector<HTMLElement>('.story-viewport') ??
              document.querySelector<HTMLElement>('.stories-new')
            )?.focus(),
          { injector: this.injector },
        );
      }
    });
  }

  /** Escape backs out of the delete confirmation. */
  protected confirmKey(event: KeyboardEvent, story: StoryInfo): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.cancelDelete(story);
    }
  }

  protected retryPages(): void {
    void this.refreshPages(this.tab());
  }

  protected openNew(): void {
    this.editing.set(null);
    this.problem.set([]);
    this.duplicate.set(null);
    this.repositoryProblem.set(null);
    if (this.bulkPhase() === 'done') {
      this.bulkPhase.set(null);
    }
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

  protected saveLink(link: string): void {
    this.duplicate.set(null);
    void this.send(this.api.addGitHubStory(this.snapshot().room.code, link)).then((ok) => {
      if (ok) {
        this.dialogOpen.set(false);
        this.announcement.set('Added a story from GitHub.');
      }
    });
  }

  /** Several links at once: the server adds them one at a time and each story shows up in the list as it lands. */
  protected saveLinks(links: string[]): void {
    this.runBulk(links, null);
  }

  /** Tries the links that failed (and may work now) again; their new results replace the old ones. */
  protected retryLinks(inputs: string[]): void {
    const earlier = this.bulkResults() ?? [];
    this.runBulk(inputs, earlier);
  }

  private runBulk(links: string[], earlier: readonly BulkLinkResult[] | null): void {
    if (this.busy() || this.closed() || links.length === 0) {
      return;
    }
    this.busy.set(true);
    this.problem.set([]);
    this.duplicate.set(null);
    const alreadyAdded = (earlier ?? []).filter((r) => r.status === 'Added').length;
    this.bulkStart.set({
      all: this.snapshot().storyCounts.all - alreadyAdded,
      total: earlier === null ? links.length : earlier.length,
    });
    this.bulkPhase.set('running');
    this.api.addGitHubStories(this.snapshot().room.code, links).subscribe({
      next: (response) => {
        if (response.change) {
          this.live.applyStoriesChanged(response.change);
        }
        const merged =
          earlier === null ? response.results : mergeRetried(earlier, response.results);
        this.bulkResults.set(merged);
        this.bulkPhase.set('done');
        this.busy.set(false);
        const added = merged.filter((r) => r.status === 'Added').length;
        this.announcement.set(`Added ${added} of ${merged.length} stories from GitHub.`);
      },
      error: (error: unknown) => {
        this.problem.set(error instanceof ApiError ? error.lines : ['Something went wrong.']);
        // Keep the earlier results on screen after a failed retry; with none, go back to the form.
        this.bulkPhase.set(earlier === null ? null : 'done');
        this.busy.set(false);
      },
    });
  }

  /** The facilitator typed a default repository (or cleared it). */
  protected changeRepository(text: string): void {
    if (this.busy() || this.closed()) {
      return;
    }
    this.busy.set(true);
    this.repositoryProblem.set(null);
    this.api
      .changeGitHubRepository(this.snapshot().room.code, text.length === 0 ? null : text)
      .subscribe({
        next: (change) => {
          this.live.applyGitHubRepositoryChanged(change);
          this.announcement.set(
            change.repository === null
              ? 'Cleared the default repository.'
              : `Default repository is now ${change.repository}.`,
          );
          this.busy.set(false);
        },
        error: (error: unknown) => {
          this.repositoryProblem.set(
            error instanceof ApiError ? error.lines.join(' ') : 'Something went wrong.',
          );
          this.busy.set(false);
        },
      });
  }

  /** "Show story N" on a duplicate: close the dialog and bring that story into the list's toolbar. */
  protected showDuplicate(storyId: string): void {
    this.dialogOpen.set(false);
    this.duplicate.set(null);
    this.problem.set([]);
    if (!this.snapshot().stories.some((story) => story.id === storyId)) {
      this.setTab('all');
    } else if (this.tab() !== 'active') {
      this.setTab('active');
    }
    this.selectedId.set(storyId);
    this.confirmingDelete.set(null);
    afterNextRender(
      () => {
        const index = this.shown().findIndex((story) => story.id === storyId);
        if (index >= 0) {
          this.reveal(index);
        }
      },
      { injector: this.injector },
    );
  }

  /** The address of a GitHub story's issue, only when it really is on github.com. */
  protected githubLink(story: StoryInfo): string | null {
    return story.source === 'GitHubIssue' ? safeGitHubUrl(story.externalUrl) : null;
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
    const order = moveIds(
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
    // On Active the answer updates the snapshot at once. Completed and All show their loaded page, so the dragged
    // order stays until that page has been reloaded.
    await this.send(
      this.api.reorderStories(this.snapshot().room.code, { storyIds: order }),
      this.tab() === 'active',
    );
  }

  /** Reloads the current page tab, keeping as many stories as were loaded (at least one page). */
  private async refreshPages(tab: StoryTab): Promise<void> {
    const token = ++this.pageToken;
    if (tab === 'active') {
      this.loadingPage.set(false);
      this.pageProblem.set([]);
      return;
    }
    const keep = this.pagedTab === tab ? this.pageItems().length : 0;
    const want = Math.max(keep, STORY_PAGE_SIZE);
    const code = this.snapshot().room.code;
    this.loadingPage.set(true);
    const items: StoryInfo[] = [];
    let total = 0;
    try {
      while (items.length < want) {
        const limit = Math.min(STORY_PAGE_SIZE, want - items.length);
        const page = await firstValueFrom(this.api.getStories(code, tab, items.length, limit));
        if (token !== this.pageToken) {
          return;
        }
        total = page.total;
        items.push(...page.items);
        if (page.items.length < limit || items.length >= total) {
          break;
        }
      }
      this.pagedTab = tab;
      this.pageItems.set(items);
      this.pageTotal.set(total);
      this.pageProblem.set([]);
      this.pendingOrder.set(null);
    } catch (error: unknown) {
      if (token === this.pageToken) {
        this.pendingOrder.set(null);
        this.pageProblem.set(error instanceof ApiError ? error.lines : ['Something went wrong.']);
      }
    } finally {
      if (token === this.pageToken) {
        this.loadingPage.set(false);
      }
    }
  }

  /** Appends the next page of the open tab. */
  protected async loadMore(): Promise<void> {
    const tab = this.tab();
    if (tab === 'active' || this.loadingPage() || !this.hasMore()) {
      return;
    }
    const token = this.pageToken;
    const loaded = this.pageItems();
    this.loadingPage.set(true);
    try {
      const page = await firstValueFrom(
        this.api.getStories(this.snapshot().room.code, tab, loaded.length, STORY_PAGE_SIZE),
      );
      if (token !== this.pageToken) {
        return;
      }
      const have = new Set(this.pageItems().map((story) => story.id));
      this.pageItems.set([...this.pageItems(), ...page.items.filter((s) => !have.has(s.id))]);
      this.pageTotal.set(page.total);
      this.pageProblem.set([]);
    } catch (error: unknown) {
      if (token === this.pageToken) {
        this.pageProblem.set(error instanceof ApiError ? error.lines : ['Something went wrong.']);
      }
    } finally {
      if (token === this.pageToken) {
        this.loadingPage.set(false);
      }
    }
  }

  /** The list scrolled: when the last rows are in view, fetch more. */
  protected scrolled(firstRenderedIndex: number): void {
    if (firstRenderedIndex + MAX_VISIBLE_ROWS + LOAD_AHEAD_ROWS >= this.pageItems().length) {
      void this.loadMore();
    }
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

  private send(request: Observable<StoriesChangedEvent>, clearOrder = true): Promise<boolean> {
    if (this.busy() || this.closed()) {
      return Promise.resolve(false);
    }
    this.busy.set(true);
    this.problem.set([]);
    this.duplicate.set(null);
    return new Promise((resolve) => {
      request.subscribe({
        next: (change) => {
          this.live.applyStoriesChanged(change);
          if (clearOrder) {
            this.pendingOrder.set(null);
          }
          this.busy.set(false);
          resolve(true);
        },
        error: (error: unknown) => {
          this.pendingOrder.set(null);
          this.problem.set(error instanceof ApiError ? error.lines : ['Something went wrong.']);
          this.duplicate.set(duplicateOf(error));
          this.busy.set(false);
          resolve(false);
        },
      });
    });
  }
}

/** Puts the new results of a retry in the places of the links that were tried again. */
function mergeRetried(
  earlier: readonly BulkLinkResult[],
  again: readonly BulkLinkResult[],
): BulkLinkResult[] {
  let next = 0;
  return earlier.map((result) => (isRetryable(result) ? (again[next++] ?? result) : result));
}

/** The story a "story-duplicate" refusal points at, or null for any other error. */
function duplicateOf(error: unknown): DuplicateStory | null {
  if (!(error instanceof ApiError) || error.type !== 'urn:planning-poker:story-duplicate') {
    return null;
  }
  const { storyId, position } = error.extensions;
  return typeof storyId === 'string' && typeof position === 'number' ? { storyId, position } : null;
}
