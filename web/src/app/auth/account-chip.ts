import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { Avatar } from '../avatar/avatar';
import { Account, AuthService } from './auth.service';

/** Only GitHub's avatar host is ever used as an image source (the Content-Security-Policy allows the same). */
const AVATAR_HOST = 'https://avatars.githubusercontent.com/';

/** The signed-in account in the app header: GitHub avatar (letter avatar if it cannot load), name, Sign out. */
@Component({
  selector: 'app-account-chip',
  imports: [Avatar],
  templateUrl: './account-chip.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountChip {
  protected readonly auth = inject(AuthService);
  readonly account = input.required<Account>();

  private readonly failed = signal(false);
  protected readonly photo = computed(() => {
    const url = this.account().avatarUrl;
    return !this.failed() && url.startsWith(AVATAR_HOST) ? url : null;
  });
  protected readonly signingOut = signal(false);
  protected readonly error = signal(false);

  protected onPhotoError(): void {
    this.failed.set(true);
  }

  protected async signOut(): Promise<void> {
    this.signingOut.set(true);
    this.error.set(false);
    try {
      await this.auth.signOut();
    } catch {
      this.error.set(true);
    } finally {
      this.signingOut.set(false);
    }
  }
}
