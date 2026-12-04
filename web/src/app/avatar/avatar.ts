import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { avatarTone, initialOf } from '../rooms/room-view';

/** Where a person is in the round, shown as a coloured dot on their avatar (the words are shown next to it). */
export type PresenceDot = 'voted' | 'pending' | 'online' | 'offline';

/** A round letter avatar, optionally with a status dot at its corner. Decorative: the name is always written out. */
@Component({
  selector: 'app-avatar',
  template: `<span class="avatar" [class]="'avatar avatar-tone-' + tone()" aria-hidden="true"
    >{{ initial() }}
    @if (dot(); as state) {
      <span class="avatar-dot" [class]="'avatar-dot avatar-dot-' + state"></span>
    }
  </span>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Avatar {
  readonly name = input.required<string>();
  readonly dot = input<PresenceDot | null>(null);

  protected readonly initial = computed(() => initialOf(this.name()));
  protected readonly tone = computed(() => avatarTone(this.name()));
}
