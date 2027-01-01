import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { LessonStoreApi, PortalPaymentsApi } from '../core/api.services';
import { I18n, TPipe } from '../core/i18n';
import { PayerPaymentOptions, PaymentChannel, PaymentOption } from '../core/models';
import { problemText } from '../core/problem-text';

/**
 * "How do you want to pay?" — the center's payment options, the privacy consent and the pay button.
 * Shared by the fees page and a lesson's enroll page. Hosted options leave for the gateway's own
 * page; a kiosk code opens our status page, which shows the code until it is paid.
 */
@Component({
  selector: 'app-pay-methods',
  imports: [DatePipe, DecimalPipe, FormsModule, RouterLink, TPipe],
  template: `
    @if (data(); as d) {
      @if (d.openKioskPayment; as open) {
        <div class="alert alert-warn open-code">
          <span>{{ 'opay.openCode' | t }}</span>
          <strong class="code" dir="ltr">{{ open.code }}</strong>
          <span>
            {{ open.amount | number: '1.0-2' }} {{ open.currencyCode }} ·
            {{ 'opay.kioskValidUntil' | t }} {{ open.expiresAtUtc | date: 'medium' }}
          </span>
          <span>{{ 'opay.openCodeHint' | t }}</span>
          <a routerLink="/pay/return" [queryParams]="{ reference: open.reference }">{{ 'opay.showCode' | t }}</a>
        </div>
      }

      @if (d.options.length > 1) {
        <fieldset class="methods">
          <legend>{{ 'opay.choose' | t }}</legend>
          @for (o of d.options; track o.channel) {
            <label class="method" [class.selected]="channel() === o.channel">
              <input type="radio" name="pay-channel" [value]="o.channel" [checked]="channel() === o.channel"
                     (change)="channel.set(o.channel)" />
              <span>{{ label(o) }}</span>
            </label>
          }
        </fieldset>
      }

      @if (channel() === 'Kiosk') {
        <div class="field">
          <p class="muted small">{{ 'opay.kioskHint' | t }}</p>
          <label for="pay-mobile">{{ 'opay.mobile' | t }}</label>
          <input id="pay-mobile" name="pay-mobile" type="tel" inputmode="tel" autocomplete="tel" dir="ltr"
                 placeholder="01XXXXXXXXX" maxlength="20" [ngModel]="mobile()" (ngModelChange)="mobile.set($event)" />
        </div>
      }

      <label class="consent">
        <input type="checkbox" name="pay-consent" [ngModel]="consent()" (ngModelChange)="consent.set($event)" />
        <span>{{ 'opay.consent' | t }}</span>
      </label>

      @if (error()) { <p class="err" role="alert">{{ error() }}</p> }

      <button class="btn btn-primary wide" type="button" [disabled]="!ready()" (click)="pay()">
        {{ buttonKey() | t }}
      </button>
    } @else if (failed()) {
      <p class="err" role="alert">{{ 'common.error' | t }}</p>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: grid; gap: 0.8rem; }
    .methods { border: 0; padding: 0; margin: 0; display: grid; gap: 0.5rem; }
    .methods legend { font-weight: 650; margin-bottom: 0.4rem; }
    .method {
      display: flex; gap: 0.6rem; align-items: center; cursor: pointer; padding: 0.7rem 0.8rem;
      border: 1px solid var(--line); border-radius: var(--radius-sm);
    }
    .method.selected { border-color: var(--brand); background: var(--brand-soft); }
    .method input, .consent input { width: auto; flex: none; }
    .consent { display: flex; gap: 0.6rem; align-items: flex-start; font-size: 0.88rem; cursor: pointer; }
    .consent input { margin-top: 0.2rem; }
    .open-code { display: grid; gap: 0.25rem; margin: 0; font-size: 0.88rem; }
    .code { font: 800 1.2rem ui-monospace, Consolas, monospace; letter-spacing: 0.06em; justify-self: start; }
    .field p { margin: 0 0 0.6rem; }
    .small { font-size: 0.85rem; }
    .wide { width: 100%; }
    .err { color: var(--danger); margin: 0; }
  `,
})
export class PayMethods {
  /** The child a parent pays for; null when a student pays for themselves. */
  readonly studentId = input<string | null>(null);
  /** Set to buy one lesson instead of settling the fees. */
  readonly lessonId = input<string | null>(null);

  private readonly payments = inject(PortalPaymentsApi);
  private readonly store = inject(LessonStoreApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);

  protected readonly data = signal<PayerPaymentOptions | null>(null);
  protected readonly failed = signal(false);
  protected readonly channel = signal<PaymentChannel | null>(null);
  protected readonly mobile = signal('');
  protected readonly consent = signal(false);
  protected readonly submitting = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly ready = computed(() =>
    this.consent() && !this.submitting() && this.channel() !== null
    && (this.channel() !== 'Kiosk' || this.mobile().trim().length >= 10));
  protected readonly buttonKey = computed(() => {
    const kiosk = this.channel() === 'Kiosk';
    if (this.submitting()) return kiosk ? 'opay.gettingCode' : 'opay.redirecting';
    return kiosk ? 'opay.getCode' : 'opay.now';
  });

  constructor() {
    effect(() => {
      this.data.set(null);
      this.failed.set(false);
      this.payments.options(this.studentId(), this.lessonId()).subscribe({
        next: (d) => {
          this.data.set(d);
          this.channel.set(d.options[0]?.channel ?? null);
        },
        error: () => this.failed.set(true),
      });
    });
  }

  /** "Card / Mobile wallet" — naming the gateway only when two of them offer an online checkout. */
  protected label(option: PaymentOption): string {
    if (option.channel === 'Kiosk') return this.i18n.t('opay.method.Kiosk');
    const methods = option.methods.map((m) => this.i18n.t(`opay.method.${m}`)).join(' / ');
    const hosted = this.data()?.options.filter((o) => o.channel !== 'Kiosk').length ?? 0;
    return hosted > 1 ? `${methods} (${option.channel})` : methods;
  }

  protected pay(): void {
    const channel = this.channel();
    if (!this.ready() || !channel) return;
    this.submitting.set(true);
    this.error.set(null);

    const choice = {
      consentAcknowledged: true,
      channel,
      mobileNumber: channel === 'Kiosk' ? this.mobile().trim() : null,
    };
    const lessonId = this.lessonId();
    const start = lessonId
      ? this.store.checkout(lessonId, choice)
      : this.payments.createIntent(this.studentId(), choice);
    start.subscribe({
      next: (started) => {
        // Off to the gateway's hosted page, which returns to /pay/return?reference=…
        if (started.checkoutUrl) window.location.assign(started.checkoutUrl);
        else void this.router.navigate(['/pay/return'], { queryParams: { reference: started.reference } });
      },
      error: (response: HttpErrorResponse) => {
        this.submitting.set(false);
        this.error.set(problemText(response, this.i18n.t('opay.failed')));
      },
    });
  }
}
