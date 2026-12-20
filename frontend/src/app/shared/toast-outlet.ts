import { Component, inject } from '@angular/core';
import { Icon } from './icon';
import { ToastService } from './toast';

@Component({
  selector: 'rf-toasts', imports: [Icon],
  template: `
    <section class="toasts" aria-label="Notificaciones" aria-live="polite">
      @for (item of toast.items(); track item.id) {
        <div class="toast" [attr.data-tone]="item.tone">
          <rf-icon [name]="item.tone === 'success' ? 'Check' : 'CircleAlert'" [size]="20" />
          <div class="flex-1"><p>{{ item.message }}</p>@if (item.reference) { <small>Referencia {{ item.reference }}</small> }</div>
          <button type="button" class="icon-button" aria-label="Cerrar notificación" (click)="toast.dismiss(item.id)"><rf-icon name="X" [size]="16" /></button>
        </div>
      }
    </section>
  `,
})
export class ToastOutlet {
  protected readonly toast = inject(ToastService);
}
