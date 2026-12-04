import { DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { safeGitHubUrl } from '../rooms/github-link';
import { StoryInfo } from '../rooms/models';
import { RoomsApi } from '../rooms/rooms-api';

/** Where the choice to collapse the description is kept (a flag only, never anything from GitHub). */
export const ISSUE_BODY_STORAGE_KEY = 'pp-issue-body';

/** Phones start collapsed (about six lines); everything wider starts expanded. */
const PHONE_QUERY = '(max-width: 640px)';

type Load = 'idle' | 'loading' | 'ready' | 'error';

/**
 * The description of the GitHub issue behind the current story, under its title. Everybody in the room sees the
 * same panel. The server hands over sanitized HTML on its own endpoint (it is not in the snapshot); this component
 * loads it again whenever the story's `bodyVersion` changes (a refresh, or the issue disappearing), so a change
 * reaches every browser through the same hub message that already tells them about the story. The HTML goes through
 * Angular's own sanitizer as well (`[innerHTML]`), which is deliberately not bypassed.
 */
@Component({
  selector: 'app-issue-body',
  templateUrl: './issue-body.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class IssueBody {
  private readonly api = inject(RoomsApi);
  private readonly document = inject(DOCUMENT);

  readonly code = input.required<string>();
  readonly story = input.required<StoryInfo>();

  protected readonly load = signal<Load>('idle');
  protected readonly html = signal('');
  protected readonly truncated = signal(false);
  protected readonly collapsed = signal(this.initialCollapsed());

  /** Changes only when there is a different description to show: another story or another body version. */
  private readonly wanted = computed(() => {
    const story = this.story();
    return story.hasBody ? `${this.code()}|${story.id}|${story.bodyVersion}` : null;
  });
  private readonly retry = signal(0);
  private shownStory: string | null = null;

  protected readonly url = computed(() => safeGitHubUrl(this.story().externalUrl));

  /** What to say when there is no description to show. */
  protected readonly emptyNote = computed(() => {
    const story = this.story();
    switch (story.fetchStatus) {
      case 'Gone':
        return 'This issue was deleted on GitHub. The title stays, and there is no description to show.';
      case 'NotFound':
        return "GitHub no longer shows this issue to the app. Ask an org owner to add its repository to the app's installation, then ask the facilitator to refresh.";
      default:
        return 'No description provided.';
    }
  });

  protected readonly showTruncated = computed(
    () => this.story().bodyTruncated || (this.load() === 'ready' && this.truncated()),
  );

  constructor() {
    effect((onCleanup) => {
      const wanted = this.wanted();
      this.retry();
      const story = untracked(() => this.story());
      if (wanted === null) {
        this.shownStory = null;
        this.html.set('');
        this.truncated.set(false);
        this.load.set('idle');
        return;
      }
      // Another story: do not show the last one's text while this one loads. The same story with a new version
      // keeps its old text on screen until the new text arrives, so a refresh does not flash.
      if (this.shownStory !== story.id) {
        this.html.set('');
        this.truncated.set(false);
        this.load.set('loading');
      }
      const subscription = this.api
        .getStoryBody(
          untracked(() => this.code()),
          story.id,
        )
        .subscribe({
          next: (body) => {
            this.shownStory = story.id;
            this.html.set(body.html);
            this.truncated.set(body.truncated);
            this.load.set('ready');
          },
          error: () => this.load.set('error'),
        });
      onCleanup(() => subscription.unsubscribe());
    });
  }

  protected toggle(): void {
    this.collapsed.update((value) => !value);
    try {
      this.document.defaultView?.localStorage.setItem(
        ISSUE_BODY_STORAGE_KEY,
        this.collapsed() ? 'collapsed' : 'expanded',
      );
    } catch {
      // Storage can be blocked; the choice then lasts until the page closes.
    }
  }

  protected again(): void {
    this.retry.update((value) => value + 1);
  }

  private initialCollapsed(): boolean {
    const view = this.document.defaultView;
    try {
      const saved = view?.localStorage.getItem(ISSUE_BODY_STORAGE_KEY);
      if (saved === 'collapsed' || saved === 'expanded') {
        return saved === 'collapsed';
      }
    } catch {
      // fall through to the default
    }
    return view?.matchMedia?.(PHONE_QUERY).matches ?? false;
  }
}
