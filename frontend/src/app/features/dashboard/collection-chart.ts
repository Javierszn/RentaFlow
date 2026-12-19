import { Component, computed, input } from '@angular/core';
import { CollectionMonth } from '../../core/api.models';
import { MxnPipe, PeriodPipe } from '../../shared/format';

const currencyAxis = new Intl.NumberFormat('es-MX', { maximumFractionDigits: 1, notation: 'compact' });
const monthAxis = new Intl.DateTimeFormat('es-MX', { month: 'short', timeZone: 'UTC' });
const chartHeight = 176;
const baseline = 194;

@Component({
  selector: 'rf-collection-chart', imports: [MxnPipe, PeriodPipe],
  template: `
    <div class="legend" aria-hidden="true">
      <span><i style="background:#2b7957"></i>Cobrado</span>
      <span><i style="background:#a5c9b3"></i>Pendiente</span>
      <span><i style="background:#da995d"></i>Vencido</span>
    </div>
    <div class="px-2 sm:px-4">
      <svg viewBox="0 0 620 230" class="chart-svg" role="img" aria-label="Cobranza por mes, en pesos mexicanos">
        @for (tick of grid(); track tick.y) {
          <line x1="66" x2="600" [attr.y1]="tick.y" [attr.y2]="tick.y" stroke="#e5ede6" stroke-dasharray="3 4" />
          <text x="59" [attr.y]="tick.y + 4" text-anchor="end" font-size="13" fill="#5a7365">{{ tick.label }}</text>
        }
        @for (bar of bars(); track bar.month) {
          <g>
            <title>{{ bar.month | period }} · Cobrado {{ bar.collectedAmount | mxn }} · Pendiente {{ bar.pendingAmount | mxn }} · Vencido {{ bar.overdueAmount | mxn }}</title>
            <rect [attr.x]="bar.x" [attr.y]="bar.yPaid" width="33" [attr.height]="bar.paid" rx="4" fill="#2b7957" />
            <rect [attr.x]="bar.x" [attr.y]="bar.yPending" width="33" [attr.height]="bar.pending" rx="4" fill="#a5c9b3" />
            <rect [attr.x]="bar.x" [attr.y]="bar.yOverdue" width="33" [attr.height]="bar.overdue" rx="4" fill="#da995d" />
            <text [attr.x]="bar.x + 16.5" y="218" text-anchor="middle" font-size="13" fill="#4f6b59">{{ bar.label }}</text>
          </g>
        }
      </svg>
    </div>
    <details class="px-5 pb-3 text-xs font-bold text-muted">
      <summary class="cursor-pointer w-fit">Ver datos de la gráfica</summary>
      <div class="table-scroll mt-2"><table class="data">
        <thead><tr><th>Periodo</th><th>Cobrado</th><th>Pendiente</th><th>Vencido</th></tr></thead>
        <tbody>
          @for (month of series(); track month.month) {
            <tr><td>{{ month.month | period }}</td><td>{{ month.collectedAmount | mxn }}</td><td>{{ month.pendingAmount | mxn }}</td><td>{{ month.overdueAmount | mxn }}</td></tr>
          }
        </tbody>
      </table></div>
    </details>
  `,
})
export class CollectionChart {
  readonly series = input.required<CollectionMonth[]>();
  private readonly step = computed(() => {
    const max = Math.max(1000, ...this.series().map(x => x.collectedAmount + x.pendingAmount + x.overdueAmount));
    const scale = 10 ** Math.floor(Math.log10(max / 4));
    return scale * ([1, 2, 2.5, 5, 10].find(value => value * scale >= max / 4) ?? 10);
  });
  protected readonly grid = computed(() => Array.from({ length: 5 }, (_, index) => ({
    y: baseline - index * chartHeight / 4, label: '$' + currencyAxis.format(index * this.step()),
  })));
  protected readonly bars = computed(() => this.series().map((item, index) => {
    const ratio = chartHeight / (this.step() * 4);
    const paid = item.collectedAmount * ratio;
    const pending = item.pendingAmount * ratio;
    const overdue = item.overdueAmount * ratio;
    return { ...item, x: 94 + index * 86, paid, pending, overdue,
      yPaid: baseline - paid, yPending: baseline - paid - pending, yOverdue: baseline - paid - pending - overdue,
      label: monthAxis.format(new Date(item.month + '-01T12:00:00Z')).replace('.', '') };
  }));
}

