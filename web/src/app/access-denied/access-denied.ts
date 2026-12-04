import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { AuthService, loginUrl } from '../auth/auth.service';
import { describeDenial } from './reasons';

/**
 * The page behind a refused sign-in. The server serves this route with status 403 (see `/access-denied` in the
 * API), so a refused account is never mistaken for a working page by a browser, a proxy or a crawler.
 */
@Component({
  selector: 'app-access-denied',
  templateUrl: './access-denied.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccessDeniedPage {
  private readonly auth = inject(AuthService);

  readonly reason = input<string | undefined>(undefined);
  readonly login = input<string | undefined>(undefined);

  protected readonly copy = computed(() =>
    describeDenial(this.reason(), this.auth.organization(), this.login()),
  );
  protected readonly retryHref = loginUrl('/');
  protected readonly otherAccountHref = loginUrl('/', true);

  constructor() {
    // Only to learn the organization's name for the wording; the page is the same signed in or out.
    void this.auth.load();
  }
}
