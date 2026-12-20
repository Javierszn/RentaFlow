import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService, homeFor } from '../../core/auth.service';
import { Icon } from '../../shared/icon';
import { Brand } from '../../shared/ui';

@Component({
  selector: 'rf-not-found', imports: [Brand, Icon, RouterLink],
  template: `
    <main class="grid min-h-dvh place-items-center px-4 py-10">
      <section class="panel w-full max-w-[450px] px-8 py-10 text-center" aria-labelledby="missing-title">
        <rf-brand />
        <div class="mt-8 text-sm font-extrabold text-leaf">Error 404</div>
        <h1 id="missing-title" class="mt-2 text-2xl font-extrabold tracking-tight">Página no encontrada</h1>
        <p class="mt-3 text-sm text-muted">La dirección que abriste no está disponible.</p>
        <a class="btn btn-primary mt-6" [routerLink]="home()">{{ homeLabel() }}<rf-icon name="ArrowRight" [size]="16" /></a>
      </section>
    </main>
  `,
})
export class NotFoundPage {
  private readonly auth = inject(AuthService);
  protected readonly home = computed(() => homeFor(this.auth.role()));
  protected readonly homeLabel = computed(() => this.auth.role() === 'Tenant' ? 'Volver a Mi portal'
    : this.auth.role() ? 'Volver al dashboard' : 'Ir a iniciar sesión');
}

