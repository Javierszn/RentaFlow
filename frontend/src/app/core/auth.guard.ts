import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService, homeFor } from './auth.service';

export const authGuard: CanActivateFn = () => !!inject(AuthService).profile() || inject(Router).parseUrl('/login');
export const guestGuard: CanActivateFn = () => {
  const role = inject(AuthService).role();
  return !role || inject(Router).parseUrl(homeFor(role));
};

