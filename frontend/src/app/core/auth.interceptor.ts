import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService, SKIP_AUTH } from './auth.service';

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/api/') || request.context.get(SKIP_AUTH)) return next(request);

  const auth = inject(AuthService);
  const accessToken = auth.accessToken();
  if (!accessToken) return next(request);

  const epoch = auth.epoch;
  const withToken = (token: string) => request.clone({ setHeaders: { Authorization: 'Bearer ' + token } });
  return next(withToken(accessToken)).pipe(
    catchError((error: HttpErrorResponse) => {
      if (error.status !== 401 || auth.epoch !== epoch) return throwError(() => error);
      return auth.refresh(accessToken, epoch).pipe(switchMap(token => next(withToken(token)).pipe(
        catchError((retry: HttpErrorResponse) => {
          if (retry.status === 401 && auth.accessToken() === token) auth.expire(epoch);
          return throwError(() => retry);
        }),
      )));
    }),
  );
};

