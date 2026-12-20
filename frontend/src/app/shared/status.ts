import { Component, computed, input } from '@angular/core';
import { ChargeStatus } from '../core/api.models';

export const chargeStatuses: readonly ChargeStatus[] =
  ['Pending', 'UnderReview', 'PartiallyPaid', 'Paid', 'Rejected', 'Overdue'];

const states: Record<string, [string, string]> = {
  Available: ['Disponible', 'green'], Occupied: ['Ocupada', 'blue'], Maintenance: ['Mantenimiento', 'amber'],
  Active: ['Activo', 'green'], ExpiringSoon: ['Por vencer', 'amber'], Expired: ['Vencido', 'red'],
  Terminated: ['Terminado', 'gray'], Pending: ['Pendiente', 'amber'], UnderReview: ['En revisión', 'blue'],
  Paid: ['Pagado', 'green'], Rejected: ['Rechazado', 'red'], Overdue: ['Vencido', 'red'],
  PartiallyPaid: ['Abono parcial', 'blue'],
  Unbilled: ['Sin timbrar', 'gray'], Requested: ['Solicitada', 'blue'], Stamped: ['Timbrada', 'green'],
  Cancelled: ['Cancelada', 'red'], Created: ['Creación', 'green'], Updated: ['Actualización', 'blue'], Deleted: ['Eliminación', 'red'],
  Admin: ['Administrador', 'green'], Accountant: ['Contabilidad', 'blue'], Tenant: ['Arrendatario', 'gray'],
};

export function statusLabel(value: string): string { return states[value]?.[0] ?? value; }

@Component({
  selector: 'rf-status',
  template: '<span class="badge" [attr.data-tone]="tone()"><span></span>{{ label() }}</span>',
})
export class StatusBadge {
  readonly value = input.required<string>();
  protected readonly label = computed(() => statusLabel(this.value()));
  protected readonly tone = computed(() => states[this.value()]?.[1] ?? 'gray');
}

