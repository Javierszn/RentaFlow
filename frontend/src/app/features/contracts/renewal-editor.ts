import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ContractView } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { errorMessage } from '../../core/error.interceptor';
import { isPositiveAmount } from '../../shared/amount';
import { mexicoToday, MxnPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { ToastService } from '../../shared/toast';
import { Modal } from '../../shared/ui';
import { dateAfter, suggestedRenewalEnd } from './renewal-dates';

@Component({
  selector: 'rf-renewal-editor', imports: [Modal, MxnPipe, Icon, ReactiveFormsModule], templateUrl: './renewal-editor.html',
})
export class RenewalEditor implements OnInit {
  readonly contract = input.required<ContractView>();
  readonly closed = output<void>();
  readonly saved = output<void>();
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly fb = inject(FormBuilder);
  private readonly today = mexicoToday();
  protected readonly earliestStart = computed(() => {
    const contract = this.contract();
    const next = dateAfter(contract.status === 'Expired' ? contract.endDate : contract.startDate);
    return this.today > next ? this.today : next;
  });
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly form = this.fb.group({
    startDate: this.fb.nonNullable.control('', Validators.required),
    endDate: this.fb.nonNullable.control('', Validators.required),
    adjustment: this.fb.control<number | null>(0, [Validators.min(0), Validators.max(100)]),
  });
  private readonly adjustment = toSignal(this.form.controls.adjustment.valueChanges, { initialValue: 0 });
  protected readonly newRent = computed(() => {
    const adjustment = this.adjustment() ?? 0;
    if (adjustment < 0 || adjustment > 100) return this.contract().terms.monthlyRent;
    const cents = BigInt(Math.round(this.contract().terms.monthlyRent * 100));
    const multiplier = BigInt(10_000 + Math.round(adjustment * 100));
    return Number((cents * multiplier + 5000n) / 10_000n) / 100;
  });

  ngOnInit(): void {
    const after = dateAfter(this.contract().endDate);
    this.setStart(after > this.earliestStart() ? after : this.earliestStart());
  }

  protected setStart(date: string): void {
    this.form.controls.startDate.setValue(date);
    if (date && /^\d{4}-\d{2}-\d{2}$/.test(date)) this.form.controls.endDate.setValue(suggestedRenewalEnd(date));
  }

  protected async submit(): Promise<void> {
    if (this.busy()) return;
    const { startDate, endDate, adjustment } = this.form.getRawValue();
    if (this.form.invalid || startDate < this.earliestStart() || endDate < startDate ||
      (adjustment !== null && Math.round(adjustment * 100) / 100 !== adjustment) || !isPositiveAmount(this.newRent())) {
      this.error.set('Revisa las fechas y escribe un ajuste de 0 a 100 % con hasta dos decimales.');
      return;
    }
    this.error.set('');
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.renewContract(this.contract().id, { startDate, endDate, increasePercentage: adjustment ?? undefined }));
      this.toast.show('Contrato renovado.');
      this.saved.emit();
    } catch (error) { this.error.set((await errorMessage(error)).message); }
    finally { this.busy.set(false); }
  }
}

