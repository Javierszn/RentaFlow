import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, firstValueFrom, map } from 'rxjs';
import { AuthService } from './auth.service';
import { Role } from './api.models';
import { Icon, IconName } from '../shared/icon';
import { Brand } from '../shared/ui';
import { statusLabel } from '../shared/status';
import { STAFF } from './role.guard';
import { AvatarStore } from './avatar-store';
import { AssistantLauncher } from '../features/assistant/assistant';

const links: { path: string; label: string; icon: IconName; roles: readonly Role[] }[] = [
  { path: '/dashboard', label: 'Resumen ejecutivo', icon: 'LayoutDashboard', roles: STAFF },
  { path: '/properties', label: 'Inmuebles', icon: 'Building2', roles: STAFF },
  { path: '/contracts', label: 'Contratos', icon: 'FileText', roles: STAFF },
  { path: '/billing', label: 'Cobranza', icon: 'Wallet', roles: STAFF },
  { path: '/reports', label: 'Reportes', icon: 'FileText', roles: STAFF },
  { path: '/expenses', label: 'Gastos', icon: 'Receipt', roles: STAFF },
  { path: '/users', label: 'Usuarios', icon: 'Users', roles: ['Admin'] },
  { path: '/audit', label: 'Auditoría', icon: 'ClipboardList', roles: ['Admin'] },
  { path: '/portal', label: 'Mi portal', icon: 'House', roles: ['Tenant'] },
];

@Component({
  selector: 'rf-shell', imports: [RouterLink, RouterLinkActive, RouterOutlet, Icon, Brand, AssistantLauncher],
  template: `
    <a class="skip-link" href="#main-content">Ir al contenido</a>
    @if (opened()) { <button type="button" class="nav-scrim" aria-label="Cerrar menú" (click)="opened.set(false)"></button> }
    <div class="shell">
      <aside class="sidebar" [class.sidebar-open]="opened()" id="sidebar">
        <div class="flex items-center justify-between"><rf-brand />
          <button type="button" class="icon-button mobile-only" aria-label="Cerrar menú" (click)="opened.set(false)"><rf-icon name="X" /></button>
        </div>
        @if (auth.profile(); as profile) {
          <div class="organization">
            <div class="organization-icon"><rf-icon name="Building2" [size]="18" /></div>
            <div class="min-w-0"><span>Organización</span><p [title]="profile.organizationName">{{ profile.organizationName }}</p></div>
          </div>
        }
        <nav aria-label="Navegación principal" class="side-nav">
          <span class="nav-caption">{{ auth.role() === 'Tenant' ? 'Cuenta' : 'Operación' }}</span>
          @for (link of menu(); track link.path) {
            <a [routerLink]="link.path" routerLinkActive="selected" ariaCurrentWhenActive="page" (click)="opened.set(false)">
              <rf-icon [name]="link.icon" [size]="19" /><span>{{ link.label }}</span>
            </a>
          }
        </nav>
        <div class="sidebar-footer">
          <button type="button" class="signout" [disabled]="leaving()" (click)="signOut()">
            <rf-icon [name]="leaving() ? 'LoaderCircle' : 'LogOut'" [class.animate-spin]="leaving()" [size]="19" /> Cerrar sesión
          </button>
        </div>
      </aside>
      <div class="shell-main">
        <header class="topbar">
          <div class="flex items-center gap-3 min-w-0">
            <button type="button" class="icon-button mobile-only" aria-label="Abrir menú" aria-controls="sidebar"
              [attr.aria-expanded]="opened()" (click)="opened.set(!opened())"><rf-icon name="Menu" /></button>
            <div class="topbar-location">
              <div class="breadcrumb">
                <rf-icon name="House" [size]="16" /><rf-icon name="ChevronRight" [size]="14" /><strong>{{ section() }}</strong>
              </div>
              <span class="topbar-organization" [title]="auth.profile()?.organizationName">{{ auth.profile()?.organizationName }}</span>
            </div>
          </div>
          @if (auth.profile(); as profile) {
            <a class="profile" routerLink="/profile" routerLinkActive="profile-selected" ariaCurrentWhenActive="page"
              [attr.aria-label]="'Mi perfil, ' + profile.fullName">
              <div class="profile-avatar" aria-hidden="true">
                @if (avatar.url(); as photo) { <img [src]="photo" alt="" /> }
                @else { {{ initials() }} }
              </div>
              <div><strong>{{ profile.fullName }}</strong><span>{{ roleTitle(profile.role) }}</span></div>
            </a>
          }
        </header>
        <main id="main-content" class="page-frame" tabindex="-1"><router-outlet /></main>
      </div>
    </div>
    @if (staff()) {
      @defer (on idle) { <rf-assistant /> }
    }
  `,
})
export class Shell {
  protected readonly auth = inject(AuthService);
  protected readonly avatar = inject(AvatarStore);
  private readonly router = inject(Router);
  protected readonly opened = signal(false);
  protected readonly leaving = signal(false);
  protected readonly section = toSignal(this.router.events.pipe(
    filter(event => event instanceof NavigationEnd),
    map(event => links.find(link => event.urlAfterRedirects.split('?')[0] === link.path)?.label ?? 'Mi perfil'),
  ), { initialValue: 'Mi perfil' });
  protected readonly roleTitle = statusLabel;
  protected readonly menu = computed(() => {
    const role = this.auth.role();
    return role ? links.filter(link => link.roles.includes(role) &&
      (link.path !== '/expenses' || this.auth.profile()?.trackExpenses)) : [];
  });
  protected readonly staff = computed(() => {
    const role = this.auth.role();
    return !!role && STAFF.includes(role);
  });
  protected readonly initials = computed(() => this.auth.profile()?.fullName.trim().split(/\s+/).slice(0, 2)
    .map(word => word[0]?.toUpperCase()).join('') ?? '');

  protected async signOut(): Promise<void> {
    this.leaving.set(true);
    try { await firstValueFrom(this.auth.logout()); }
    catch { /* The HTTP error interceptor presents the failure. */ }
    finally { this.leaving.set(false); }
  }
}

