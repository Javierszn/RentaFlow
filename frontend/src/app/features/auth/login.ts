import { Component, inject, signal } from '@angular/core';
import { AbstractControl, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { LoginRequest } from '../../core/api.models';
import { AuthService, homeFor } from '../../core/auth.service';
import { errorMessage } from '../../core/error.interceptor';
import { Icon } from '../../shared/icon';
import { Brand } from '../../shared/ui';

const demoOrganization = 'd92f079a-5fd9-4c11-8b29-b5828c391843';
const demoUsers = [
  { label: 'Admin', email: 'admin@rentaflow.demo', password: 'RentaFlow!Admin2026', icon: 'ShieldCheck' },
  { label: 'Contabilidad', email: 'contabilidad@rentaflow.demo', password: 'RentaFlow!Contabilidad2026', icon: 'Receipt' },
  { label: 'Inquilino', email: 'oficinas@rentaflow.demo', password: 'RentaFlow!Oficinas2026', icon: 'House' },
] as const;

@Component({
  selector: 'rf-login', imports: [ReactiveFormsModule, Icon, Brand],
  templateUrl: './login.html',
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly demos = demoUsers;
  protected readonly visible = signal(false);
  protected readonly busy = signal(false);
  protected readonly failure = signal('');
  protected readonly form = inject(FormBuilder).nonNullable.group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(254)]],
    password: ['', [Validators.required, Validators.maxLength(72), (control: AbstractControl<string>) =>
      new TextEncoder().encode(control.value as string).length > 72 ? { bytes: true } : null]],
    organizationId: [demoOrganization, [Validators.required, Validators.pattern(/^[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12}$/i)]],
  });

  protected fill(user: typeof demoUsers[number]): void {
    this.form.setValue({ organizationId: demoOrganization, email: user.email, password: user.password });
    this.failure.set('');
  }

  protected async submit(): Promise<void> {
    if (this.busy()) return;
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const value: LoginRequest = this.form.getRawValue();
    this.busy.set(true);
    this.failure.set('');
    try {
      const profile = await firstValueFrom(this.auth.login({ ...value, email: value.email.trim() }));
      await this.router.navigateByUrl(homeFor(profile.role), { replaceUrl: true });
    } catch (error) {
      const details = await errorMessage(error);
      this.failure.set(details.message);
    } finally {
      this.busy.set(false);
    }
  }
}

