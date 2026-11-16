import { ResponsiveTable } from '../../core/responsive-table';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { BillingApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { ApiProblem, TenantSubscription } from '../../core/models';

/**
 * The center's Muthabr subscription: current state, renewal (Paymob hosted checkout when the
 * platform offers it, otherwise "contact us"), and payment history. Paymob redirects back here
 * with ?reference=… — the webhook is what actually credits, so that arrival only means
 * "refresh and show a processing note until the state moves".
 */
@Component({
  selector: 'app-billing-page',
  imports: [ResponsiveTable, DatePipe, DecimalPipe, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'billing.title' | t }}</h1>
    </div>

    @if (returned() && data()?.subscription?.state !== 'Active') {
      <div class="alert alert-warn">{{ 'billing.processing' | t }}</div>
    }
    @if (error()) {
      <div class="alert alert-danger">{{ error() }}</div>
    }

    @if (data(); as d) {
      <div class="card status-card">
        <div class="status-row">
          <span class="badge"
                [class.badge-ok]="d.subscription.state === 'Active'"
                [class.badge-warn]="d.subscription.state === 'Grace'"
                [class.badge-danger]="d.subscription.state === 'Expired'">
            {{ 'billing.state' + d.subscription.state | t }}
          </span>
          @if (d.subscription.paidUntilUtc) {
            <span>{{ 'billing.paidUntil' | t }} <strong>{{ d.subscription.paidUntilUtc | date: 'mediumDate' }}</strong></span>
          }
          @if (d.subscription.state === 'Grace' && d.subscription.graceEndsUtc) {
            <span class="grace-note">{{ 'billing.graceUntil' | t }} {{ d.subscription.graceEndsUtc | date: 'mediumDate' }}</span>
          }
        </div>

        <div class="price">
          {{ d.monthlyPrice | number: '1.0-2' }} {{ d.currencyCode }}
          <span class="muted">/ {{ 'billing.month' | t }}</span>
        </div>
        <p class="breakdown">
          {{ d.billableStudents }} {{ 'billing.students' | t }} ×
          {{ d.pricePerStudent | number: '1.0-2' }} {{ d.currencyCode }} {{ 'billing.perStudent' | t }}
        </p>
        <p class="muted basis">{{ 'billing.priceBasis' | t }}</p>

        @if (d.canPayOnline) {
          <button class="btn" [disabled]="paying()" (click)="pay()">
            {{ (paying() ? 'billing.redirecting' : 'billing.payMonth') | t }}
          </button>
        } @else {
          <p class="muted">{{ 'billing.manualOnly' | t }}</p>
        }
      </div>

      <div class="card">
        <h3>{{ 'billing.history' | t }}</h3>
        @if (d.payments.length === 0) {
          <p class="muted">{{ 'billing.noPayments' | t }}</p>
        } @else {
          <table appResponsiveTable class="table">
            <thead>
              <tr>
                <th>{{ 'billing.date' | t }}</th>
                <th>{{ 'billing.method' | t }}</th>
                <th>{{ 'billing.months' | t }}</th>
                <th>{{ 'billing.amount' | t }}</th>
                <th>{{ 'common.status' | t }}</th>
                <th>{{ 'billing.paidUntil' | t }}</th>
              </tr>
            </thead>
            <tbody>
              @for (payment of d.payments; track payment.id) {
                <tr>
                  <td>{{ payment.createdAtUtc | date: 'mediumDate' }}</td>
                  <td>
                    {{ 'billing.method' + payment.method | t }}
                    @if (payment.note) { <span class="muted note">{{ payment.note }}</span> }
                  </td>
                  <td>{{ payment.months }}</td>
                  <td>
                    {{ payment.amount | number: '1.0-2' }} {{ payment.currencyCode }}
                    @if (payment.studentCount !== null && payment.pricePerStudent !== null) {
                      <span class="muted note">{{ payment.studentCount }} {{ 'billing.students' | t }} × {{ payment.pricePerStudent | number: '1.0-2' }}</span>
                    }
                  </td>
                  <td>
                    <span class="badge"
                          [class.badge-ok]="payment.status === 'Paid'"
                          [class.badge-warn]="payment.status === 'Pending'"
                          [class.badge-danger]="payment.status === 'Failed'">
                      {{ 'billing.status' + payment.status | t }}
                    </span>
                  </td>
                  <td>{{ payment.paidUntilUtc ? (payment.paidUntilUtc | date: 'mediumDate') : '—' }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .status-card { margin-bottom: 1rem; }
    .status-row { display: flex; gap: 0.8rem; align-items: center; flex-wrap: wrap; }
    .grace-note { color: var(--danger); font-weight: 600; }
    .price { font-size: 2rem; font-weight: 800; margin: 0.8rem 0 0.2rem; }
    .breakdown { margin: 0 0 0.2rem; font-weight: 600; }
    .basis { margin: 0 0 0.8rem; font-size: 0.85rem; }
    .note { display: block; font-size: 0.8rem; }
    h3 { margin-bottom: 0.6rem; }
  `,
})
export class BillingPage {
  private readonly api = inject(BillingApi);
  private readonly route = inject(ActivatedRoute);

  protected readonly data = signal<TenantSubscription | null>(null);
  protected readonly paying = signal(false);
  protected readonly error = signal<string | null>(null);
  /** True when arriving back from Paymob (?reference=…). */
  protected readonly returned = signal(false);

  constructor() {
    this.returned.set(!!this.route.snapshot.queryParamMap.get('reference'));
    this.reload();
  }

  pay(): void {
    this.paying.set(true);
    this.error.set(null);
    this.api.checkout().subscribe({
      next: (checkout) => window.location.assign(checkout.checkoutUrl),
      error: (response: HttpErrorResponse) => {
        this.paying.set(false);
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Could not start the payment.');
      },
    });
  }

  private reload(): void {
    this.api.subscription().subscribe((subscription) => this.data.set(subscription));
  }
}
