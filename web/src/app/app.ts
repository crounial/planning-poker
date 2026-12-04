import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { filter, skip } from 'rxjs';
import { Avatar } from './avatar/avatar';
import { HeaderIdentity } from './identity';
import { ThemeToggle } from './theme/theme-toggle';

@Component({
  imports: [Avatar, RouterOutlet, RouterLink, ThemeToggle],
  selector: 'app-root',
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly document = inject(DOCUMENT);
  protected readonly identity = inject(HeaderIdentity);

  constructor() {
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
