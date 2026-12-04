import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/**
 * Lets a signed-in member through and sends everyone else to the sign-in page, remembering where they were going.
 * When the server has no GitHub settings there is nothing to sign in to, so it lets everyone through. Exported for
 * the next chunk, which puts rooms behind sign-in; it is not applied to any route yet.
 */
export const authGuard: CanActivateFn = async (_route, state) => {
  // Injected before the first await: inject() only works while the guard is starting.
  const auth = inject(AuthService);
  const router = inject(Router);
  const me = await auth.load();
  if (!me.enabled || me.signedIn) {
    return true;
  }
  return router.createUrlTree(auth.removedFromOrganization() ? ['/access-denied'] : ['/login'], {
    queryParams: auth.removedFromOrganization()
      ? { reason: 'not-member' }
      : { returnUrl: state.url },
  });
};
