import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { UserModel } from '../../@models';
import { UserService } from './user-servcie';

/// Note: every injectable is captured synchronously — an async continuation
/// no longer runs inside the injection context.
async function loadUser(): Promise<UserModel | undefined> {
  const users = inject(UserService);

  try {
    return await users.user();
  } catch {
    return undefined;
  }
}

/// Manager-area pages (user management) — Manager or Admin (Docs/20 §3).
export const managerGuard: CanActivateFn = async (_route, state) => {
  const router = inject(Router);
  const user = await loadUser();

  if (!user) {
    return router.createUrlTree(['/login'], {
      queryParams: { redirect: state.url },
    });
  }

  return user.isManager === true
    ? true
    : router.createUrlTree(['/dashboard']);
};

/// Admin-only pages (server CRUD, wallet adjust) — Docs/20 §3.
export const adminGuard: CanActivateFn = async (_route, state) => {
  const router = inject(Router);
  const user = await loadUser();

  if (!user) {
    return router.createUrlTree(['/login'], {
      queryParams: { redirect: state.url },
    });
  }

  return user.isAdmin === true
    ? true
    : router.createUrlTree(['/dashboard']);
};

/// Self financial pages (renewal/payment) — a dependent account is refused
/// server-side with 403 (Docs/40 D5: Type below Customer); the guard mirrors
/// that early through the server-derived `canRenew` flag.
export const canRenewGuard: CanActivateFn = async (_route, state) => {
  const router = inject(Router);
  const user = await loadUser();

  if (!user) {
    return router.createUrlTree(['/login'], {
      queryParams: { redirect: state.url },
    });
  }

  return user.canRenew === true
    ? true
    : router.createUrlTree(['/dashboard']);
};
