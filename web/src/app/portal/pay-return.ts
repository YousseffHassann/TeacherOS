import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnDestroy, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { PortalPaymentsApi } from '../core/api.services';
import { AuthService } from '../core/auth.service';
import { I18n, TPipe } from '../core/i18n';
import { PaymentStatusInfo } from '../core/models';

/**
 * The single landing page after any gateway. It trusts ONLY our own ?reference= to poll our backend —
 * the gateway's redirect params are ignored — and reflects the status the verified webhook set.
 * Async methods (wallet/InstaPay) legitimately stay "processing" until the webhook settles.
 * A kiosk payment lives here too: the code to pay at the outlet, until it is paid.
 */
@Component({
  selector: 'app-pay-return',
  imports: [TPipe, DatePipe, DecimalPipe, RouterLink],
  template: `
    <div class="card result">
      @if (waitingAtKiosk(); as s) {
        <h1>{{ 'opay.kioskTitle' | t }}</h1>
        <p class="amount">{{ s.amount | number: '1.0-2' }} {{ s.currencyCode }}</p>
        <div class="kiosk-code" dir="ltr">{{ s.kioskCode }}</div>
        <button class="btn btn-outline copy" type="button" (click)="copy(s.kioskCode!)">
          {{ (copied() ? 'paymob.copied' : 'paymob.copy') | t }}
        </button>
        @if (codeExpired()) {
          <p class="late">{{ 'opay.kioskExpired' | t }}</p>
        } @else {
          @if (s.kioskCodeExpiresAtUtc) {
            <p><strong>{{ 'opay.kioskValidUntil' | t }} {{ s.kioskCodeExpiresAtUtc | date: 'medium' }}</strong></p>
          } @else {
            <p><strong>{{ 'opay.kioskPaySoon' | t }}</strong></p>
          }
          <ol class="steps">
            <li>{{ 'opay.kioskStep1' | t }}</li>
            <li>{{ 'opay.kioskStep2' | t }}</li>
            <li>{{ 'opay.kioskStep3' | t }}</li>
          </ol>
        }
      } @else if (!done()) {
        <div class="spinner"></div>
        <h1>{{ 'opay.processing' | t }}</h1>
        <p class="muted">{{ 'opay.pending' | t }}</p>
      } @else if (status(); as s) {
        @switch (s.status) {
          @case ('Paid') {
            <div class="icon ok">✓</div>
            <h1>{{ 'opay.paid' | t }}</h1>
            <p class="amount">{{ s.amount | number: '1.0-2' }} {{ s.currencyCode }}</p>
          }
          @case ('Refunded') {
            <div class="icon">↩</div>
            <h1>{{ 'opay.failed' | t }}</h1>
          }
          @default {
            <div class="icon bad">✕</div>
            <h1>{{ 'opay.failed' | t }}</h1>
          }
        }
      } @else {
        <div class="icon bad">✕</div>
        <h1>{{ 'opay.failed' | t }}</h1>
      }

      @if (status()?.status === 'Paid' && status()?.lessonId; as lessonId) {
        <a class="btn" [routerLink]="['/portal/lessons', lessonId]">{{ 'opay.openLesson' | t }}</a>
      }
      <a class="btn btn-outline" [routerLink]="auth.homeUrl()">{{ 'opay.back' | t }}</a>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .result { max-width: 440px; margin: 2.5rem auto; text-align: center; }
    .icon { font-size: 3rem; font-weight: 800; line-height: 1; }
    .icon.ok { color: var(--ok, #16a34a); }
    .icon.bad { color: var(--warn); }
    .amount { font-size: 1.4rem; font-weight: 700; }
    .btn { margin-top: 1.4rem; }
    .kiosk-code {
      font: 800 clamp(1.5rem, 8vw, 2.2rem) ui-monospace, Consolas, monospace; letter-spacing: 0.08em; overflow-wrap: anywhere;
      padding: 0.8rem; border: 2px dashed var(--brand); border-radius: var(--radius-sm); background: var(--brand-soft);
    }
    .copy { margin: 0.7rem 0 0.4rem; }
    .steps { text-align: start; padding-inline-start: 1.2rem; display: grid; gap: 0.35rem; }
    .late { color: var(--warn); }
    .spinner {
      width: 40px; height: 40px; margin: 0 auto 0.6rem; border-radius: 50%;
      border: 4px solid var(--line); border-top-color: var(--brand); animation: spin 0.9s linear infinite;
    }
    @keyframes spin { to { transform: rotate(360deg); } }
  `,
})
export class PayReturnPage implements OnDestroy {
  private readonly api = inject(PortalPaymentsApi);
  private readonly route = inject(ActivatedRoute);
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);

  protected readonly status = signal<PaymentStatusInfo | null>(null);
  protected readonly done = signal(false);
  protected readonly copied = signal(false);
  protected readonly codeExpired = signal(false);
  protected readonly waitingAtKiosk = computed(() => {
    const s = this.status();
    return s?.kioskCode && s.status === 'Pending' ? s : null;
  });

  private timer: ReturnType<typeof setTimeout> | null = null;
  private attempts = 0;
  private readonly reference = this.route.snapshot.queryParamMap.get('reference');

  constructor() {
    if (!this.reference) {
      this.done.set(true);
      return;
    }
    this.poll();
  }

  protected copy(code: string): void {
    void navigator.clipboard?.writeText(code);
    this.copied.set(true);
    setTimeout(() => this.copied.set(false), 2000);
  }

  private poll(): void {
    if (!this.reference) return;
    this.api.status(this.reference).subscribe({
      next: (s) => {
        this.status.set(s);
        const expiry = s.kioskCodeExpiresAtUtc;
        this.codeExpired.set(!!expiry && new Date(expiry).getTime() <= Date.now());
        if (['Paid', 'Failed', 'Expired', 'Refunded'].includes(s.status)) this.done.set(true);
        else this.pollAgain();
      },
      error: () => this.pollAgain(),
    });
  }

  /** A checkout settles within moments, so it is polled briskly and only so many times. A kiosk code
   * may be paid hours later: keep an open page fresh, but slowly. */
  private pollAgain(): void {
    if (this.destroyed) return;
    const kiosk = this.waitingAtKiosk() !== null;
    if (!kiosk && ++this.attempts > 40) return;
    this.timer = setTimeout(() => this.poll(), kiosk ? 20000 : 2500);
  }

  private destroyed = false;

  ngOnDestroy(): void {
    this.destroyed = true;
    if (this.timer) clearTimeout(this.timer);
  }
}
