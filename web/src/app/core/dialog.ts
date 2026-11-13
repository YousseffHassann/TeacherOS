import { Component, computed, effect, ElementRef, inject, Injectable, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { I18n } from './i18n';

/** All texts arrive pre-translated; the service only fills button defaults. */
export interface DialogOptions {
  title?: string;
  message: string;
  confirmText?: string;
  cancelText?: string;
  /** Destructive action: red confirm button, focus defaults to Cancel. */
  danger?: boolean;
}

interface ActiveDialog extends Required<Pick<DialogOptions, 'message'>>, DialogOptions {
  kind: 'confirm' | 'alert';
  resolve: (confirmed: boolean) => void;
}

/**
 * Styled replacement for window.confirm/alert. Usage:
 *   if (!(await this.dialog.confirm({ title, message }))) return;
 * The host component (<app-dialog-host>) is mounted once in the app root.
 */
@Injectable({ providedIn: 'root' })
export class DialogService {
  private readonly i18n = inject(I18n);
  private readonly queue = signal<ActiveDialog[]>([]);

  /** The dialog currently shown (first in queue). */
  readonly active = signal<ActiveDialog | null>(null);

  confirm(options: DialogOptions): Promise<boolean> {
    return new Promise((resolve) => this.enqueue({ ...this.withDefaults(options), kind: 'confirm', resolve }));
  }

  alert(options: DialogOptions): Promise<void> {
    return new Promise((resolve) =>
      this.enqueue({ ...this.withDefaults(options), kind: 'alert', resolve: () => resolve() }));
  }

  /** Called by the host when the user decides (or dismisses via Escape/backdrop). */
  close(confirmed: boolean): void {
    const current = this.active();
    if (!current) return;
    this.queue.update((q) => q.slice(1));
    this.active.set(this.queue()[0] ?? null);
    current.resolve(confirmed);
  }

  private withDefaults(options: DialogOptions): DialogOptions {
    return {
      ...options,
      confirmText: options.confirmText ?? this.i18n.t('common.ok'),
      cancelText: options.cancelText ?? this.i18n.t('common.cancel'),
    };
  }

  private enqueue(dialog: ActiveDialog): void {
    this.queue.update((q) => [...q, dialog]);
    if (!this.active()) this.active.set(dialog);
  }
}

@Component({
  selector: 'app-dialog-host',
  template: `
    <!-- @for tracked by dialog identity: a queued dialog gets a FRESH <dialog>
         element, so showModal(), autofocus, and the entrance animation re-run
         (an @if would reuse the still-open element across truthy states). -->
    @for (d of current(); track d) {
      <dialog #dlg class="app-dialog" (cancel)="onEscape($event)" (pointerdown)="onBackdrop($event)">
        <div class="dialog-body">
          <div class="dialog-icon" [class.danger]="d.danger" aria-hidden="true">{{ d.danger ? '⚠️' : 'ℹ️' }}</div>
          <div class="dialog-text">
            @if (d.title) { <h3>{{ d.title }}</h3> }
            <p>{{ d.message }}</p>
          </div>
        </div>
        <div class="dialog-actions">
          @if (d.kind === 'confirm') {
            <button type="button" class="btn btn-outline" [attr.autofocus]="d.danger ? '' : null"
                    (click)="dismiss(false)">{{ d.cancelText }}</button>
          }
          <button type="button" class="btn" [class.btn-danger]="d.danger"
                  [attr.autofocus]="d.danger ? null : ''"
                  (click)="dismiss(true)">{{ d.confirmText }}</button>
        </div>
      </dialog>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .app-dialog {
      border: 1px solid var(--line);
      border-radius: var(--radius);
      background: var(--card);
      color: var(--ink);
      box-shadow: var(--shadow-2);
      padding: 1.4rem 1.5rem;
      width: min(26rem, calc(100vw - 2rem));
      max-height: calc(100dvh - 2rem);
      overflow-y: auto;
      overscroll-behavior: contain;
      animation: dialog-pop 0.28s cubic-bezier(0.22, 0.9, 0.35, 1.1) both;
    }
    .app-dialog::backdrop {
      background: rgba(10, 20, 35, 0.45);
      backdrop-filter: blur(2px);
      animation: backdrop-fade 0.2s ease both;
    }
    @keyframes dialog-pop {
      from { opacity: 0; transform: translateY(12px) scale(0.97); }
      to { opacity: 1; transform: translateY(0) scale(1); }
    }
    @keyframes backdrop-fade {
      from { opacity: 0; }
      to { opacity: 1; }
    }

    .dialog-body { display: flex; gap: 0.85rem; align-items: flex-start; }
    .dialog-icon {
      flex: none; width: 2.6rem; height: 2.6rem; border-radius: 12px;
      display: grid; place-items: center; font-size: 1.25rem;
      background: var(--brand-soft);
    }
    .dialog-icon.danger { background: var(--danger-bg); }
    .dialog-text { min-width: 0; }
    .dialog-text h3 { margin: 0.15rem 0 0.3rem; font-size: 1.05rem; }
    .dialog-text p { margin: 0; color: var(--ink-soft); line-height: 1.5; overflow-wrap: break-word; }

    .dialog-actions {
      display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 0.6rem; margin-top: 1.25rem;
    }

    /* The global reduced-motion override cannot reach ::backdrop — kill both here. */
    @media (prefers-reduced-motion: reduce) {
      .app-dialog, .app-dialog::backdrop { animation: none; }
    }
  `,
})
export class DialogHost {
  protected readonly dialog = inject(DialogService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  /** Single-element list for @for so each dialog gets its own view (see template note). */
  protected readonly current = computed(() => {
    const active = this.dialog.active();
    return active ? [active] : [];
  });

  constructor() {
    // showModal() must run after the <dialog> mounts (top layer + focus trap + Escape for free).
    effect(() => {
      const el = this.dlg()?.nativeElement;
      if (el && !el.open) el.showModal();
    });
  }

  /**
   * Close the element natively FIRST so the browser runs its close steps —
   * restoring focus to the element that triggered the dialog — and only then
   * advance the service (which unmounts this view or mounts the next dialog).
   */
  protected dismiss(confirmed: boolean): void {
    this.dlg()?.nativeElement.close();
    this.dialog.close(confirmed);
  }

  /** Escape key: route the native cancel through our dismiss flow. */
  protected onEscape(event: Event): void {
    event.preventDefault();
    this.dismiss(false);
  }

  /**
   * A pointerdown on the ::backdrop targets the <dialog> element itself, but so
   * does one on the dialog's own padding — distinguish by coordinates so a
   * click just inside the card never dismisses it.
   */
  protected onBackdrop(event: PointerEvent): void {
    if (event.target !== event.currentTarget) return;
    const rect = (event.currentTarget as HTMLDialogElement).getBoundingClientRect();
    const outside =
      event.clientX < rect.left || event.clientX > rect.right ||
      event.clientY < rect.top || event.clientY > rect.bottom;
    if (outside) this.dismiss(false);
  }
}
