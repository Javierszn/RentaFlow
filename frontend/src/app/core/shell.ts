import { afterNextRender, Component, computed, ElementRef, inject, Injector, signal, viewChild } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { firstValueFrom } from 'rxjs';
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
    @if (opened()) { <button type="button" class="nav-scrim" aria-label="Cerrar menú" tabindex="-1" (click)="closeMenu()"></button> }
    <div class="shell">
      <aside class="sidebar" [class.sidebar-open]="opened()" id="sidebar" (keydown.escape)="closeMenu()">
        <div class="sidebar-brand flex items-center justify-between"><rf-brand />
          <button #menuClose type="button" class="icon-button mobile-only" aria-label="Cerrar menú" (click)="closeMenu()"><rf-icon name="X" /></button>
        </div>
        @if (auth.profile(); as profile) {
          <div class="organization">
            <div class="organization-icon"><rf-icon name="Building2" [size]="18" /></div>
            <div class="min-w-0"><span>Organización</span><p [title]="profile.organizationName">{{ profile.organizationName }}</p></div>
          </div>
        }
        <nav aria-label="Navegación principal" class="side-nav">
          @for (link of menu(); track link.path) {
            <a [routerLink]="link.path" routerLinkActive="selected" ariaCurrentWhenActive="page" (click)="closeMenu()">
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
            <button #menuButton type="button" class="icon-button mobile-only" aria-label="Abrir menú" aria-controls="sidebar"
              [attr.aria-expanded]="opened()" (click)="openMenu()"><rf-icon name="Menu" /></button>
            <div class="topbar-location">
              <span>Organización</span>
              <strong class="topbar-organization" [title]="auth.profile()?.organizationName">{{ auth.profile()?.organizationName }}</strong>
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
  private readonly injector = inject(Injector);
  private readonly menuButton = viewChild<ElementRef<HTMLButtonElement>>('menuButton');
  private readonly menuClose = viewChild<ElementRef<HTMLButtonElement>>('menuClose');
  protected readonly opened = signal(false);
  protected readonly leaving = signal(false);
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

  protected openMenu(): void {
    this.opened.set(true);
    afterNextRender(() => this.menuClose()?.nativeElement.focus(), { injector: this.injector });
  }

  protected closeMenu(): void {
    if (!this.opened()) return;
    this.opened.set(false);
    this.menuButton()?.nativeElement.focus();
  }

  protected async signOut(): Promise<void> {
    this.leaving.set(true);
    try { await firstValueFrom(this.auth.logout()); }
    catch { /* The HTTP error interceptor presents the failure. */ }
    finally { this.leaving.set(false); }
  }
}

