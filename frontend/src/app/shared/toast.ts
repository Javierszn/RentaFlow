import { Component, Injectable, inject, signal } from '@angular/core';
import { Icon } from './icon';

interface Toast { id: number; message: string; tone: 'success' | 'error'; reference?: string }

@Injectable({ providedIn: 'root' })
export class ToastService {
  readonly items = signal<Toast[]>([]);
  private nextId = 0;

  show(message: string, tone: Toast['tone'] = 'success', reference?: string): void {
    if (this.items().some(item => item.message === message && item.tone === tone)) return;
    const id = ++this.nextId;
    this.items.update(items => [...items.slice(-3), { id, message, tone, reference }]);
    setTimeout(() => this.dismiss(id), tone === 'error' ? 9000 : 5000);
  }

  dismiss(id: number): void { this.items.update(items => items.filter(item => item.id !== id)); }
}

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

