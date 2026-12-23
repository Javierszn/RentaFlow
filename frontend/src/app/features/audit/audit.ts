import { Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { AuditView } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { LocalDatePipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { StatusBadge, statusLabel } from '../../shared/status';
import { Modal, Pager, StatePanel } from '../../shared/ui';

const entities: Record<string, string> = {
  Contract: 'Contrato', RentCharge: 'Cargo', ChargePayment: 'Pago', Invoice: 'Factura',
  Expense: 'Gasto', Organization: 'Organización',
};
const fields: Record<string, string> = {
  Status: 'Estatus', UnitId: 'Unidad', LeaseTenantId: 'Arrendatario', ContractId: 'Contrato', RentChargeId: 'Cargo',
  StartDate: 'Inicio', EndDate: 'Fin', TerminatedOn: 'Terminación', MonthlyRent: 'Renta mensual',
  PaymentDueDay: 'Día de pago', LateFeeType: 'Tipo de mora', LateFeeValue: 'Valor de mora',
  SecurityDeposit: 'Depósito', BillingPeriod: 'Periodo', DueDate: 'Vencimiento', BaseRentAmount: 'Renta base',
  MaintenanceFee: 'Mantenimiento', MaintenanceAmount: 'Mantenimiento', LateFeeAmount: 'Mora', TotalAmount: 'Total',
  ReceiptUploadedAt: 'Comprobante recibido', PaidAt: 'Fecha de pago', ReviewedByUserId: 'Revisado por',
  RejectionReason: 'Motivo de rechazo', FiscalUuid: 'UUID fiscal', StampedAt: 'Timbrado', Series: 'Serie', Folio: 'Folio',
  ReceiptFileKey: 'Archivo del comprobante', XmlFileKey: 'Archivo XML', PdfFileKey: 'Recibo PDF',
  OrganizationId: 'Organización', Id: 'Identificador',
  Amount: 'Importe', Method: 'Método', Reference: 'Referencia', Notes: 'Notas', RecordedByUserId: 'Registrado por',
  PaidAmount: 'Total abonado', LastPaymentAt: 'Último pago',
  Kind: 'Tipo de cargo', Concept: 'Concepto', Description: 'Descripción', Category: 'Categoría',
  ExpenseDate: 'Fecha del gasto', PropertyId: 'Propiedad', RenewedFromId: 'Contrato anterior',
  TrackExpenses: 'Control de gastos', TaxId: 'RFC', Name: 'Nombre', ContactWhatsApp: 'WhatsApp de administración',
};
const statuses: Record<string, string[]> = {
  Contract: ['Active', 'ExpiringSoon', 'Expired', 'Terminated'],
  RentCharge: ['Pending', 'UnderReview', 'Paid', 'Rejected', 'Overdue', 'PartiallyPaid'],
  Invoice: ['Unbilled', 'Requested', 'Stamped', 'Cancelled'],
};

function values(value: string | null): Record<string, unknown> {
  if (!value) return {};
  try {
    const data: unknown = JSON.parse(value);
    return data && typeof data === 'object' && !Array.isArray(data) ? data as Record<string, unknown> : {};
  } catch { return {}; }
}

function displayValue(entity: string, key: string, value: unknown): string {
  if (value === null || value === undefined) return '—';
  if (key === 'Status' && typeof value === 'number') return statusLabel(statuses[entity]?.[value] ?? String(value));
  if (key === 'LateFeeType' && typeof value === 'number') return value === 0 ? 'Monto fijo' : 'Porcentaje';
  if (key === 'Kind' && typeof value === 'number') return value === 0 ? 'Renta mensual' : 'Extraordinario';
  if (key === 'Category' && typeof value === 'number') {
    return ['Mantenimiento', 'Servicios', 'Vigilancia', 'Limpieza', 'Impuestos', 'Otro'][value] ?? String(value);
  }
  if (key === 'Method' && typeof value === 'number') return ['Transferencia', 'Efectivo', 'Tarjeta', 'Cheque'][value] ?? String(value);
  return typeof value === 'object' ? JSON.stringify(value) : String(value);
}

@Component({
  selector: 'rf-audit', imports: [Icon, LocalDatePipe, StatusBadge, StatePanel, Pager, Modal], templateUrl: './audit.html',
})
export class AuditPage {
  private readonly api = inject(ApiService);
  protected readonly page = signal(1);
  protected readonly size = 20;
  protected readonly entityId = signal('');
  protected readonly filterError = signal('');
  protected readonly selected = signal<AuditView | null>(null);
  protected readonly entities = entities;
  protected readonly entries = rxResource({
    params: () => ({ page: this.page(), entityId: this.entityId() }),
    stream: ({ params }) => this.api.audit(params.page, this.size, params.entityId),
  });
  protected readonly users = rxResource({ stream: () => this.api.users() });
  protected readonly userMap = computed(() => new Map((this.users.hasValue() ? this.users.value() : [])
    .map(user => [user.id, user.fullName])));
  protected readonly diff = computed(() => {
    const audit = this.selected();
    if (!audit) return [];
    const oldValues = values(audit.oldValuesJson);
    const newValues = values(audit.newValuesJson);
    return [...new Set([...Object.keys(oldValues), ...Object.keys(newValues)])]
      .filter(key => audit.action === 'Created' || JSON.stringify(oldValues[key]) !== JSON.stringify(newValues[key]))
      .map(key => ({
        key, label: fields[key] ?? key, before: displayValue(audit.entityName, key, oldValues[key]),
        after: displayValue(audit.entityName, key, newValues[key]),
      }));
  });

  protected filter(value: string): void {
    const id = value.trim();
    if (id && !/^[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12}$/i.test(id)) {
      this.filterError.set('Introduce un identificador de entidad válido.'); return;
    }
    this.filterError.set('');
    this.page.set(1);
    this.entityId.set(id);
  }

  protected user(id: string | null): string { return id ? this.userMap().get(id) ?? id : 'Sistema'; }
}

