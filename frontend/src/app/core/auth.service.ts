import { HttpClient, HttpContext, HttpContextToken, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, finalize, map, of, shareReplay, switchMap, tap, throwError } from 'rxjs';
import { LoginRequest, LogoutRequest, RefreshRequest, Role, SessionView, TokenResponse } from './api.models';
import { SILENT_ERROR } from './error.interceptor';

export const SKIP_AUTH = new HttpContextToken(() => false);
const storageKey = 'rentaflow.session';
const roles: readonly Role[] = ['Admin', 'Accountant', 'Tenant'];

interface SessionState { organizationId: string; token: TokenResponse; profile: SessionView | null }

function restoredSession(): SessionState | null {
  try {
    const value = JSON.parse(sessionStorage.getItem(storageKey) ?? 'null') as SessionState | null;
    return value?.profile && roles.includes(value.profile.role) && value.profile.organizationId === value.organizationId &&
      value.token?.accessToken && value.token.refreshToken && Date.parse(value.token.refreshExpiresAt) > Date.now()
      ? value : null;
  } catch {
    return null;
  }
}

export function homeFor(role: Role | undefined): string {
  return role === 'Tenant' ? '/portal' : role ? '/dashboard' : '/login';
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly state = signal<SessionState | null>(restoredSession());
  private refreshFlight?: Observable<string>;
  private generation = 0;
  readonly profile = computed(() => this.state()?.profile ?? null);
  readonly role = computed(() => this.profile()?.role);
  readonly accessToken = computed(() => this.state()?.token.accessToken);
  private readonly avatarVersion = signal(0);
  readonly avatarRevision = this.avatarVersion.asReadonly();

  get epoch(): number { return this.generation; }

  updateProfile(patch: Partial<Pick<SessionView, 'fullName' | 'organizationName' | 'hasAvatar' | 'trackExpenses' | 'contactWhatsApp'>>): void {
    const value = this.state();
    if (!value?.profile) return;
    this.set({ ...value, profile: { ...value.profile, ...patch } });
    if (patch.hasAvatar !== undefined) this.avatarVersion.update(version => version + 1);
  }

  session(): Observable<SessionView> {
    return this.http.get<SessionView>('/api/auth/session', { context: new HttpContext().set(SILENT_ERROR, true) });
  }

  login(input: LoginRequest): Observable<SessionView> {
    const options = { context: new HttpContext().set(SKIP_AUTH, true).set(SILENT_ERROR, true) };
    return this.http.post<TokenResponse>('/api/auth/login', input, options).pipe(
      switchMap(token => {
        this.generation++;
        this.set({ organizationId: input.organizationId.toLowerCase(), token, profile: null });
        const epoch = this.generation;
        return this.session().pipe(
          tap(profile => {
            const state = this.state();
            if (state && this.generation === epoch) this.set({ ...state, profile });
          }),
          catchError(error => {
            if (this.generation === epoch) this.clear();
            return throwError(() => error);
          }),
        );
      }),
    );
  }

  refresh(failedToken: string, epoch: number): Observable<string> {
    const current = this.state();
    if (!current || epoch !== this.generation) return throwError(() => new HttpErrorResponse({ status: 401 }));
    if (current.token.accessToken !== failedToken) return of(current.token.accessToken);
    if (this.refreshFlight) return this.refreshFlight;

    const input: RefreshRequest = { organizationId: current.organizationId, refreshToken: current.token.refreshToken };
    const options = { context: new HttpContext().set(SKIP_AUTH, true).set(SILENT_ERROR, true) };
    const flight = this.http.post<TokenResponse>('/api/auth/refresh', input, options).pipe(
      map(token => {
        const state = this.state();
        if (!state || epoch !== this.generation) throw new HttpErrorResponse({ status: 401 });
        this.set({ ...state, token });
        return token.accessToken;
      }),
      catchError((error: HttpErrorResponse) => {
        if (error.status === 401 || error.status === 403) this.expire(epoch);
        return throwError(() => error);
      }),
      finalize(() => { if (this.refreshFlight === flight) this.refreshFlight = undefined; }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    this.refreshFlight = flight;
    return flight;
  }

  logout(): Observable<void> {
    const current = this.state();
    if (!current) return of(undefined);
    const input: LogoutRequest = { refreshToken: current.token.refreshToken };
    const epoch = this.generation;
    return this.http.post<void>('/api/auth/logout', input).pipe(tap(() => this.expire(epoch)));
  }

  expire(epoch: number): void {
    if (epoch !== this.generation) return;
    this.clear();
    void this.router.navigateByUrl('/login', { replaceUrl: true });
  }

  private clear(): void {
    this.generation++;
    this.refreshFlight = undefined;
    this.set(null);
  }

  private set(value: SessionState | null): void {
    this.state.set(value);
    try {
      if (value?.profile) sessionStorage.setItem(storageKey, JSON.stringify(value));
      else sessionStorage.removeItem(storageKey);
    } catch {
      // The session remains available in memory when storage is disabled.
    }
  }
}

