import { Component, inject, input, output } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ApiService } from '../../core/api.service';
import { ChargeView } from '../../core/api.models';
import { LocalDatePipe, MxnPipe, PeriodPipe } from '../../shared/format';
import { Modal, StatePanel } from '../../shared/ui';
import { paymentMethodLabel } from './payment-fields';

@Component({
  selector: 'rf-payment-history', imports: [Modal, StatePanel, LocalDatePipe, MxnPipe, PeriodPipe],
  template: `
    <rf-modal title="Historial de pagos" [description]="name() + ' · ' + (charge().billingPeriod | period)"
      [wide]="true" (closed)="closed.emit()">
      @if (payments.isLoading()) { <rf-state kind="loading" title="Cargando pagos…" /> }
      @else if (payments.error()) { <rf-state kind="error" title="No se pudo cargar el historial" (retry)="payments.reload()" /> }
      @else if (payments.hasValue() && payments.value().length) {
        <div class="table-scroll"><table class="data">
          <thead><tr><th>Fecha</th><th>Método</th><th>Importe</th><th>Referencia</th><th>Notas</th></tr></thead>
          <tbody>
            @for (payment of payments.value(); track payment.id) {
              <tr><td class="whitespace-nowrap">{{ payment.paidAt | localDate }}</td><td>{{ methodLabel(payment.method) }}</td>
                <td><strong>{{ payment.amount | mxn }}</strong></td>
                <td class="break-all">{{ payment.reference ?? '—' }}</td><td class="break-words">{{ payment.notes ?? '—' }}</td></tr>
            }
          </tbody>
        </table></div>
      } @else { <rf-state title="Sin pagos registrados" /> }
    </rf-modal>
  `,
})
export class PaymentHistory {
  readonly charge = input.required<ChargeView>();
  readonly name = input.required<string>();
  readonly closed = output<void>();
  private readonly api = inject(ApiService);
  protected readonly methodLabel = paymentMethodLabel;
  protected readonly payments = rxResource({
    params: () => this.charge().id,
    stream: ({ params }) => this.api.payments(params),
  });
}

