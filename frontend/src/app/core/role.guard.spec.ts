import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { Role } from './api.models';
import { AuthService } from './auth.service';
import { STAFF, roleGuard } from './role.guard';

@Component({ template: '' })
class Page {}

describe('roleGuard', () => {
  const role = signal<Role | undefined>(undefined);
  let harness: RouterTestingHarness;
  const url = () => TestBed.inject(Router).url;

  beforeEach(async () => {
    role.set(undefined);
    TestBed.configureTestingModule({ providers: [
      provideRouter([
        { path: 'login', component: Page },
        { path: 'dashboard', component: Page, canActivate: [roleGuard], data: { roles: STAFF } },
        { path: 'portal', component: Page, canActivate: [roleGuard], data: { roles: ['Tenant'] } },
        { path: 'audit', component: Page, canActivate: [roleGuard], data: { roles: ['Admin'] } },
      ]),
      { provide: AuthService, useValue: { role } },
    ] });
    harness = await RouterTestingHarness.create();
  });

  it('lets Admin and Accountant enter staff routes', async () => {
    role.set('Admin');
    await harness.navigateByUrl('/audit', Page);
    expect(url()).toBe('/audit');
    await harness.navigateByUrl('/dashboard', Page);
    expect(url()).toBe('/dashboard');
    await harness.navigateByUrl('/login', Page);
    role.set('Accountant');
    await harness.navigateByUrl('/dashboard', Page);
    expect(url()).toBe('/dashboard');
  });

  it('redirects a Tenant away from staff areas and allows the portal', async () => {
    role.set('Tenant');
    await harness.navigateByUrl('/dashboard', Page);
    expect(url()).toBe('/portal');
    await harness.navigateByUrl('/login', Page);
    await harness.navigateByUrl('/portal', Page);
    expect(url()).toBe('/portal');
  });

  it('redirects Accountant away from audit and guests to login', async () => {
    role.set('Accountant');
    await harness.navigateByUrl('/audit', Page);
    expect(url()).toBe('/dashboard');
    role.set(undefined);
    await harness.navigateByUrl('/audit', Page);
    expect(url()).toBe('/login');
  });
});

