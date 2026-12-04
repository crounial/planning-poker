import { ChangeDetectionStrategy, Component, computed, input, linkedSignal } from '@angular/core';
import { avatarTone, initialOf } from '../rooms/room-view';

/** Where a person is in the round, shown as a coloured dot on their avatar (the words are shown next to it). */
export type PresenceDot = 'voted' | 'pending' | 'online' | 'offline';

/** Only GitHub's avatar host is ever used as an image source (the Content-Security-Policy allows the same). */
export const AVATAR_HOST = 'https://avatars.githubusercontent.com/';

/**
 * A round avatar, optionally with a status dot at its corner: the person's GitHub picture when `photo` is a GitHub
 * avatar address and it loads, else a letter on a colour. Decorative: the name is always written out.
 */
@Component({
  selector: 'app-avatar',
  template: `<span class="avatar" [class]="'avatar avatar-tone-' + tone()" aria-hidden="true">
    @if (picture(); as url) {
      <img
        class="avatar-img"
        [src]="url"
        alt=""
        width="32"
        height="32"
        referrerpolicy="no-referrer"
        (error)="failed.set(true)"
      />
    } @else {
      {{ initial() }}
    }
    @if (dot(); as state) {
      <span class="avatar-dot" [class]="'avatar-dot avatar-dot-' + state"></span>
    }
  </span>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Avatar {
  readonly name = input.required<string>();
  readonly dot = input<PresenceDot | null>(null);
  readonly photo = input<string | null>(null);

  /** Set when the picture could not load; a new address gets another try. */
  protected readonly failed = linkedSignal<string | null, boolean>({
    source: this.photo,
    computation: () => false,
  });

  protected readonly initial = computed(() => initialOf(this.name()));
  protected readonly tone = computed(() => avatarTone(this.name()));
  protected readonly picture = computed(() => {
    const url = this.photo();
    return !this.failed() && url !== null && url.startsWith(AVATAR_HOST) ? url : null;
  });
}
