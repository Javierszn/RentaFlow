import { AfterViewInit, Component, ElementRef, input, output, viewChild } from '@angular/core';
import { Icon, IconName } from './icon';

let dialogSequence = 0;

@Component({
  selector: 'rf-brand', imports: [Icon],
  template: '<div class="brand"><span class="brand-mark"><rf-icon name="Building2" [size]="22" /></span><span>Renta<span class="brand-accent">Flow</span></span></div>',
})
export class Brand {}

@Component({
  selector: 'rf-state', imports: [Icon],
  template: `
    <div class="state" [attr.role]="kind() === 'error' ? 'alert' : 'status'">
      <div class="state-icon">
        @switch (kind()) {
          @case ('loading') { <rf-icon name="LoaderCircle" class="animate-spin" [size]="23" /> }
          @case ('error') { <rf-icon name="CircleAlert" [size]="23" /> }
          @default { <rf-icon name="FolderOpen" [size]="23" /> }
        }
      </div>
      <p class="font-extrabold">{{ title() }}</p>
      @if (detail()) { <p class="text-sm text-muted">{{ detail() }}</p> }
      @if (kind() === 'error') { <button class="btn btn-secondary mt-2" type="button" (click)="retry.emit()">Reintentar</button> }
    </div>
  `,
})
export class StatePanel {
  readonly kind = input<'loading' | 'empty' | 'error'>('empty');
  readonly title = input.required<string>();
  readonly detail = input('');
  readonly retry = output<void>();
}

@Component({
  selector: 'rf-kpi', imports: [Icon],
  template: `
    <article class="kpi" [attr.data-tone]="tone()">
      <div class="flex items-center justify-between gap-2">
        <span class="kpi-label">{{ label() }}</span>
        <span class="kpi-icon" [attr.data-tone]="tone()"><rf-icon [name]="icon()" [size]="19" /></span>
      </div>
      <p class="kpi-value">{{ value() }}</p>
      <p class="kpi-note">{{ note() }}</p>
    </article>
  `,
})
export class KpiCard {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly note = input.required<string>();
  readonly icon = input.required<IconName>();
  readonly tone = input('green');
}

@Component({
  selector: 'rf-modal', imports: [Icon],
  template: `
    <dialog #dialog class="dialog" [class.dialog-wide]="wide()" [class.dialog-drawer]="drawer()"
      (cancel)="cancel($event)" [attr.aria-labelledby]="headingId">
      <div class="dialog-header">
        <div><h2 [id]="headingId">{{ title() }}</h2>@if (description()) { <p>{{ description() }}</p> }</div>
        <button type="button" class="icon-button" aria-label="Cerrar ventana" [disabled]="busy()" (click)="closed.emit()"><rf-icon name="X" /></button>
      </div>
      <div class="dialog-body"><ng-content /></div>
    </dialog>
  `,
})
export class Modal implements AfterViewInit {
  readonly title = input.required<string>();
  readonly description = input('');
  readonly wide = input(false);
  readonly drawer = input(false);
  readonly initiallyOpen = input(true);
  readonly busy = input(false);
  readonly closed = output<void>();
  protected readonly headingId = 'dialog-title-' + ++dialogSequence;
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  ngAfterViewInit(): void {
    if (this.initiallyOpen()) this.show();
  }

  show(): void { this.dialog().nativeElement.showModal(); }
  hide(): void { this.dialog().nativeElement.close(); }

  protected cancel(event: Event): void {
    event.preventDefault();
    if (!this.busy()) this.closed.emit();
  }
}

@Component({
  selector: 'rf-confirm', imports: [Modal, Icon],
  template: `
    <rf-modal [title]="title()" [busy]="busy()" (closed)="closed.emit()">
      <p class="text-sm text-muted leading-relaxed">{{ message() }}</p>
      @if (error()) { <p class="form-alert mt-3" role="alert">{{ error() }}</p> }
      <div class="dialog-actions">
        <button class="btn btn-secondary" type="button" [disabled]="busy()" (click)="closed.emit()">Cancelar</button>
        <button [class]="destructive() ? 'btn btn-danger' : 'btn btn-primary'" type="button" [disabled]="busy()" (click)="confirmed.emit()">
          @if (busy()) { <rf-icon name="LoaderCircle" class="animate-spin" [size]="16" /> }{{ action() }}
        </button>
      </div>
    </rf-modal>
  `,
})
export class ConfirmDialog {
  readonly title = input.required<string>();
  readonly message = input.required<string>();
  readonly action = input.required<string>();
  readonly busy = input(false);
  readonly destructive = input(false);
  readonly error = input('');
  readonly closed = output<void>();
  readonly confirmed = output<void>();
}

@Component({
  selector: 'rf-pager', imports: [Icon],
  template: `
    <nav class="pager" aria-label="Paginación">
      <span>Página {{ page() }}</span>
      <div class="flex gap-1.5">
        <button class="icon-button" type="button" aria-label="Página anterior" [disabled]="page() <= 1 || busy()" (click)="changed.emit(page() - 1)"><rf-icon name="ChevronLeft" [size]="17" /></button>
        <button class="icon-button" type="button" aria-label="Página siguiente" [disabled]="!hasNext() || busy()" (click)="changed.emit(page() + 1)"><rf-icon name="ChevronRight" [size]="17" /></button>
      </div>
    </nav>
  `,
})
export class Pager {
  readonly page = input.required<number>();
  readonly hasNext = input.required<boolean>();
  readonly busy = input(false);
  readonly changed = output<number>();
}

