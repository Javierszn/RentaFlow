import { Component, inject, input, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { InvoiceView } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { download, LocalDatePipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { StatusBadge } from '../../shared/status';
import { Modal, StatePanel } from '../../shared/ui';

@Component({
  selector: 'rf-invoice-panel', imports: [Icon, LocalDatePipe, StatusBadge, Modal, StatePanel],
  template: `
    <rf-modal title="Factura CFDI" description="Timbrado simulado. Sin validez fiscal." (closed)="closed.emit()">
      @if (invoice(); as value) {
        <div class="space-y-3">
          <rf-status [value]="value.status" />
          <dl class="space-y-3">
            <div><dt class="text-xs text-muted">UUID fiscal</dt><dd class="text-sm font-extrabold break-all">{{ value.fiscalUuid ?? '—' }}</dd></div>
            <div><dt class="text-xs text-muted">Serie y folio</dt><dd class="text-sm font-extrabold break-all">{{ value.series ?? '—' }} {{ value.folio ?? '' }}</dd></div>
            <div><dt class="text-xs text-muted">Fecha de timbrado</dt><dd class="text-sm font-extrabold">{{ value.stampedAt | localDate:true }}</dd></div>
          </dl>
          @if (value.status === 'Stamped') {
            <button class="btn btn-secondary" type="button" [disabled]="downloading()" (click)="getXml()"><rf-icon name="ArrowDownToLine" [size]="16" />Descargar XML</button>
          }
        </div>
      } @else if (lookup.error()) {
        <rf-state kind="error" title="No se pudo consultar el CFDI" (retry)="lookup.reload()" />
      } @else if (lookup.isLoading()) {
        <rf-state kind="loading" title="Consultando el CFDI…" />
      } @else { <rf-state title="Factura sin timbrar" detail="Todavía no hay una factura emitida para este cargo." /> }
    </rf-modal>
  `,
})
export class InvoicePanel {
  readonly chargeId = input.required<string>();
  readonly stamped = input<InvoiceView>();
  readonly closed = output<void>();
  private readonly api = inject(ApiService);
  protected readonly downloading = signal(false);
  protected readonly lookup = rxResource({
    params: () => this.stamped() ? undefined : this.chargeId(),
    stream: ({ params }) => this.api.invoice(params),
  });

  protected invoice(): InvoiceView | null | undefined {
    return this.stamped() ?? (this.lookup.hasValue() ? this.lookup.value() : null);
  }

  protected async getXml(): Promise<void> {
    this.downloading.set(true);
    try { download(await firstValueFrom(this.api.invoiceXml(this.chargeId())), 'cfdi-demo.xml'); }
    catch { /* Reported by the interceptor. */ }
    finally { this.downloading.set(false); }
  }
}

