import {
  ChangeDetectionStrategy,
  Component,
  effect,
  input,
  model,
  output,
  signal,
  untracked,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ModalDialog } from '../modal/modal-dialog';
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

/**
 * The "New story" and "Edit story" dialog. The form is created each time the dialog opens, so it starts from
 * the story being edited (or empty). The owner sends the request and closes the dialog when it succeeds; the
 * errors it got back come in through `problems`.
 */
@Component({
  selector: 'app-story-dialog',
  imports: [FormsModule, ModalDialog],
  templateUrl: './story-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StoryDialog {
  readonly open = model(false);
  /** The story being edited, or null for a new one. */
  readonly story = input<StoryInfo | null>(null);
  readonly busy = input(false);
  readonly problems = input<readonly string[]>([]);
  readonly saved = output<StoryDraftRequest>();

  protected readonly title = signal('');
  protected readonly description = signal('');
  protected readonly invalid = signal<string | null>(null);

  constructor() {
    // Each time the dialog opens it starts from the story being edited (or empty).
    effect(() => {
      if (this.open()) {
        untracked(() => {
          const story = this.story();
          this.title.set(story?.title ?? '');
          this.description.set(story?.description ?? '');
          this.invalid.set(null);
        });
      }
    });
  }

  protected submit(): void {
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
