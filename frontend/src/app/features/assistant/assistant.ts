import { afterNextRender, Component, ElementRef, inject, Injector, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AssistantReply } from '../../core/api.models';
import { ApiService } from '../../core/api.service';
import { errorMessage } from '../../core/error.interceptor';
import { LocalDatePipe, MxnPipe } from '../../shared/format';
import { Icon } from '../../shared/icon';
import { Modal } from '../../shared/ui';

@Component({
  selector: 'rf-assistant', imports: [Icon, Modal, RouterLink, LocalDatePipe, MxnPipe], templateUrl: './assistant.html',
})
export class AssistantLauncher {
  private readonly api = inject(ApiService);
  private readonly injector = inject(Injector);
  private readonly drawer = viewChild.required(Modal);
  private readonly launcher = viewChild<ElementRef<HTMLButtonElement>>('launcher');
  protected readonly open = signal(false);
  protected readonly question = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly copied = signal(false);
  protected readonly answer = signal<AssistantReply | null>(null);
  protected readonly prompts = ['¿Quién debe este mes?', 'Contratos por vencer', 'Resumen financiero del mes',
    'Redactar recordatorio de cobro'];

  protected show(): void {
    this.drawer().show();
    this.open.set(true);
  }

  protected close(restoreFocus = true): void {
    this.drawer().hide();
    this.open.set(false);
    if (restoreFocus) {
      afterNextRender(() => this.launcher()?.nativeElement.focus(), { injector: this.injector });
    }
  }

  protected async ask(question: string): Promise<void> {
    if (this.busy() || !question.trim() || question.length > 600) return;
    this.question.set(question);
    this.busy.set(true);
    this.error.set('');
    this.copied.set(false);
    this.answer.set(null);
    try { this.answer.set(await firstValueFrom(this.api.askAssistant(question.trim()))); }
    catch (error) { this.error.set((await errorMessage(error)).message); }
    finally { this.busy.set(false); }
  }

  protected async copy(draft: string, field: HTMLTextAreaElement): Promise<void> {
    try {
      await navigator.clipboard.writeText(draft);
      this.copied.set(true);
    } catch {
      field.focus();
      field.select();
    }
  }
}

