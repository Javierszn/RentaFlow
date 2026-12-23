import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { describe, expect, it } from 'vitest';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { PortalPage } from './portal';

describe('Contacto de administración en el portal', () => {
  it.each([
    [null, null],
    ['https://invalid.example/524441234567', null],
    ['524441234567', 'https://wa.me/524441234567'],
  ])('muestra un enlace válido para %s', async (contactWhatsApp, expectedUrl) => {
    TestBed.configureTestingModule({ providers: [
      { provide: ApiService, useValue: { contracts: () => of([]), charges: () => of([]) } },
      { provide: AuthService, useValue: {
        profile: () => ({ fullName: 'Inquilina Demo' }),
        session: () => of({ contactWhatsApp }),
      } },
    ] });
    const fixture = TestBed.createComponent(PortalPage);
    await fixture.whenStable();
    const link = (fixture.nativeElement as HTMLElement).querySelector('header a');
    expect(link?.getAttribute('href') ?? null).toBe(expectedUrl);
    if (expectedUrl) expect(link?.textContent?.trim()).toBe('Contactar a administración por WhatsApp');
  });
});
