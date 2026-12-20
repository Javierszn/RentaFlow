import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { describe, expect, it } from 'vitest';
import { routes } from '../../app.routes';
import { Role } from '../../core/api.models';
import { AuthService } from '../../core/auth.service';
import { NotFoundPage } from './not-found';

describe('la ruta 404', () => {
  it.each([[undefined, '/login'], ['Tenant', '/portal'], ['Accountant', '/dashboard'], ['Admin', '/dashboard']] as const)
  ('muestra la página y el destino correcto para %s', async (role, destination) => {
    TestBed.configureTestingModule({ providers: [
      provideRouter(routes), { provide: AuthService, useValue: { role: signal<Role | undefined>(role) } },
    ] });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/ruta-inexistente', NotFoundPage);
    expect(TestBed.inject(Router).url).toBe('/ruta-inexistente');
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toBe('Página no encontrada');
    expect(harness.routeNativeElement?.querySelector('a')?.getAttribute('href')).toBe(destination);
  });
});

