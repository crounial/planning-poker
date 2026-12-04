import {
  ChangeDetectionStrategy,
  Component,
  computed,
  Injector,
  afterNextRender,
  effect,
  inject,
  input,
  model,
  output,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ModalDialog } from '../modal/modal-dialog';
import {
  MAX_BULK_LINKS,
  checkGitHubLink,
  parseGitHubLinks,
  pasteSummary,
} from '../rooms/github-link';
import { BulkLinkResult, BulkLinkStatus, StoryDraftRequest, StoryInfo } from '../rooms/models';

export const MAX_TITLE_LENGTH = 200;
export const MAX_DESCRIPTION_LENGTH = 4000;

export function titleProblem(title: string): string | null {
  if (title.length === 0 || title.length > MAX_TITLE_LENGTH) {
    return `Title is required and must be at most ${MAX_TITLE_LENGTH} characters.`;
  }
  return null;
}

export function trimmedOrNull(value: string): string | null {
  const trimmed = value.trim();
  return trimmed.length === 0 ? null : trimmed.slice(0, MAX_DESCRIPTION_LENGTH);
}

/** What a new story is made from: a pasted GitHub link, or a title typed in. */
export type StoryMode = 'github' | 'text';

/** The story a refused link is already in the room as. */
export interface DuplicateStory {
  storyId: string;
  position: number;
}

/** Where a bulk add stands, for the dialog to show. */
export interface BulkView {
  /** Running: the request is still adding links. Done: every link has a result. */
  readonly phase: 'running' | 'done';
  /** How many links were sent. */
  readonly total: number;
  /** How many stories have landed so far (the room's list is filling as they do). */
  readonly added: number;
  /** One result per link, in the order pasted (empty while running). */
  readonly results: readonly BulkLinkResult[];
}

/** A failed link is worth trying again when waiting, a retry or a fix on GitHub's side could help. */
const RETRYABLE: ReadonlySet<BulkLinkStatus> = new Set(['NotFound', 'RateLimited', 'Error']);

export function isRetryable(result: BulkLinkResult): boolean {
  return RETRYABLE.has(result.status);
}

const STATUS_LABEL: Record<BulkLinkStatus, string> = {
  Added: 'Added',
  Duplicate: 'Already here',
  Invalid: 'Not a link we can use',
  NotFound: 'Not found',
  Gone: 'Deleted',
  RateLimited: 'Try again later',
  Error: 'Failed',
};

/**
 * The "New story" and "Edit story" dialog. The form is created each time the dialog opens, so it starts from
 * the story being edited (or empty). A new story is added from a pasted GitHub issue or pull request link (the
 * default) or typed in ("Text only"). The owner sends the request and closes the dialog when it succeeds; the
 * errors it got back come in through `problems`, and a link that is already in the room comes back as `duplicate`.
 */
