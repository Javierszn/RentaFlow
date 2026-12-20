import { HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, OnDestroy, OnInit, inject, input, output, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import type { PDFDocumentLoadingTask, PDFDocumentProxy } from 'pdfjs-dist';
import { ChargeView, PaymentMethod } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { errorMessage } from '../../core/error.interceptor';
import { download, MxnPipe, PeriodPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { ToastService } from '../../shared/toast';
import { Modal, StatePanel } from '../../shared/ui';
import { paymentMethods, validPaymentAmount } from './payment-fields';

@Component({
  selector: 'rf-receipt-review', imports: [ReactiveFormsModule, Modal, StatePanel, Icon, MxnPipe, PeriodPipe],
  templateUrl: './receipt-review.html',
})
export class ReceiptReview implements OnInit, OnDestroy {
  readonly charge = input.required<ChargeView>();
  readonly title = input.required<string>();
  readonly closed = output<void>();
  readonly changed = output<boolean>();
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly destroy = inject(DestroyRef);
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private task?: PDFDocumentLoadingTask;
  private pdf?: PDFDocumentProxy;
  private objectUrl?: string;
  private gone = false;
  protected readonly file = signal<HttpResponse<Blob> | null>(null);
  protected readonly imageUrl = signal('');
  protected readonly format = signal<'pdf' | 'image' | null>(null);
  protected readonly loading = signal(true);
  protected readonly rendering = signal(false);
  protected readonly previewFailed = signal(false);
  protected readonly failure = signal(false);
  protected readonly note = signal('');
  protected readonly action = signal<'approve' | 'reject' | null>(null);
  protected readonly busy = signal(false);
  protected readonly conflict = signal(false);
  protected readonly pages = signal(0);
  protected readonly page = signal(1);
  protected readonly reason = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(500)] });
  protected readonly methods = paymentMethods;
  protected readonly amount = new FormControl<number | null>(null);
  protected readonly method = new FormControl<PaymentMethod>('Transfer', { nonNullable: true });
  protected readonly reference = new FormControl('', { nonNullable: true, validators: [Validators.maxLength(100)] });

  ngOnInit(): void { void this.load(); }

  ngOnDestroy(): void {
    this.gone = true;
    this.releasePreview();
  }

  protected async load(): Promise<void> {
    this.releasePreview();
    this.loading.set(true);
    this.failure.set(false);
    this.previewFailed.set(false);
    this.format.set(null);
    this.file.set(null);
    try {
      const response = await firstValueFrom(this.api.receipt(this.charge().id).pipe(takeUntilDestroyed(this.destroy)));
      const body = response.body;
      if (!body || this.gone) return;
      this.file.set(response);
      const type = body.type.toLowerCase();
      if (!['application/pdf', 'image/jpeg', 'image/png'].includes(type)) {
        this.previewFailed.set(true);
        return;
      }
      this.objectUrl = URL.createObjectURL(body);
      if (type !== 'application/pdf') {
        this.imageUrl.set(this.objectUrl);
        this.format.set('image');
        return;
      }
      this.format.set('pdf');
      try {
        const pdfjs = await import('pdfjs-dist');
        if (this.gone || !this.objectUrl) return;
        const assets = new URL('pdfjs/', document.baseURI);
        pdfjs.GlobalWorkerOptions.workerSrc = new URL('pdf.worker.min.mjs', assets).href;
        this.task = pdfjs.getDocument({
          url: this.objectUrl, enableXfa: false, stopAtErrors: true,
          standardFontDataUrl: new URL('fonts/', assets).href,
          cMapUrl: new URL('cmaps/', assets).href,
          wasmUrl: new URL('wasm/', assets).href,
        });
        this.pdf = await this.task.promise;
        this.pages.set(this.pdf.numPages);
        await this.render(1);
      } catch {
        if (!this.gone) this.previewFailed.set(true);
      }
    } catch {
      if (!this.gone) this.failure.set(true);
    } finally {
      if (!this.gone) this.loading.set(false);
    }
  }

  protected async render(number: number): Promise<void> {
    if (!this.pdf || number < 1 || number > this.pages()) return;
    this.rendering.set(true);
    try {
      const page = await this.pdf.getPage(number);
      if (this.gone) return;
      const base = page.getViewport({ scale: 1 });
      const viewport = page.getViewport({ scale: Math.min(1.7, 1000 / Math.max(base.width, base.height)) });
      const canvas = this.canvas().nativeElement;
      canvas.height = Math.ceil(viewport.height);
      canvas.width = Math.ceil(viewport.width);
      await page.render({ canvas, viewport }).promise;
      this.page.set(number);
      page.cleanup();
    } catch {
      if (!this.gone) this.previewFailed.set(true);
    } finally {
      if (!this.gone) this.rendering.set(false);
    }
  }

  protected downloadFile(): void {
    const response = this.file();
    if (response) download(response, 'comprobante');
  }

  protected startApproval(): void {
    this.amount.setValue(this.charge().balanceRemaining);
    this.action.set('approve');
  }

  protected async review(): Promise<void> {
    const action = this.action();
    const reason = this.reason.value.trim();
    const amount = this.amount.value;
    if (!action || this.busy() || this.conflict()) return;
    if (action === 'reject' && (this.reason.invalid || !reason)) {
      this.note.set('Ingresa un motivo de hasta 500 caracteres.'); return;
    }
    if (action === 'approve' && (!validPaymentAmount(amount, this.charge().balanceRemaining) || this.reference.invalid)) {
      this.note.set('Ingresa un monto válido que no supere el saldo pendiente y una referencia de hasta 100 caracteres.');
      return;
    }
    this.busy.set(true);
    this.note.set('');
    try {
      const result = await firstValueFrom(action === 'approve' ? this.api.approve(this.charge().id, {
        amount: amount ?? undefined, method: this.method.value, reference: this.reference.value.trim() || undefined,
      }) : this.api.reject(this.charge().id, reason));
      this.toast.show(action === 'reject' ? 'El comprobante fue rechazado.'
        : result.balanceRemaining > 0 ? 'Abono aprobado.' : 'Pago aprobado.');
      this.changed.emit(true);
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 409) {
        this.conflict.set(true);
        this.note.set('El cargo cambió durante la revisión. Se actualizó el listado con el estado del servidor.');
        this.changed.emit(false);
      } else {
        this.note.set((await errorMessage(error)).message);
      }
    } finally { this.busy.set(false); }
  }

  private releasePreview(): void {
    if (this.task) void this.task.destroy().catch(() => undefined);
    this.task = undefined;
    this.pdf = undefined;
    if (this.objectUrl) URL.revokeObjectURL(this.objectUrl);
    this.objectUrl = undefined;
  }
}

