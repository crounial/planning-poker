import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/**
 * Lets a signed-in member through and sends everyone else to the sign-in page, remembering where they were going.
 * Rooms need a sign-in, so when the server has no GitHub settings nobody gets through: the sign-in page says so.
 */
export const authGuard: CanActivateFn = async (_route, state) => {
  // Injected before the first await: inject() only works while the guard is starting.
  const auth = inject(AuthService);
  const router = inject(Router);
  const me = await auth.load();
  if (me.enabled && me.signedIn) {
    return true;
  }
  return router.createUrlTree(auth.removedFromOrganization() ? ['/access-denied'] : ['/login'], {
    queryParams: auth.removedFromOrganization()
      ? { reason: 'not-member' }
      : { returnUrl: state.url },
  });
};