@Component({
  selector: 'app-story-dialog',
  imports: [FormsModule, ModalDialog],
  templateUrl: './story-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StoryDialog {
  private readonly injector = inject(Injector);

  readonly open = model(false);
  /** The story being edited, or null for a new one. */
  readonly story = input<StoryInfo | null>(null);
  readonly busy = input(false);
  readonly problems = input<readonly string[]>([]);
  /** Set when the link just sent is already a story of this room. */
  readonly duplicate = input<DuplicateStory | null>(null);
  readonly saved = output<StoryDraftRequest>();
  /** A GitHub link to add as a story. */
  readonly linkAdded = output<string>();
  /** "Show it" on a duplicate: the owner closes the dialog and brings that story into view. */
  readonly showDuplicate = output<string>();
  /** Several GitHub links pasted at once: the owner adds them one at a time, in this order. */
  readonly linksAdded = output<string[]>();
  /** Only the links that failed and may work next time. */
  readonly retryFailed = output<string[]>();
  /** The room's default repository (what `#123` means), or null. */
  readonly defaultRepository = input<string | null>(null);
  /** Set or clear the default repository: the text typed, empty to clear. */
  readonly repositoryChanged = output<string>();
  readonly repositoryProblem = input<string | null>(null);
  /** The bulk add in progress or finished, or null when the form is showing. */
  readonly bulk = input<BulkView | null>(null);

  protected readonly modes: readonly { id: StoryMode; label: string }[] = [
    { id: 'github', label: 'GitHub issue' },
    { id: 'text', label: 'Text only' },
  ];
  protected readonly mode = signal<StoryMode>('github');
  protected readonly link = signal('');
  protected readonly repository = signal('');
  protected readonly maxLinks = MAX_BULK_LINKS;

  protected readonly pasted = computed(() =>
    parseGitHubLinks(this.link(), this.defaultRepository()),
  );
  protected readonly pasteText = computed(() => pasteSummary(this.pasted()));
  /** More than one thing pasted: show what was found before anything is sent. */
  protected readonly many = computed(() => this.pasted().items.length > 1);
  protected readonly tooMany = computed(() => this.pasted().toAdd.length > MAX_BULK_LINKS);
  protected readonly submitLabel = computed(() => {
    if (this.story()) {
      return 'Save story';
    }
    if (this.mode() === 'github') {
      const count = this.pasted().toAdd.length;
      return this.many() && count > 1 ? `Add ${count} stories` : 'Add story';
    }
    return 'Add story';
  });
  protected readonly failed = computed(() => (this.bulk()?.results ?? []).filter(isRetryable));
  protected readonly summary = computed(() => {
    const view = this.bulk();
    if (view === null) {
      return '';
    }
    return view.phase === 'running'
      ? `Adding… ${view.added} of ${view.total} so far`
      : `Added ${view.added} of ${view.total}`;
  });

  protected readonly title = signal('');
  protected readonly description = signal('');
  protected readonly invalid = signal<string | null>(null);

  constructor() {
    // The box under the link field always shows what the room has now (also after a change by someone else).
    effect(() => {
      const current = this.defaultRepository();
      untracked(() => this.repository.set(current ?? ''));
    });
    // Each time the dialog opens it starts from the story being edited (or empty).
    effect(() => {
      if (this.open()) {
        untracked(() => {
          const story = this.story();
          this.mode.set(story ? 'text' : 'github');
          this.link.set('');
          this.repository.set(this.defaultRepository() ?? '');
          this.title.set(story?.title ?? '');
          this.description.set(story?.description ?? '');
          this.invalid.set(null);
        });
        // The first field is where typing should start (the browser would pick the first tab otherwise).
        afterNextRender(
          () =>
            document
              .getElementById(untracked(() => this.story()) ? 'story-title' : 'story-link')
              ?.focus(),
          { injector: this.injector },
        );
      }
    });
  }

  protected setMode(mode: StoryMode): void {
    this.mode.set(mode);
    this.invalid.set(null);
  }

  /** Arrow keys move between the two tabs. */
  protected modeKey(event: KeyboardEvent): void {
    if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') {
      return;
    }
    event.preventDefault();
    const next = this.mode() === 'github' ? 'text' : 'github';
    this.setMode(next);
    document.getElementById(`story-mode-${next}`)?.focus();
  }

  /**
   * Enter adds a single link at once. Once several links are being pasted (or typed on separate lines) Enter starts a
   * new line instead, and Ctrl or Cmd with Enter adds them.
   */
  protected linkKey(event: Event): void {
    const key = event as KeyboardEvent;
    if (!key.ctrlKey && !key.metaKey && this.many()) {
      return;
    }
    event.preventDefault();
    this.submit();
  }

  protected setRepository(): void {
    this.repositoryChanged.emit(this.repository().trim());
  }

  protected clearRepository(): void {
    this.repository.set('');
    this.repositoryChanged.emit('');
  }

  protected statusLabel(result: BulkLinkResult): string {
    return STATUS_LABEL[result.status];
  }

  protected retry(): void {
    this.retryFailed.emit(this.failed().map((result) => result.input));
  }

  protected resultText(result: BulkLinkResult): string {
    if (result.status === 'Added') {
      return [result.key, result.title].filter((part) => !!part).join(' ');
    }
    return result.input;
  }

  protected submit(): void {
    if (this.story() === null && this.mode() === 'github') {
      this.submitLinks();
      return;
    }
    const title = this.title().trim();
    const message = titleProblem(title);
    this.invalid.set(message);
    if (message === null) {
      this.saved.emit({ title, description: trimmedOrNull(this.description()) });
    }
  }

  private submitLinks(): void {
    const pasted = this.pasted();
    if (pasted.items.length <= 1) {
      const check = checkGitHubLink(this.link(), this.defaultRepository());
      this.invalid.set(check.ok ? null : check.message);
      if (check.ok) {
        this.linkAdded.emit(this.link().trim());
      }
      return;
    }
    if (pasted.toAdd.length === 0) {
      this.invalid.set('None of those look like GitHub issue or pull request links.');
      return;
    }
    if (pasted.toAdd.length > MAX_BULK_LINKS) {
      this.invalid.set(`Add at most ${MAX_BULK_LINKS} links at a time.`);
      return;
    }
    this.invalid.set(null);
    this.linksAdded.emit([...pasted.toAdd]);
  }

  protected close(): void {
    this.open.set(false);
  }
}
