import { Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { ChargeDateField, ChargeFilters, ChargeReportFormat, ChargeStatus } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { download, LocalDatePipe, mexicoToday, MxnPipe, PeriodPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { chargeStatuses, StatusBadge, statusLabel } from '../../shared/status';
import { KpiCard, Pager, StatePanel } from '../../shared/ui';
import { rangeForPreset, ReportPreset } from './report-range';

const presets: ReadonlyArray<{ value: ReportPreset; label: string }> = [
  { value: 'today', label: 'Hoy' }, { value: 'yesterday', label: 'Ayer' },
  { value: 'week', label: 'Últimos 7 días' }, { value: 'month', label: 'Este mes' },
  { value: 'lastMonth', label: 'Mes pasado' }, { value: 'custom', label: 'Rango personalizado' },
  { value: 'all', label: 'Todos (histórico)' },
];

const dateFields: ReadonlyArray<{ value: ChargeDateField; label: string }> = [
  { value: 'dueDate', label: 'Vencimiento' }, { value: 'paidAt', label: 'Fecha de pago' },
  { value: 'billingPeriod', label: 'Periodo' },
];

const formats: ReadonlyArray<{ value: ChargeReportFormat; label: string }> = [
  { value: 'xlsx', label: 'Descargar Excel (.xlsx)' }, { value: 'csv', label: 'Descargar CSV' },
  { value: 'pdf', label: 'Descargar PDF' },
];

@Component({
  selector: 'rf-reports', imports: [Icon, KpiCard, Pager, StatePanel, StatusBadge, LocalDatePipe, MxnPipe, PeriodPipe],
  templateUrl: './reports.html',
})
export class ReportsPage {
  private readonly api = inject(ApiService);
  private readonly today = mexicoToday();
  private readonly initialRange = rangeForPreset('month', this.today);
  protected readonly presets = presets;
  protected readonly dateFields = dateFields;
  protected readonly formats = formats;
  protected readonly statuses = chargeStatuses;
  protected readonly statusLabel = statusLabel;
  protected readonly preset = signal<ReportPreset>('month');
  protected readonly from = signal(this.initialRange.from);
  protected readonly to = signal(this.initialRange.to);
  protected readonly propertyId = signal('');
  protected readonly status = signal<ChargeStatus | undefined>(undefined);
  protected readonly dateField = signal<ChargeDateField>('dueDate');
  protected readonly page = signal(1);
  protected readonly size = 20;
  protected readonly exporting = signal<ChargeReportFormat | null>(null);
  protected readonly properties = rxResource({ stream: () => this.api.properties() });
  protected readonly rangeIssue = computed(() => {
    if (this.preset() === 'custom' && !this.from() && !this.to()) return 'Selecciona al menos una fecha.';
    if ([this.from(), this.to()].some(date => date && (date < '1900-01-01' || date > '9998-12-31'))) {
      return 'Selecciona fechas entre 1900 y 9998.';
    }
    return this.from() && this.to() && this.from() > this.to() ? 'La fecha final debe ser igual o posterior a la inicial.' : '';
  });

  private readonly filters = computed<ChargeFilters | undefined>(() => this.rangeIssue() ? undefined : ({
    from: this.from() || undefined, to: this.to() || undefined, dateField: this.dateField(),
    propertyId: this.propertyId() || undefined, status: this.status(),
  }));
  protected readonly report = rxResource({
    params: () => {
      const filter = this.filters();
      return filter ? { filter, page: this.page() } : undefined;
    },
    stream: ({ params }) => this.api.chargeReport(params.filter, params.page, this.size),
  });

  protected choose(value: ReportPreset): void {
    this.preset.set(value);
    if (value !== 'custom') {
      const range = rangeForPreset(value, mexicoToday());
      this.from.set(range.from);
      this.to.set(range.to);
    }
    this.page.set(1);
  }

  protected setStatus(value: string): void {
    this.status.set(this.statuses.find(status => status === value));
    this.page.set(1);
  }

  protected setDateField(value: string): void {
    this.dateField.set(this.dateFields.find(field => field.value === value)?.value ?? 'dueDate');
    this.page.set(1);
  }

  protected async export(format: ChargeReportFormat): Promise<void> {
    const filter = this.filters();
    if (!filter || this.exporting()) return;
    this.exporting.set(format);
    try {
      download(await firstValueFrom(this.api.exportCharges(filter, format)), 'corte-cargos.' + format);
    } catch { /* Reported by the interceptor. */ }
    finally { this.exporting.set(null); }
  }
}

