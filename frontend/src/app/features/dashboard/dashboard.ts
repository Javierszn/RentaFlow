import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/error.interceptor';
import { download, daysUntil, LocalDatePipe, mexicoToday, MxnPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { ToastService } from '../../shared/toast';
import { ConfirmDialog, KpiCard, StatePanel } from '../../shared/ui';
import { CollectionChart } from './collection-chart';

@Component({
  selector: 'rf-dashboard',
  imports: [DecimalPipe, RouterLink, MxnPipe, LocalDatePipe, Icon, ConfirmDialog, KpiCard, StatePanel, CollectionChart],
  templateUrl: './dashboard.html',
})
export class DashboardPage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  protected readonly isAdmin = computed(() => this.auth.role() === 'Admin');
  private readonly auth = inject(AuthService);
  protected readonly today = mexicoToday();
  protected readonly month = signal(this.today.slice(0, 7));
  protected readonly propertyId = signal('');
  protected readonly horizon = signal<30 | 60>(30);
  protected readonly showCycle = signal(false);
  protected readonly cycleError = signal('');
  protected readonly running = signal(false);
  protected readonly exporting = signal(false);
  protected readonly properties = rxResource({ stream: () => this.api.properties() });
  protected readonly contracts = rxResource({ stream: () => this.api.contracts() });
  protected readonly summary = rxResource({
    params: () => ({ month: this.month(), propertyId: this.propertyId() }),
    stream: ({ params }) => this.api.dashboard(params.month, params.propertyId),
  });
  protected readonly expiring = computed(() => (this.contracts.hasValue() ? this.contracts.value() : [])
    .filter(contract => contract.status !== 'Terminated' && contract.startDate <= this.today &&
      (!this.propertyId() || contract.propertyId === this.propertyId()))
    .map(contract => ({ ...contract, days: daysUntil(contract.endDate, this.today) }))
    .filter(contract => contract.days >= 0 && contract.days <= this.horizon())
    .sort((a, b) => a.days - b.days));

  protected setMonth(value: string): void { if (/^\d{4}-\d{2}$/.test(value)) this.month.set(value); }

  protected async runCycle(): Promise<void> {
    if (this.running()) return;
    this.cycleError.set('');
    this.running.set(true);
    try {
      const result = await firstValueFrom(this.api.runCycle());
      this.toast.show('Periodo ' + result.billingPeriod + ' · ' + result.chargesCreated +
        ' cargos generados y ' + result.chargesOverdue + ' vencidos.');
      this.showCycle.set(false);
      this.summary.reload();
      this.contracts.reload();
    } catch (error) { this.cycleError.set((await errorMessage(error)).message); }
    finally { this.running.set(false); }
  }

  protected async exportCut(): Promise<void> {
    const month = this.month();
    this.exporting.set(true);
    try { download(await firstValueFrom(this.api.monthlyCut(month)), 'corte-mensual-' + month + '.csv'); }
    catch { /* Reported by the interceptor. */ }
    finally { this.exporting.set(false); }
  }
}

