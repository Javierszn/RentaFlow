import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { rxResource, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ContractView, LateFeeType } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/error.interceptor';
import { LocalDatePipe, mexicoToday, MxnPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { StatusBadge, statusLabel } from '../../shared/status';
import { ToastService } from '../../shared/toast';
import { ConfirmDialog, Modal, Pager, StatePanel } from '../../shared/ui';
import { RenewalEditor } from './renewal-editor';

const decimalAmount: ValidatorFn = control => {
  const value: unknown = control.value;
  return typeof value === 'number' && Math.round(value * 100) / 100 === value
    ? null
    : { decimalAmount: true };
};
const amount = (minimum = 0) =>
  [Validators.required, Validators.min(minimum), Validators.max(9_999_999_999_999.99), decimalAmount];
const wholeDay: ValidatorFn = control => Number.isInteger(control.value) ? null : { wholeDay: true };

@Component({
  selector: 'rf-contract-editor', imports: [Modal, ReactiveFormsModule],
  templateUrl: './contract-editor.html',
})
export class ContractEditor implements OnInit {
  readonly contract = input<ContractView>();
  readonly closed = output<void>();
  readonly saved = output<void>();
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly today = mexicoToday();
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly form = this.fb.group({
    propertyId: ['', Validators.required], unitId: ['', Validators.required], leaseTenantId: ['', Validators.required],
    startDate: [this.today, Validators.required], endDate: ['', Validators.required],
    monthlyRent: [0, amount(.01)], maintenanceFee: [0, amount()],
    paymentDueDay: [5, [Validators.required, Validators.min(1), Validators.max(28), wholeDay]],
    lateFeeType: this.fb.control<LateFeeType>('Fixed'),
    lateFeeValue: [0, amount()], securityDeposit: [0, amount()],
  });
  private readonly propertyId = toSignal(this.form.controls.propertyId.valueChanges, { initialValue: '' });
  protected readonly properties = rxResource({
    params: () => this.contract() ? undefined : true, stream: () => this.api.properties(),
  });
  protected readonly tenants = rxResource({
    params: () => this.contract() ? undefined : true, stream: () => this.api.tenants(),
  });
  protected readonly units = rxResource({
    params: () => this.contract() ? undefined : this.propertyId() || undefined,
    stream: ({ params }) => this.api.units(params),
  });
  protected readonly available = computed(() => (this.units.hasValue() ? this.units.value() : [])
    .filter(unit => unit.status === 'Available'));

  ngOnInit(): void {
    const contract = this.contract();
    if (contract) this.form.patchValue({ ...contract, ...contract.terms });
  }

  protected useUnit(id: string): void {
    const unit = this.available().find(item => item.id === id);
    if (unit) this.form.patchValue({
      monthlyRent: unit.baseMonthlyRent, maintenanceFee: unit.defaultMaintenanceFee,
      securityDeposit: unit.baseMonthlyRent,
    });
  }

  protected async submit(): Promise<void> {
    if (this.busy()) return;
    const contract = this.contract();
    const { unitId, leaseTenantId, startDate, endDate, monthlyRent, maintenanceFee,
      paymentDueDay, lateFeeType, lateFeeValue, securityDeposit } = this.form.getRawValue();
    if (this.form.invalid) {
      this.error.set('Revisa los campos obligatorios. Usa hasta dos decimales en los importes y un día entero entre 1 y 28.'); return;
    }
    if (!contract) {
      if (!this.available().some(unit => unit.id === unitId)) {
        this.error.set('Selecciona una unidad disponible.'); return;
      }
      if (endDate < startDate || endDate < this.today) {
        this.error.set('El fin debe ser igual o posterior al inicio y a la fecha actual.'); return;
      }
    }
    if (lateFeeType === 'Percentage' && lateFeeValue > 100) { this.error.set('El porcentaje de mora debe estar entre 0 y 100.'); return; }
    this.busy.set(true);
    this.error.set('');
    const terms = { monthlyRent, maintenanceFee, paymentDueDay, lateFeeType, lateFeeValue, securityDeposit };
    try {
      await firstValueFrom(contract
        ? this.api.changeContractTerms(contract.id, terms)
        : this.api.createContract({ unitId, leaseTenantId, startDate, endDate, terms }));
      this.toast.show(contract ? 'Condiciones del contrato actualizadas.' : 'Contrato registrado.');
      this.saved.emit();
    } catch (error) { this.error.set((await errorMessage(error)).message); }
    finally { this.busy.set(false); }
  }
}

@Component({
  selector: 'rf-contracts', imports: [Icon, StatusBadge, StatePanel, Pager, LocalDatePipe, MxnPipe, ContractEditor, ConfirmDialog, RenewalEditor],
  templateUrl: './contracts.html',
})
export class ContractsPage {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly toast = inject(ToastService);
  protected readonly admin = computed(() => this.auth.role() === 'Admin');
  protected readonly contracts = rxResource({ stream: () => this.api.contracts() });
  protected readonly options = ['Active', 'ExpiringSoon', 'Expired', 'Terminated'];
  protected readonly statusLabel = statusLabel;
  protected readonly status = signal('');
  protected readonly page = signal(1);
  protected readonly pageSize = 15;
  protected readonly editor = signal<'new' | ContractView | null>(null);
  protected readonly ending = signal<ContractView | null>(null);
  protected readonly renewing = signal<ContractView | null>(null);
  protected readonly endingBusy = signal(false);
  protected readonly endingError = signal('');
  protected readonly filtered = computed(() => (this.contracts.hasValue() ? this.contracts.value() : [])
    .filter(row => !this.status() || row.status === this.status()));
  protected readonly visible = computed(() =>
    this.filtered().slice((this.page() - 1) * this.pageSize, this.page() * this.pageSize));

  protected saved(): void {
    if (this.editor() === 'new') {
      this.status.set('');
      this.page.set(1);
    }
    this.editor.set(null);
    this.contracts.reload();
  }

  protected confirmEnding(contract: ContractView): void {
    this.endingError.set('');
    this.ending.set(contract);
  }

  protected renewed(): void {
    this.renewing.set(null);
    this.status.set('');
    this.page.set(1);
    this.contracts.reload();
  }

  protected async terminate(): Promise<void> {
    const contract = this.ending();
    if (!contract || this.endingBusy()) return;
    this.endingError.set('');
    this.endingBusy.set(true);
    try {
      await firstValueFrom(this.api.terminateContract(contract.id));
      if (this.status() && this.page() > 1 && this.visible().length === 1) this.page.update(page => page - 1);
      this.ending.set(null);
      this.contracts.reload();
      this.toast.show('Contrato terminado.');
    } catch (error) {
      this.endingError.set((await errorMessage(error)).message);
    } finally {
      this.endingBusy.set(false);
    }
  }
}

