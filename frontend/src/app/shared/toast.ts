import { Injectable, signal } from '@angular/core';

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

