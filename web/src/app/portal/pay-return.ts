import { DecimalPipe } from '@angular/common';
import { Component, OnDestroy, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { PortalPaymentsApi } from '../core/api.services';
import { AuthService } from '../core/auth.service';
import { I18n, TPipe } from '../core/i18n';
import { PaymentStatusInfo } from '../core/models';

/**
 * The single redirection_url landing page. It trusts ONLY our own ?reference= to poll our backend —
 * Paymob's redirect params are ignored — and reflects the status the HMAC-verified webhook set.
 * Async methods (wallet/InstaPay) legitimately stay "processing" until the webhook settles.
 */
@Component({
  selector: 'app-pay-return',
  imports: [TPipe, DecimalPipe, RouterLink],
  template: `
    <div class="card result">
      @if (!done()) {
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

  private timer: ReturnType<typeof setInterval> | null = null;
  private attempts = 0;
  private readonly reference = this.route.snapshot.queryParamMap.get('reference');

  constructor() {
    if (!this.reference) {
      this.done.set(true);
      return;
    }
    this.poll();
    // Poll a bounded number of times; async methods that stay pending fall back to "processing".
    this.timer = setInterval(() => this.poll(), 2500);
  }

  private poll(): void {
    if (!this.reference || this.attempts++ > 40) {
      this.stop();
      return;
    }
    this.api.status(this.reference).subscribe({
      next: (s) => {
        this.status.set(s);
        if (['Paid', 'Failed', 'Expired', 'Refunded'].includes(s.status)) {
          this.done.set(true);
          this.stop();
        }
      },
      error: () => {},
    });
  }

  private stop(): void {
    if (this.timer) {
      clearInterval(this.timer);
      this.timer = null;
    }
  }

  ngOnDestroy(): void {
    this.stop();
  }
}
