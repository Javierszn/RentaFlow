import { Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ExpenseCategory, ExpenseView } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/error.interceptor';
import { isPositiveAmount, maxAmount } from '../../shared/amount';
import { LocalDatePipe, mexicoToday, MxnPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { ToastService } from '../../shared/toast';
import { ConfirmDialog, Modal, Pager, StatePanel } from '../../shared/ui';

@Component({
  selector: 'rf-expenses', imports: [Icon, ReactiveFormsModule, LocalDatePipe, MxnPipe, StatePanel, Modal, Pager, ConfirmDialog],
  templateUrl: './expenses.html',
})
export class ExpensesPage {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);
  private readonly toast = inject(ToastService);
  protected readonly auth = inject(AuthService);
  protected readonly categories: readonly ExpenseCategory[] = ['Mantenimiento', 'Servicios', 'Vigilancia', 'Limpieza', 'Impuestos', 'Otro'];
  protected readonly today = mexicoToday();
  protected readonly maxAmount = maxAmount;
  protected readonly from = signal(this.today.slice(0, 8) + '01');
  protected readonly to = signal('');
  protected readonly propertyId = signal('');
  protected readonly category = signal<ExpenseCategory | undefined>(undefined);
  protected readonly page = signal(1);
  protected readonly size = 15;
  protected readonly invalidRange = computed(() => !!this.from() && !!this.to() && this.from() > this.to());
  protected readonly properties = rxResource({ stream: () => this.api.properties() });
  protected readonly expenses = rxResource({
    params: () => this.invalidRange() ? undefined : {
      from: this.from() || undefined, to: this.to() || undefined,
      propertyId: this.propertyId() || undefined, category: this.category(),
    },
    stream: ({ params }) => this.api.expenses(params),
  });
  protected readonly rows = computed(() => this.expenses.hasValue() ? this.expenses.value() : []);
  protected readonly visible = computed(() => this.rows().slice((this.page() - 1) * this.size, this.page() * this.size));
  protected readonly total = computed(() => this.rows().reduce((sum, item) => sum + item.amount, 0));
  protected readonly adding = signal(false);
  protected readonly removing = signal<ExpenseView | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly form = this.fb.group({
    propertyId: this.fb.nonNullable.control(''),
    category: this.fb.nonNullable.control<ExpenseCategory>('Mantenimiento'),
    description: this.fb.nonNullable.control('', [Validators.required, Validators.maxLength(250)]),
    expenseDate: this.fb.nonNullable.control(this.today, Validators.required),
    amount: this.fb.control<number | null>(null, Validators.required),
    reference: this.fb.nonNullable.control('', Validators.maxLength(100)),
  });

  protected setCategory(value: string): void {
    this.category.set(this.categories.find(category => category === value));
    this.page.set(1);
  }

  protected add(): void {
    this.form.reset({ propertyId: this.propertyId() });
    this.error.set('');
    this.adding.set(true);
  }

  protected async save(): Promise<void> {
    if (this.busy()) return;
    const { propertyId, category, description, expenseDate, amount, reference } = this.form.getRawValue();
    if (this.form.invalid || !description.trim() || !isPositiveAmount(amount)) {
      this.error.set('Completa los campos obligatorios y usa un importe positivo de hasta dos decimales.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.createExpense({
        propertyId: propertyId || null, category, description: description.trim(), expenseDate, amount,
        reference: reference.trim() || null,
      }));
      this.adding.set(false);
      this.page.set(1);
      this.expenses.reload();
      this.toast.show('Gasto registrado.');
    } catch (error) { this.error.set((await errorMessage(error)).message); }
    finally { this.busy.set(false); }
  }

  protected async remove(item: ExpenseView): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.deleteExpense(item.id));
      if (this.page() > 1 && this.visible().length === 1) this.page.update(page => page - 1);
      this.removing.set(null);
      this.expenses.reload();
      this.toast.show('Gasto eliminado.');
    } catch (error) { this.error.set((await errorMessage(error)).message); }
    finally { this.busy.set(false); }
  }
}

