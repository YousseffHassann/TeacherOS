import { DecimalPipe } from '@angular/common';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { PortalPaymentsApi } from '../core/api.services';
import { I18n, TPipe } from '../core/i18n';
import { PayableContext } from '../core/models';

/**
 * Pay-fees page, shared by the student portal (/portal/pay — resolves self) and the parent portal
 * (/family/pay/:studentId — a linked child). The amount is server-computed; this page only shows it,
 * captures the privacy-notice consent, and redirects to Paymob's hosted checkout.
 */
@Component({
  selector: 'app-pay',
  imports: [TPipe, DecimalPipe],
  template: `
    @if (loading()) {
      <p class="muted">{{ 'common.loading' | t }}</p>
    } @else if (ctx(); as c) {
      <div class="card pay">
        <h1>{{ 'opay.title' | t }}</h1>
        <p class="who">{{ i18n.name(c.studentName, c.studentNameAr) }}</p>

        @if (!c.canPayOnline) {
          <p class="muted">{{ 'opay.unavailable' | t }}</p>
        } @else if (c.outstandingBalance <= 0) {
          <p class="muted">{{ 'opay.nothingDue' | t }}</p>
        } @else {
          <div class="amount">{{ c.outstandingBalance | number: '1.0-2' }} {{ c.currencyCode }}</div>
          <div class="muted small">{{ 'opay.balance' | t }}</div>

          <label class="consent">
            <input type="checkbox" (change)="consent.set($any($event.target).checked)" />
            <span>{{ 'opay.consent' | t }}</span>
          </label>

          @if (error()) { <p class="err">{{ error() }}</p> }

          <button class="btn btn-primary" [disabled]="!consent() || submitting()" (click)="pay()">
            {{ submitting() ? ('opay.redirecting' | t) : ('opay.now' | t) }}
          </button>
        }
      </div>
    } @else {
      <p class="err">{{ 'opay.unavailable' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .pay { max-width: 480px; margin: 1.5rem auto; }
    .who { color: var(--muted); margin-top: -0.4rem; }
    .amount { font-size: 2.4rem; font-weight: 800; margin-top: 1rem; }
    .small { font-size: 0.85rem; }
    .consent { display: flex; gap: 0.6rem; align-items: flex-start; margin: 1.2rem 0; font-size: 0.9rem; cursor: pointer; }
    .consent input { margin-top: 0.2rem; }
    .err { color: var(--warn); }
    button { width: 100%; }
  `,
})
export class PayPage {
  private readonly api = inject(PortalPaymentsApi);
  private readonly route = inject(ActivatedRoute);
  protected readonly i18n = inject(I18n);

  protected readonly ctx = signal<PayableContext | null>(null);
  protected readonly loading = signal(true);
  protected readonly consent = signal(false);
  protected readonly submitting = signal(false);
  protected readonly error = signal<string | null>(null);

  // Present for the parent route (/family/pay/:studentId); absent for the student's own /portal/pay.
  private readonly studentId = this.route.snapshot.paramMap.get('studentId');

  constructor() {
    this.api.context(this.studentId).subscribe({
      next: (c) => {
        this.ctx.set(c);
        this.loading.set(false);
      },
      error: () => this.loading.set(false),
    });
  }

  pay(): void {
    if (!this.consent() || this.submitting()) return;
    this.submitting.set(true);
    this.error.set(null);
    this.api.createIntent(this.studentId, true).subscribe({
      next: (init) => window.location.assign(init.checkoutUrl),
      error: () => {
        this.submitting.set(false);
        this.error.set(this.i18n.t('opay.failed'));
      },
    });
  }
}
