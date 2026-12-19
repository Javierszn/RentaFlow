import { Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Role } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { errorMessage } from '../../core/error.interceptor';
import { Icon } from '../../shared/icon';
import { StatusBadge, statusLabel } from '../../shared/status';
import { ToastService } from '../../shared/toast';
import { Modal, Pager, StatePanel } from '../../shared/ui';
import { userPassword } from './user-password';

@Component({
  selector: 'rf-users',
  imports: [Icon, Modal, Pager, StatePanel, StatusBadge, ReactiveFormsModule],
  templateUrl: './users.html',
})
export class UsersPage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly roles: readonly Role[] = ['Admin', 'Accountant', 'Tenant'];
  protected readonly statusLabel = statusLabel;
  protected readonly users = rxResource({ stream: () => this.api.users() });
  protected readonly rows = computed(() => this.users.hasValue() ? this.users.value() : []);
  protected readonly page = signal(1);
  protected readonly pageSize = 20;
  protected readonly visible = computed(() =>
    this.rows().slice((this.page() - 1) * this.pageSize, this.page() * this.pageSize));
  protected readonly editing = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly form = this.fb.group({
    fullName: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(150)]],
    email: ['', [Validators.required, Validators.email, Validators.maxLength(254)]],
    role: this.fb.control<Role>('Tenant'),
    password: ['', userPassword],
  });

  protected open(): void {
    this.form.reset();
    this.error.set('');
    this.editing.set(true);
  }

  protected close(): void {
    this.form.reset();
    this.editing.set(false);
  }

  protected async submit(): Promise<void> {
    if (this.busy()) return;
    this.form.markAllAsTouched();
    this.error.set('');
    if (this.form.invalid) return;

    const value = this.form.getRawValue();
    this.busy.set(true);
    try {
      const user = await firstValueFrom(this.api.createUser({ ...value, fullName: value.fullName.trim() }));
      this.close();
      this.users.reload();
      this.toast.show('Se creó la cuenta de ' + user.fullName + '.');
    } catch (error) {
      this.error.set((await errorMessage(error)).message);
    } finally {
      this.busy.set(false);
    }
  }
}
