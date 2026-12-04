import {
  ChangeDetectionStrategy,
  Component,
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
import { checkGitHubLink } from '../rooms/github-link';
import { StoryDraftRequest, StoryInfo } from '../rooms/models';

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

  protected readonly modes: readonly { id: StoryMode; label: string }[] = [
    { id: 'github', label: 'GitHub issue' },
    { id: 'text', label: 'Text only' },
  ];
  protected readonly mode = signal<StoryMode>('github');
  protected readonly link = signal('');

  protected readonly title = signal('');
  protected readonly description = signal('');
  protected readonly invalid = signal<string | null>(null);

  constructor() {
    // Each time the dialog opens it starts from the story being edited (or empty).
    effect(() => {
      if (this.open()) {
        untracked(() => {
          const story = this.story();
          this.mode.set(story ? 'text' : 'github');
          this.link.set('');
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

  /** Enter adds the link; Shift+Enter is not needed, a link is one line. */
  protected linkKey(event: Event): void {
    event.preventDefault();
    this.submit();
  }

  protected submit(): void {
    if (this.story() === null && this.mode() === 'github') {
      const check = checkGitHubLink(this.link());
      this.invalid.set(check.ok ? null : check.message);
      if (check.ok) {
        this.linkAdded.emit(this.link().trim());
      }
      return;
    }
    const title = this.title().trim();
    const message = titleProblem(title);
    this.invalid.set(message);
    if (message === null) {
      this.saved.emit({ title, description: trimmedOrNull(this.description()) });
    }
  }

  protected close(): void {
    this.open.set(false);
  }
}
