import { Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { LeaseTenantView, PropertyView, UnitView } from '../../core/api.models';
import { Icon } from '../../shared/icon';
import { MxnPipe } from '../../shared/format';
import { StatusBadge, statusLabel } from '../../shared/status';
import { StatePanel } from '../../shared/ui';
import { DirectoryEditor, DirectoryEdit } from './directory-editor';

@Component({
  selector: 'rf-properties',
  imports: [Icon, MxnPipe, StatusBadge, StatePanel, DirectoryEditor],
  templateUrl: './properties.html',
})
export class PropertiesPage {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  protected readonly admin = computed(() => this.auth.role() === 'Admin');
  protected readonly statusLabel = statusLabel;
  protected readonly stateOptions = ['Available', 'Occupied', 'Maintenance'];
  protected readonly tab = signal<'units' | 'tenants'>('units');
  protected readonly selection = signal('');
  protected readonly floor = signal('');
  protected readonly status = signal('');
  protected readonly search = signal('');
  protected readonly editor = signal<DirectoryEdit | null>(null);

  protected readonly properties = rxResource({ stream: () => this.api.properties() });
  protected readonly selected = computed(() => {
    const props = this.properties.hasValue() ? this.properties.value() : [];
    return props.find(item => item.id === this.selection()) ?? props[0];
  });
  protected readonly units = rxResource({ params: () => this.selected()?.id, stream: ({ params }) => this.api.units(params) });
  protected readonly tenants = rxResource({
    params: () => this.tab() === 'tenants' ? true : undefined,
    stream: () => this.api.tenants(),
  });
  protected readonly floors = computed(() => [...new Set((this.units.hasValue() ? this.units.value() : [])
    .map(unit => unit.floor))].sort((a, b) => a - b));
  protected readonly filteredUnits = computed(() => (this.units.hasValue() ? this.units.value() : [])
    .filter(unit => (!this.floor() || String(unit.floor) === this.floor()) && (!this.status() || unit.status === this.status())));
  protected readonly filteredTenants = computed(() => {
    const needle = this.search().trim().toLocaleLowerCase('es-MX');
    return (this.tenants.hasValue() ? this.tenants.value() : [])
      .filter(tenant => !needle || [tenant.businessName, tenant.rfc, tenant.contactName, tenant.email]
        .some(value => value.toLocaleLowerCase('es-MX').includes(needle)));
  });

  protected choose(property: PropertyView): void {
    this.selection.set(property.id);
    this.floor.set('');
    this.status.set('');
  }

  protected editUnit(unit?: UnitView): void {
    const property = this.selected();
    if (property) this.editor.set({ kind: 'unit', property, unit });
  }

  protected saved(value: PropertyView | UnitView | LeaseTenantView): void {
    const edit = this.editor();
    this.editor.set(null);
    if (edit?.kind === 'property') {
      this.selection.set(value.id);
      this.properties.reload();
    } else if (edit?.kind === 'unit') {
      this.units.reload();
    } else {
      this.tenants.reload();
    }
  }
}

