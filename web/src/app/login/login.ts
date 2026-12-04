import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService, loginUrl, safeReturnUrl } from '../auth/auth.service';

/** Where signed-out people land: one button that starts the GitHub sign-in. */
@Component({
  selector: 'app-login',
  imports: [RouterLink],
  templateUrl: './login.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoginPage {
  protected readonly auth = inject(AuthService);
  readonly returnUrl = input<string | undefined>(undefined);

  protected readonly destination = computed(() => safeReturnUrl(this.returnUrl()));
  protected readonly href = computed(() => loginUrl(this.returnUrl()));

  constructor() {
    void this.auth.load();
  }
}
