import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { LoginRequest, SessionView, TokenResponse } from './api.models';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

const login: LoginRequest = { organizationId: 'a9e7a27f-1bdf-4ca9-b283-e3411ad967d7', email: 'x@example.mx', password: 'example' };
const profile: SessionView = {
  organizationId: login.organizationId, userId: 'c0aa77da-a99c-44c1-98dd-ef7ae7a830a7',
  organizationName: 'Organización', fullName: 'Persona Demo', role: 'Admin', hasAvatar: false, trackExpenses: false,
  contactWhatsApp: null,
};
const issue = (accessToken: string, refreshToken: string): TokenResponse => ({
  accessToken, refreshToken, expiresIn: 1200, refreshExpiresAt: '2099-01-01T00:00:00Z',
});
const unauthorized = { status: 401, statusText: 'Unauthorized' };

@Component({ template: '' })
class LoginRoute {}

describe('authInterceptor', () => {
  let http: HttpClient;
  let requests: HttpTestingController;
  let auth: AuthService;

  beforeEach(async () => {
    sessionStorage.clear();
    TestBed.configureTestingModule({ providers: [
      provideRouter([{ path: 'login', component: LoginRoute }]), provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting(),
    ] });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpClient);
    requests = TestBed.inject(HttpTestingController);
    const signedIn = firstValueFrom(auth.login(login));
    const loginCall = requests.expectOne('/api/auth/login');
    expect(loginCall.request.headers.has('Authorization')).toBe(false);
    loginCall.flush(issue('old-access', 'old-refresh'));
    const session = requests.expectOne('/api/auth/session');
    expect(session.request.headers.get('Authorization')).toBe('Bearer old-access');
    session.flush(profile);
    await signedIn;
  });

  afterEach(() => { requests.verify(); sessionStorage.clear(); });

  it('shares one refresh across parallel 401 responses and retries with the rotated token', async () => {
    const a = firstValueFrom(http.get('/api/charges'));
    const b = firstValueFrom(http.get('/api/contracts'));
    const aOld = requests.expectOne('/api/charges');
    const bOld = requests.expectOne('/api/contracts');
    expect(aOld.request.headers.get('Authorization')).toBe('Bearer old-access');
    aOld.flush({}, unauthorized);
    bOld.flush({}, unauthorized);
    const refresh = requests.expectOne('/api/auth/refresh');
    expect(refresh.request.body).toEqual({ organizationId: login.organizationId, refreshToken: 'old-refresh' });
    expect(refresh.request.headers.has('Authorization')).toBe(false);
    refresh.flush(issue('new-access', 'new-refresh'));
    for (const url of ['/api/charges', '/api/contracts']) {
      const retry = requests.expectOne(url);
      expect(retry.request.headers.get('Authorization')).toBe('Bearer new-access');
      retry.flush([]);
    }
    expect(await Promise.all([a, b])).toEqual([[], []]);
    const loggedOut = firstValueFrom(auth.logout());
    const logout = requests.expectOne('/api/auth/logout');
    expect(logout.request.body).toEqual({ refreshToken: 'new-refresh' });
    expect(logout.request.headers.get('Authorization')).toBe('Bearer new-access');
    logout.flush(null);
    await loggedOut;
    expect(auth.profile()).toBeNull();
  });

  it('reuses the new token when the second 401 belonged to the old token', async () => {
    const a = firstValueFrom(http.get('/api/charges'));
    const b = firstValueFrom(http.get('/api/contracts'));
    requests.expectOne('/api/charges').flush({}, unauthorized);
    const bOld = requests.expectOne('/api/contracts');
    requests.expectOne('/api/auth/refresh').flush(issue('new-access', 'new-refresh'));
    requests.expectOne('/api/charges').flush([]);
    bOld.flush({}, unauthorized);
    const retry = requests.expectOne('/api/contracts');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer new-access');
    retry.flush([]);
    requests.expectNone('/api/auth/refresh');
    await Promise.all([a, b]);
  });

  it('never attaches the access token to another origin', async () => {
    const response = firstValueFrom(http.get('https://example.mx/api/charges'));
    const call = requests.expectOne('https://example.mx/api/charges');
    expect(call.request.headers.has('Authorization')).toBe(false);
    call.flush([]);
    await response;
  });

  it('clears the session if refresh is revoked', async () => {
    const result = firstValueFrom(http.get('/api/charges')).catch(error => error as { status: number });
    requests.expectOne('/api/charges').flush({}, unauthorized);
    requests.expectOne('/api/auth/refresh').flush({}, unauthorized);
    expect(await result).toMatchObject({ status: 401 });
    expect(auth.profile()).toBeNull();
    requests.expectNone('/api/charges');
  });
});

