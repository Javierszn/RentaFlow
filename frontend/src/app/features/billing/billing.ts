import { Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { ChargeView, InvoiceView } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { download, LocalDatePipe, mexicoToday, MxnPipe, PeriodPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { StatusBadge, statusLabel } from '../../shared/status';
import { ToastService } from '../../shared/toast';
import { Modal, Pager, StatePanel } from '../../shared/ui';
import { InvoicePanel } from './invoice-panel';
import { ReceiptReview } from './receipt-review';

@Component({
  selector: 'rf-billing', imports: [Icon, StatePanel, Modal, Pager, StatusBadge, MxnPipe, LocalDatePipe,
    PeriodPipe, InvoicePanel, ReceiptReview],
  templateUrl: './billing.html',
})
export class BillingPage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  protected readonly options = ['Pending', 'UnderReview', 'Paid', 'Rejected', 'Overdue'];
  protected readonly statusLabel = statusLabel;
  protected readonly month = signal(mexicoToday().slice(0, 7));
  protected readonly status = signal('');
  protected readonly page = signal(1);
  protected readonly pageSize = 15;
  protected readonly review = signal<ChargeView | null>(null);
  protected readonly invoice = signal<InvoiceView | null>(null);
  protected readonly reminder = signal<string | null>(null);
  protected readonly pending = signal('');
  protected readonly charges = rxResource({ params: () => this.month(), stream: ({ params }) => this.api.charges(params) });
  protected readonly contracts = rxResource({ stream: () => this.api.contracts() });
  protected readonly contractMap = computed(() => new Map((this.contracts.hasValue() ? this.contracts.value() : [])
    .map(contract => [contract.id, contract])));
  protected readonly filtered = computed(() => (this.charges.hasValue() ? this.charges.value() : [])
    .filter(row => !this.status() || row.status === this.status()));
  protected readonly visible = computed(() =>
    this.filtered().slice((this.page() - 1) * this.pageSize, this.page() * this.pageSize));

  protected setMonth(value: string): void {
    if (/^\d{4}-\d{2}$/.test(value)) { this.month.set(value); this.page.set(1); }
  }

  protected refresh(success: boolean): void {
    if (success) this.review.set(null);
    this.page.set(1);
    this.charges.reload();
  }

  protected async perform(id: string, action: 'pdf' | 'invoice' | 'whatsapp'): Promise<void> {
    this.pending.set(id);
    try {
      switch (action) {
        case 'pdf':
          download(await firstValueFrom(this.api.paymentPdf(id)), 'recibo.pdf'); break;
        case 'invoice':
          this.invoice.set(await firstValueFrom(this.api.issueInvoice(id))); break;
        case 'whatsapp': {
          const result = await firstValueFrom(this.api.whatsApp(id));
          const url = new URL(result.url);
          if (url.origin === 'https://wa.me' && /^\/\d+$/.test(url.pathname)) this.reminder.set(url.href);
          else this.toast.show('El enlace de WhatsApp no es válido.', 'error');
          break;
        }
      }
    } catch { /* Reported by the interceptor. */ }
    finally { this.pending.set(''); }
  }
}

