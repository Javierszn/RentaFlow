import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ChargeView, ContractView } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { errorMessage } from '../../core/error.interceptor';
import { isPositiveAmount, maxAmount } from '../../shared/amount';
import { mexicoToday, MxnPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { ToastService } from '../../shared/toast';
import { Modal } from '../../shared/ui';

@Component({
  selector: 'rf-charge-editor', imports: [Modal, ReactiveFormsModule, Icon, MxnPipe], templateUrl: './charge-editor.html',
})
export class ChargeEditor implements OnInit {
  readonly period = input.required<string>();
  readonly contracts = input<readonly ContractView[]>([]);
  readonly charge = input<ChargeView>();
  readonly closed = output<void>();
  readonly saved = output<ChargeView>();
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly fb = inject(FormBuilder);
  protected readonly maxAmount = maxAmount;
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly amount = this.fb.control<number | null>(null, Validators.required);
  protected readonly form = this.fb.nonNullable.group({
    contractId: ['', Validators.required], billingPeriod: ['', Validators.required],
    dueDate: [mexicoToday(), Validators.required], concept: ['', [Validators.required, Validators.maxLength(120)]],
    description: ['', Validators.maxLength(400)],
  });

  ngOnInit(): void { this.form.controls.billingPeriod.setValue(this.period()); }

  protected async submit(): Promise<void> {
    if (this.busy()) return;
    const charge = this.charge();
    const amount = this.amount.value;
    const values = this.form.getRawValue();
    if (!isPositiveAmount(amount) || (!charge && (this.form.invalid || !values.concept.trim()))) {
      this.error.set('Completa los campos obligatorios y usa un importe positivo de hasta dos decimales.');
      return;
    }
    this.error.set('');
    this.busy.set(true);
    try {
      const updated = await firstValueFrom(charge ? this.api.manualLateFee(charge.id, amount) :
        this.api.extraordinaryCharge({ ...values, concept: values.concept.trim(), description: values.description.trim() || null, amount }));
      this.toast.show(charge ? 'Mora registrada.' : 'Cargo extraordinario registrado.');
      this.saved.emit(updated);
    } catch (error) { this.error.set((await errorMessage(error)).message); }
    finally { this.busy.set(false); }
  }
}

