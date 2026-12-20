import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ChargeView, PaymentMethod } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { errorMessage } from '../../core/error.interceptor';
import { mexicoToday, MxnPipe, PeriodPipe } from '../../shared/format';
import { ToastService } from '../../shared/toast';
import { Modal } from '../../shared/ui';
import { paymentMethods, validPaymentAmount } from './payment-fields';

@Component({
  selector: 'rf-payment-editor', imports: [ReactiveFormsModule, Modal, MxnPipe, PeriodPipe],
  templateUrl: './payment-editor.html',
})
export class PaymentEditor implements OnInit {
  readonly charge = input.required<ChargeView>();
  readonly name = input.required<string>();
  readonly closed = output<void>();
  readonly changed = output<boolean>();
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  protected readonly today = mexicoToday();
  protected readonly methods = paymentMethods;
  protected readonly busy = signal(false);
  protected readonly conflict = signal(false);
  protected readonly error = signal('');
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly form = this.fb.group({
    amount: [0, [Validators.required, Validators.min(.01)]],
    method: this.fb.control<PaymentMethod>('Transfer'),
    reference: ['', Validators.maxLength(100)],
    paidOn: [this.today, Validators.required],
    notes: ['', Validators.maxLength(300)],
  });

  ngOnInit(): void {
    this.form.controls.amount.setValue(this.charge().balanceRemaining);
  }

  protected async submit(): Promise<void> {
    if (this.busy() || this.conflict()) return;
    const charge = this.charge();
    const input = this.form.getRawValue();
    if (!validPaymentAmount(input.amount, charge.balanceRemaining)) {
      this.error.set('Ingresa un importe positivo de hasta dos decimales que no supere el saldo pendiente.');
      return;
    }
    if (this.form.invalid || input.paidOn > this.today || input.paidOn < '1900-01-01') {
      this.error.set('Revisa la fecha y los datos del pago.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await firstValueFrom(this.api.recordPayment(charge.id, {
        ...input, reference: input.reference.trim() || undefined, notes: input.notes.trim() || undefined,
      }));
      this.toast.show(result.balanceRemaining > 0 ? 'Abono registrado.' : 'Pago registrado. El cargo quedó liquidado.');
      this.changed.emit(true);
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 409) {
        this.conflict.set(true);
        this.error.set('El saldo o el estatus cambió. Cierra esta ventana y vuelve a abrir el cargo actualizado.');
        this.changed.emit(false);
      } else {
        this.error.set((await errorMessage(error)).message);
      }
    } finally { this.busy.set(false); }
  }
}

