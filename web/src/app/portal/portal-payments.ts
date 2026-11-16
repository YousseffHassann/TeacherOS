import { ResponsiveTable } from '../core/responsive-table';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { PortalPaymentsApi } from '../core/api.services';
import { I18n, TPipe } from '../core/i18n';
import { PayerPayments } from '../core/models';

/**
 * Payments overview, shared by the student portal (/portal/payments — resolves self) and the
 * parent portal (/family/payments/:studentId — a linked child): live balance and status, the
 * per-plan breakdown, the recorded transactions, and the way into the pay flow when the center
 * accepts online payment. Read-only — the actual checkout stays on the pay page.
 */
@Component({
  selector: 'app-portal-payments',
  imports: [ResponsiveTable, DatePipe, DecimalPipe, RouterLink, TPipe],
  template: `
    @if (loading()) {
      <p class="muted">{{ 'common.loading' | t }}</p>
    } @else if (data(); as d) {
      <h1>{{ 'opay.paymentsTitle' | t }}</h1>
      <p class="who muted">{{ i18n.name(d.studentName, d.studentNameAr) }}</p>

      <div class="card summary">
        <div class="summary-row">
          <span class="badge"
                [class.badge-ok]="d.status === 'Paid'"
                [class.badge-warn]="d.status === 'Partial'"
                [class.badge-danger]="d.status === 'Unpaid'">
            {{ 'pay.status.' + d.status | t }}
          </span>
        </div>
        <div class="totals">
          <div class="total">
            <div class="total-value">{{ d.expectedTotal | number: '1.0-2' }}</div>
            <div class="muted small">{{ 'pay.expected' | t }} ({{ d.currencyCode }})</div>
          </div>
          <div class="total">
            <div class="total-value">{{ d.paidTotal | number: '1.0-2' }}</div>
            <div class="muted small">{{ 'pay.paid' | t }} ({{ d.currencyCode }})</div>
          </div>
          <div class="total">
            <div class="total-value" [class.due]="d.outstandingBalance > 0">
              {{ d.outstandingBalance | number: '1.0-2' }}
            </div>
            <div class="muted small">{{ 'pay.balance' | t }} ({{ d.currencyCode }})</div>
          </div>
        </div>
        @if (d.canPayOnline && d.outstandingBalance > 0) {
          <a class="btn btn-primary" [routerLink]="payLink">{{ 'opay.now' | t }}</a>
        }
      </div>

      @if (d.subscriptions.length > 0) {
        <div class="card">
          <h3>{{ 'opay.plans' | t }}</h3>
          <div class="table-wrap">
            <table appResponsiveTable class="table">
              <thead>
                <tr>
                  <th>{{ 'opay.plan' | t }}</th>
                  <th>{{ 'pay.cycle' | t }}</th>
                  <th>{{ 'pay.expected' | t }}</th>
                  <th>{{ 'pay.paid' | t }}</th>
                  <th>{{ 'pay.balance' | t }}</th>
                </tr>
              </thead>
              <tbody>
                @for (sub of d.subscriptions; track sub.subscriptionId) {
                  <tr>
                    <td>
                      {{ sub.planName }}
                      @if (sub.status === 'Ended') {
                        <span class="badge badge-off">
                          {{ 'pay.subEnded' | t }}@if (sub.endDateUtc) { · {{ sub.endDateUtc | date: 'mediumDate' }}}
                        </span>
                      }
                    </td>
                    <td>{{ 'pay.cycle.' + sub.billingCycle | t }}</td>
                    <td>{{ sub.expected | number: '1.0-2' }}</td>
                    <td>{{ sub.paid | number: '1.0-2' }}</td>
                    <td [class.due]="sub.balance > 0">{{ sub.balance | number: '1.0-2' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </div>
      }

      <div class="card">
        <h3>{{ 'opay.historyTitle' | t }}</h3>
        @if (d.transactions.length === 0) {
          <p class="muted">{{ 'opay.noHistory' | t }}</p>
        } @else {
          <div class="table-wrap">
            <table appResponsiveTable class="table">
              <thead>
                <tr>
                  <th>{{ 'opay.date' | t }}</th>
                  <th>{{ 'pay.method' | t }}</th>
                  <th>{{ 'pay.reference' | t }}</th>
                  <th>{{ 'pay.amount' | t }}</th>
                </tr>
              </thead>
              <tbody>
                @for (tx of d.transactions; track tx.id) {
                  <tr>
                    <td>{{ tx.paymentDateUtc | date: 'mediumDate' }}</td>
                    <td>{{ tx.paymentMethod || '—' }}</td>
                    <td class="muted">{{ tx.referenceNumber || '—' }}</td>
                    <td><strong>{{ tx.amount | number: '1.0-2' }}</strong> {{ tx.currencyCode }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </div>
    } @else {
      <p class="err">{{ 'opay.unavailable' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .who { margin-top: -0.4rem; }
    .summary { margin-bottom: 1rem; }
    .summary-row { display: flex; align-items: center; gap: 0.8rem; }
    .totals { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 130px), 1fr)); gap: 0.8rem; margin: 1rem 0; }
    .total { background: var(--raised); border: 1px solid var(--line); border-radius: var(--radius-sm); padding: 0.7rem 0.9rem; }
    .total-value { font-size: 1.6rem; font-weight: 750; }
    .total-value.due, td.due { color: var(--warn); font-weight: 700; }
    .small { font-size: 0.8rem; }
    .table-wrap { overflow-x: auto; }
    .err { color: var(--warn); }
    h3 { margin-bottom: 0.6rem; }
  `,
})
export class PortalPaymentsPage {
  private readonly api = inject(PortalPaymentsApi);
  private readonly route = inject(ActivatedRoute);
  protected readonly i18n = inject(I18n);

  protected readonly data = signal<PayerPayments | null>(null);
  protected readonly loading = signal(true);

  // Present for the parent route (/family/payments/:studentId); absent for /portal/payments.
  private readonly studentId = this.route.snapshot.paramMap.get('studentId');
  protected readonly payLink = this.studentId ? ['/family/pay', this.studentId] : ['/portal/pay'];

  constructor() {
    this.api.history(this.studentId).subscribe({
      next: (d) => {
        this.data.set(d);
        this.loading.set(false);
      },
      error: () => this.loading.set(false),
    });
  }
}
