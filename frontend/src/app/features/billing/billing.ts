import { Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { ChargeStatus, ChargeView, InvoiceView } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { download, LocalDatePipe, mexicoToday, MxnPipe, PeriodPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { chargeStatuses, StatusBadge, statusLabel } from '../../shared/status';
import { ToastService } from '../../shared/toast';
import { Modal, Pager, StatePanel } from '../../shared/ui';
import { InvoicePanel } from './invoice-panel';
import { ReceiptReview } from './receipt-review';
import { PaymentEditor } from './payment-editor';
import { PaymentHistory } from './payment-history';
import { ChargeEditor } from './charge-editor';

type BillingAction = 'pdf' | 'invoice' | 'whatsapp';

@Component({
  selector: 'rf-billing', imports: [Icon, StatePanel, Modal, Pager, StatusBadge, MxnPipe, LocalDatePipe,
    PeriodPipe, InvoicePanel, ReceiptReview, PaymentEditor, PaymentHistory, ChargeEditor],
  templateUrl: './billing.html',
})
export class BillingPage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  protected readonly options = chargeStatuses;
  protected readonly statusLabel = statusLabel;
  protected readonly month = signal(mexicoToday().slice(0, 7));
  protected readonly status = signal<ChargeStatus | ''>('');
  protected readonly page = signal(1);
  protected readonly pageSize = 15;
  protected readonly review = signal<ChargeView | null>(null);
  protected readonly payment = signal<ChargeView | null>(null);
  protected readonly history = signal<ChargeView | null>(null);
  protected readonly invoice = signal<InvoiceView | null>(null);
  protected readonly reminder = signal<string | null>(null);
  protected readonly pending = signal<readonly { id: string; action: BillingAction }[]>([]);
  protected readonly chargeEditor = signal<'extraordinary' | ChargeView | null>(null);
  private readonly today = mexicoToday();
  protected readonly charges = rxResource({
    params: () => ({ month: this.month(), status: this.status() || undefined }),
    stream: ({ params }) => this.api.charges(params.month, { status: params.status }),
  });
  protected readonly contracts = rxResource({ stream: () => this.api.contracts() });
  protected readonly contractMap = computed(() => new Map((this.contracts.hasValue() ? this.contracts.value() : [])
    .map(contract => [contract.id, contract])));
  protected readonly filtered = computed(() => this.charges.hasValue() ? this.charges.value() : []);
  protected readonly visible = computed(() =>
    this.filtered().slice((this.page() - 1) * this.pageSize, this.page() * this.pageSize));

  protected setMonth(value: string): void {
    if (/^\d{4}-\d{2}$/.test(value)) { this.month.set(value); this.page.set(1); }
  }

  protected setStatus(value: string): void {
    this.status.set(this.options.find(option => option === value) ?? '');
    this.page.set(1);
  }

  protected refresh(success: boolean): void {
    if (success) this.review.set(null);
    this.page.set(1);
    this.charges.reload();
  }

  protected paymentChanged(success: boolean): void {
    if (success) this.payment.set(null);
    this.page.set(1);
    this.charges.reload();
  }

  protected chargeSaved(charge: ChargeView): void {
    this.chargeEditor.set(null);
    this.month.set(charge.billingPeriod);
    this.status.set('');
    this.page.set(1);
    this.charges.reload();
  }

  protected canApplyLateFee(charge: ChargeView): boolean {
    return charge.balanceRemaining > 0 && charge.lateFeeAmount === 0 && charge.dueDate < this.today &&
      charge.status !== 'UnderReview' && charge.status !== 'Paid';
  }

  protected working(id: string, action: BillingAction): boolean {
    return this.pending().some(item => item.id === id && item.action === action);
  }

  protected async perform(id: string, action: BillingAction): Promise<void> {
    if (this.working(id, action)) return;
    const operation = { id, action };
    this.pending.update(items => [...items, operation]);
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
    finally { this.pending.update(items => items.filter(item => item !== operation)); }
  }
}

