import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable, firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { LeaseTenantView, PropertyView, UnitView } from '../../core/api.models';
import { errorMessage } from '../../core/error.interceptor';
import { ToastService } from '../../shared/toast';
import { Modal } from '../../shared/ui';

export type DirectoryEdit =
  | { kind: 'property'; property?: PropertyView }
  | { kind: 'unit'; property: PropertyView; unit?: UnitView }
  | { kind: 'tenant'; tenant?: LeaseTenantView };

const text = (length: number) => [Validators.required, Validators.maxLength(length)];

@Component({
  selector: 'rf-directory-editor', imports: [ReactiveFormsModule, Modal],
  templateUrl: './directory-editor.html',
})
export class DirectoryEditor implements OnInit {
  readonly edit = input.required<DirectoryEdit>();
  readonly closed = output<void>();
  readonly saved = output<PropertyView | UnitView | LeaseTenantView>();
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly title = computed(() => {
    const value = this.edit();
    switch (value.kind) {
      case 'property': return value.property ? 'Editar propiedad' : 'Nueva propiedad';
      case 'unit': return value.unit ? 'Editar unidad' : 'Nueva unidad';
      case 'tenant': return value.tenant ? 'Editar arrendatario' : 'Nuevo arrendatario';
    }
  });
  protected readonly users = rxResource({
    params: () => this.edit().kind === 'tenant' ? true : undefined,
    stream: () => this.api.users(),
  });
  protected readonly tenantUsers = computed(() => (this.users.hasValue() ? this.users.value() : [])
    .filter(user => user.role === 'Tenant' && user.isActive));
  protected readonly missingLinkedUser = computed(() => {
    const edit = this.edit();
    return edit.kind === 'tenant' && !!edit.tenant?.userId && !this.tenantUsers().some(user => user.id === edit.tenant?.userId);
  });
  protected readonly property = this.fb.group({
    name: ['', text(150)], city: ['', text(120)], address: ['', text(300)],
    totalFloors: [1, [Validators.required, Validators.min(1), Validators.max(300)]], isActive: [true],
  });
  protected readonly unit = this.fb.group({
    code: ['', text(40)], floor: [0, [Validators.required, Validators.min(-20), Validators.max(300)]],
    areaSqm: [0, [Validators.required, Validators.min(.01), Validators.max(100_000_000)]],
    baseMonthlyRent: [0, [Validators.required, Validators.min(0)]],
    defaultMaintenanceFee: [0, [Validators.required, Validators.min(0)]], maintenance: [false],
  });
  protected readonly tenant = this.fb.group({
    businessName: ['', text(200)], rfc: ['', [Validators.required, Validators.pattern(/^[A-ZÑ&]{3,4}\d{6}[A-Z0-9]{3}$/)]],
    taxRegime: ['', [Validators.required, Validators.pattern(/^\d{3}$/)]],
    cfdiUse: ['', [Validators.required, Validators.pattern(/^[A-Z]\d{2}$/)]], contactName: ['', text(150)],
    email: ['', [...text(254), Validators.email]],
    whatsAppPhone: ['', [Validators.required, Validators.pattern(/^(?:\+?52)?\d{10}$/)]], userId: [''],
  });

  ngOnInit(): void {
    const edit = this.edit();
    if (edit.kind === 'property' && edit.property) this.property.patchValue(edit.property);
    if (edit.kind === 'unit' && edit.unit) this.unit.patchValue({ ...edit.unit, maintenance: edit.unit.status === 'Maintenance' });
    if (edit.kind === 'tenant' && edit.tenant) this.tenant.patchValue({ ...edit.tenant, userId: edit.tenant.userId ?? '' });
  }

  protected async submit(): Promise<void> {
    if (this.busy()) return;
    const edit = this.edit();
    const form = this[edit.kind];
    form.markAllAsTouched();
    if (form.invalid) { this.error.set('Revisa los campos obligatorios y sus formatos.'); return; }

    this.error.set('');
    this.busy.set(true);
    let save: Observable<PropertyView | UnitView | LeaseTenantView>;
    switch (edit.kind) {
      case 'property': save = this.api.saveProperty(this.property.getRawValue(), edit.property?.id); break;
      case 'unit': save = this.api.saveUnit(edit.property.id, this.unit.getRawValue(), edit.unit?.id); break;
      case 'tenant': {
        const value = this.tenant.getRawValue();
        save = this.api.saveTenant({ ...value, userId: value.userId || null }, edit.tenant?.id);
        break;
      }
    }
    try {
      const result = await firstValueFrom(save);
      this.toast.show('Cambios guardados.');
      this.saved.emit(result);
    } catch (error) { this.error.set((await errorMessage(error)).message); }
    finally { this.busy.set(false); }
  }
}

