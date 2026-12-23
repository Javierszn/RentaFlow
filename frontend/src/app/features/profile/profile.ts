import { Component, effect, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { AvatarStore } from '../../core/avatar-store';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/error.interceptor';
import { Icon } from '../../shared/icon';
import { ToastService } from '../../shared/toast';
import { StatePanel } from '../../shared/ui';

type ProfileAction = 'name' | 'password' | 'upload' | 'remove' | 'organization';
const passwordBytes: ValidatorFn = control => {
  const value: unknown = control.value;
  if (typeof value !== 'string' || value.includes('\0')) return { passwordBytes: true };
  const bytes = new TextEncoder().encode(value).length;
  return bytes >= 12 && bytes <= 72 ? null : { passwordBytes: true };
};

@Component({
  selector: 'rf-profile', imports: [ReactiveFormsModule, Icon, StatePanel], templateUrl: './profile.html',
})
export class ProfilePage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly auth = inject(AuthService);
  protected readonly avatar = inject(AvatarStore);
  protected readonly profile = rxResource({ stream: () => this.api.profile() });
  protected readonly settings = rxResource({
    params: () => this.auth.role() === 'Admin' ? true : undefined,
    stream: () => this.api.organizationSettings(),
  });
  protected readonly busy = signal<ProfileAction | null>(null);
  protected readonly failure = signal<{ action: ProfileAction; message: string } | null>(null);
  protected readonly name = this.fb.group({ fullName: [this.auth.profile()?.fullName ?? '',
    [Validators.required, Validators.maxLength(150), Validators.pattern(/\S/)]] });
  protected readonly password = this.fb.group({
    currentPassword: ['', Validators.required], newPassword: ['', passwordBytes],
    confirmation: ['', Validators.required],
  });
  protected readonly organization = this.fb.group({
    name: ['', [Validators.required, Validators.maxLength(200), Validators.pattern(/\S/)]],
    taxId: ['', [Validators.required, Validators.pattern(/^[A-ZÑ&]{3,4}\d{6}[A-Z0-9]{3}$/i)]],
    trackExpenses: [false],
    contactWhatsApp: ['', [Validators.maxLength(16), Validators.pattern(/^(?:\+?52)?[0-9]{10}$/)]],
  });

  constructor() {
    effect(() => {
      if (this.profile.hasValue()) this.name.patchValue({ fullName: this.profile.value().fullName });
    });
    effect(() => {
      if (this.settings.hasValue()) {
        const settings = this.settings.value();
        this.organization.patchValue({ ...settings, contactWhatsApp: settings.contactWhatsApp ?? '' });
      }
    });
  }

  protected errorFor(action: ProfileAction): string | undefined {
    const problem = this.failure();
    return problem?.action === action ? problem.message : undefined;
  }

  protected async saveName(): Promise<void> {
    this.name.markAllAsTouched();
    if (this.name.invalid) {
      this.failure.set({ action: 'name', message: 'Escribe tu nombre completo de hasta 150 caracteres.' });
      return;
    }
    await this.run('name', async () => {
      const profile = await firstValueFrom(this.api.updateProfile(this.name.getRawValue().fullName.trim()));
      this.auth.updateProfile({ fullName: profile.fullName });
      this.name.patchValue({ fullName: profile.fullName });
      this.toast.show('Nombre actualizado.');
    });
  }

  protected async savePassword(): Promise<void> {
    const { confirmation, ...input } = this.password.getRawValue();
    this.password.markAllAsTouched();
    if (this.password.invalid || input.newPassword !== confirmation) {
      this.failure.set({ action: 'password', message: 'Revisa los requisitos de la contraseña y confirma que coincida.' });
      return;
    }
    const epoch = this.auth.epoch;
    await this.run('password', async () => {
      await firstValueFrom(this.api.changePassword(input));
      this.password.reset();
      this.toast.show('Contraseña actualizada. Inicia sesión con la nueva contraseña.');
      this.auth.expire(epoch);
    });
  }

  protected async upload(input: HTMLInputElement): Promise<void> {
    const file = input.files?.item(0);
    input.value = '';
    if (!file) return;
    if (!/\.(?:jpe?g|png)$/i.test(file.name) || file.size < 1 || file.size > 2 * 1024 * 1024) {
      this.failure.set({ action: 'upload', message: 'Selecciona un JPG o PNG de hasta 2 MB.' });
      return;
    }
    await this.run('upload', async () => {
      const profile = await firstValueFrom(this.api.uploadAvatar(file));
      this.auth.updateProfile({ hasAvatar: profile.hasAvatar });
      this.toast.show('Foto de perfil actualizada.');
    });
  }

  protected async remove(): Promise<void> {
    await this.run('remove', async () => {
      const profile = await firstValueFrom(this.api.deleteAvatar());
      this.auth.updateProfile({ hasAvatar: profile.hasAvatar });
      this.toast.show('Foto de perfil eliminada.');
    });
  }

  protected async saveOrganization(): Promise<void> {
    this.organization.markAllAsTouched();
    if (this.organization.invalid) {
      this.failure.set({ action: 'organization', message: 'Revisa los datos de la organización.' });
      return;
    }
    await this.run('organization', async () => {
      const value = this.organization.getRawValue();
      const settings = await firstValueFrom(this.api.updateOrganization({
        ...value, name: value.name.trim(), taxId: value.taxId.toUpperCase(), contactWhatsApp: value.contactWhatsApp || null,
      }));
      this.auth.updateProfile({ organizationName: settings.name, trackExpenses: settings.trackExpenses,
        contactWhatsApp: settings.contactWhatsApp });
      this.organization.patchValue({ ...settings, contactWhatsApp: settings.contactWhatsApp ?? '' });
      this.toast.show('Configuración de la organización guardada.');
    });
  }

  private async run(action: ProfileAction, operation: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(action);
    this.failure.set(null);
    try { await operation(); }
    catch (error) { this.failure.set({ action, message: (await errorMessage(error)).message }); }
    finally { this.busy.set(null); }
  }
}

