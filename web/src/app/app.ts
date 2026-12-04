import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, effect, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { filter, skip } from 'rxjs';
import { AccountChip } from './auth/account-chip';
import { AuthService } from './auth/auth.service';
import { Avatar } from './avatar/avatar';
import { HeaderIdentity } from './identity';
import { ThemeToggle } from './theme/theme-toggle';

@Component({
  imports: [AccountChip, Avatar, RouterOutlet, RouterLink, ThemeToggle],
  selector: 'app-root',
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly document = inject(DOCUMENT);
  protected readonly identity = inject(HeaderIdentity);
  protected readonly auth = inject(AuthService);

  constructor() {
    void this.auth.load();

    // The server says this browser's account was taken out of the organization: show the 403 page.
    const router = inject(Router);
    effect(() => {
      if (this.auth.removedFromOrganization()) {
        void router.navigate(['/access-denied'], {
          queryParams: { reason: 'not-member' },
          replaceUrl: true,
        });
      }
    });
    // After moving to another page, put keyboard and screen reader focus at the top of the new content.
    // The first navigation is the page load itself, which the browser already handles.
    inject(Router)
      .events.pipe(
        filter((event) => event instanceof NavigationEnd),
        skip(1),
        takeUntilDestroyed(),
      )
      .subscribe(() => this.document.getElementById('main')?.focus({ preventScroll: true }));
  }
}
