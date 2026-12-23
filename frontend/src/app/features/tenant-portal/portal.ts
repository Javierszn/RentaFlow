import { HttpEventType } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter, firstValueFrom, tap } from 'rxjs';
import { ChargeView } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/error.interceptor';
import { download, LocalDatePipe, mexicoToday, MxnPipe, PeriodPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { StatusBadge } from '../../shared/status';
import { ToastService } from '../../shared/toast';
import { Modal, StatePanel } from '../../shared/ui';
import { InvoicePanel } from '../billing/invoice-panel';

const mimeTypes: Record<string, string> = { pdf: 'application/pdf', jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png' };

@Component({
  selector: 'rf-portal', imports: [Icon, LocalDatePipe, MxnPipe, PeriodPipe, StatePanel, StatusBadge, Modal, InvoicePanel],
  templateUrl: './portal.html',
})
export class PortalPage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly destroy = inject(DestroyRef);
  protected readonly auth = inject(AuthService);
  private readonly session = rxResource({ stream: () => this.auth.session() });
  protected readonly administrationWhatsApp = computed(() => {
    const phone = this.session.hasValue() ? this.session.value().contactWhatsApp : null;
    return phone && /^52[0-9]{10}$/.test(phone) ? 'https://wa.me/' + phone : null;
  });
  private readonly today = mexicoToday();
  protected readonly month = signal(this.today.slice(0, 7));
  protected readonly contracts = rxResource({ stream: () => this.api.contracts() });
  protected readonly charges = rxResource({ params: () => this.month(), stream: ({ params }) => this.api.charges(params || undefined) });
  protected readonly contractMap = computed(() => new Map((this.contracts.hasValue() ? this.contracts.value() : [])
    .map(contract => [contract.id, contract])));
  protected readonly active = computed(() => {
    const contracts = [...this.contractMap().values()];
    const renewed = new Set(contracts.map(contract => contract.renewedFromId));
    return contracts.filter(contract =>
      (contract.status === 'Active' || contract.status === 'ExpiringSoon' ||
        (contract.status === 'Terminated' && renewed.has(contract.id))) &&
      contract.startDate <= this.today && (contract.terminatedOn ?? contract.endDate) >= this.today);
  });
  protected readonly currentRange = computed(() => this.charges.hasValue() ? this.charges.value() : []);
  protected readonly balance = computed(() => this.currentRange()
    .reduce((total, charge) => total + charge.balanceRemaining, 0));
  protected readonly uploadFor = signal<ChargeView | null>(null);
  protected readonly file = signal<File | null>(null);
  protected readonly fileError = signal('');
  protected readonly progress = signal<number | null>(null);
  protected readonly uploading = signal(false);
  protected readonly invoiceFor = signal<string | null>(null);
  protected readonly downloading = signal<readonly string[]>([]);

  protected setMonth(value: string): void {
    if (!value || /^\d{4}-\d{2}$/.test(value)) this.month.set(value);
  }

  protected startUpload(charge: ChargeView): void {
    this.file.set(null);
    this.fileError.set('');
    this.progress.set(null);
    this.uploadFor.set(charge);
  }

  protected selectFile(input: HTMLInputElement): void {
    const file = input.files?.item(0) ?? null;
    this.file.set(null);
    this.fileError.set('');
    if (!file) return;
    const extension = file.name.split('.').pop()?.toLowerCase() ?? '';
    if (!mimeTypes[extension] || (file.type && file.type !== mimeTypes[extension])) {
      this.fileError.set('Selecciona un PDF o una imagen JPG o PNG.');
    } else if (file.size < 1 || file.size > 5 * 1024 * 1024) {
      this.fileError.set('El comprobante debe pesar entre 1 byte y 5 MB.');
    } else {
      this.file.set(file);
      return;
    }
    input.value = '';
  }

  protected async submit(charge: ChargeView): Promise<void> {
    const file = this.file();
    if (!file || this.uploading()) return;
    this.uploading.set(true);
    this.progress.set(null);
    this.fileError.set('');
    try {
      await firstValueFrom(this.api.upload(charge.id, file).pipe(
        takeUntilDestroyed(this.destroy),
        tap(event => {
          if (event.type === HttpEventType.UploadProgress && event.total) {
            this.progress.set(Math.min(100, Math.round(event.loaded * 100 / event.total)));
          }
        }),
        filter(event => event.type === HttpEventType.Response),
      ));
      this.toast.show('Comprobante enviado. El pago está en revisión.');
      this.uploadFor.set(null);
      this.charges.reload();
    } catch (error) {
      if (!this.destroy.destroyed) this.fileError.set((await errorMessage(error)).message);
    }
    finally { this.uploading.set(false); }
  }

  protected async getPdf(id: string): Promise<void> {
    if (this.downloading().includes(id)) return;
    this.downloading.update(ids => [...ids, id]);
    try { download(await firstValueFrom(this.api.paymentPdf(id)), 'recibo.pdf'); }
    catch { /* Reported by the interceptor. */ }
    finally { this.downloading.update(ids => ids.filter(current => current !== id)); }
  }
}

