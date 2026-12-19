import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { Role } from './api.models';
import { AuthService, homeFor } from './auth.service';

export const STAFF: readonly Role[] = ['Admin', 'Accountant'];

export const roleGuard: CanActivateFn = route => {
  const role = inject(AuthService).role();
  const allowed = route.data['roles'] as readonly Role[] | undefined;
  if (role && allowed?.includes(role)) return true;
  return inject(Router).parseUrl(homeFor(role));
};

