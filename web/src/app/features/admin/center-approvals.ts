import { ResponsiveTable } from '../../core/responsive-table';
import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem } from '../../core/models';

export interface TenantAdminListItem {
  id: string;
  name: string;
  approvalStatus: 'Pending' | 'Approved' | 'Rejected';
  isActive: boolean;
  createdAtUtc: string;
  approvedAtUtc: string | null;
  ownerName: string | null;
  ownerEmail: string | null;
  subscribedUntilUtc: string | null;
  subscriptionState: 'Active' | 'Grace' | 'Expired';
  /** billableStudents × pricePerStudent. */
  monthlyPrice: number;
  /** Per-student monthly price (the center's own, or the platform default). */
  pricePerStudent: number;
  /** Active, approved, non-deleted students: the ones the center pays for. */
  billableStudents: number;
  /** May broadcast live lessons through the protected streaming provider (billed to the platform). */
  protectedLiveEnabled: boolean;
}

@Injectable({ providedIn: 'root' })
export class AdminTenantsApi {
  private readonly http = inject(HttpClient);
  private readonly base = `${environment.apiUrl}/admin/tenants`;

  list(status?: string): Observable<TenantAdminListItem[]> {
    const params = status ? new HttpParams().set('status', status) : undefined;
    return this.http.get<TenantAdminListItem[]>(this.base, { params });
  }

  approve(id: string): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/approve`, {});
  }

  reject(id: string): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/reject`, {});
  }

  deactivate(id: string): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/deactivate`, {});
  }

  reactivate(id: string): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/reactivate`, {});
  }

  recordPayment(id: string, months: number, note: string | null): Observable<unknown> {
    return this.http.post(`${this.base}/${id}/billing/payments`, { months, amount: null, note });
  }

  setPrice(id: string, pricePerStudentEgp: number | null): Observable<void> {
    return this.http.put<void>(`${this.base}/${id}/billing/price`, { pricePerStudentEgp });
  }

  setProtectedLive(id: string, enabled: boolean): Observable<void> {
    return this.http.put<void>(`${this.base}/${id}/protected-live`, { enabled });
  }
}

/** PlatformAdmin-only: approve or reject self-registered centers. */
@Component({
  selector: 'app-center-approvals',
  imports: [ResponsiveTable, DatePipe, DecimalPipe, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'adminCenters.title' | t }}</h1>
      <select [value]="filter()" (change)="setFilter($any($event.target).value)">
        <option value="Pending">{{ 'adminCenters.pending' | t }}</option>
        <option value="">{{ 'adminCenters.all' | t }}</option>
      </select>
    </div>

    @if (message()) {
      <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ message() }}</div>
    }

    <div class="card">
      @if (centers(); as list) {
        @if (list.length === 0) {
          <p class="muted">{{ 'adminCenters.empty' | t }}</p>
        } @else {
          <table appResponsiveTable class="table">
            <thead>
              <tr>
                <th>{{ 'adminCenters.center' | t }}</th>
                <th>{{ 'adminCenters.owner' | t }}</th>
                <th>{{ 'common.email' | t }}</th>
                <th>{{ 'adminCenters.requested' | t }}</th>
                <th>{{ 'common.status' | t }}</th>
                <th>{{ 'adminCenters.billing' | t }}</th>
                <th>{{ 'common.actions' | t }}</th>
              </tr>
            </thead>
            <tbody>
              @for (center of list; track center.id) {
                <tr>
                  <td>{{ center.name }}</td>
                  <td>{{ center.ownerName ?? '—' }}</td>
                  <td dir="ltr">{{ center.ownerEmail ?? '—' }}</td>
                  <td>{{ center.createdAtUtc | date: 'medium' }}</td>
                  <td>
                    <span class="badge"
                          [class.badge-ok]="center.approvalStatus === 'Approved'"
                          [class.badge-off]="center.approvalStatus !== 'Approved'">
                      {{ 'adminCenters.status' + center.approvalStatus | t }}
                    </span>
                    @if (center.approvalStatus === 'Approved' && !center.isActive) {
                      <span class="badge badge-danger">{{ 'adminCenters.deactivated' | t }}</span>
                    }
                  </td>
                  <td>
                    @if (center.approvalStatus === 'Approved') {
                      <span class="badge"
                            [class.badge-ok]="center.subscriptionState === 'Active'"
                            [class.badge-warn]="center.subscriptionState === 'Grace'"
                            [class.badge-danger]="center.subscriptionState === 'Expired'">
                        {{ 'billing.state' + center.subscriptionState | t }}
                      </span>
                      <div class="muted billing-detail">
                        @if (center.subscribedUntilUtc) {
                          {{ 'billing.paidUntil' | t }} {{ center.subscribedUntilUtc | date: 'mediumDate' }} ·
                        }
                        {{ center.billableStudents }} {{ 'billing.students' | t }} ×
                        {{ center.pricePerStudent | number: '1.0-2' }} =
                        <strong>{{ center.monthlyPrice | number: '1.0-2' }} EGP/{{ 'billing.month' | t }}</strong>
                      </div>
                    } @else { — }
                  </td>
                  <td class="actions">
                    @if (center.approvalStatus === 'Pending') {
                      <button class="btn btn-sm" [disabled]="busy()" (click)="approve(center)">
                        {{ 'adminCenters.approve' | t }}
                      </button>
                      <button class="btn btn-sm btn-outline-danger" [disabled]="busy()" (click)="reject(center)">
                        {{ 'adminCenters.reject' | t }}
                      </button>
                    }
                    @if (center.approvalStatus === 'Approved') {
                      <div class="billing-controls">
                        <input type="number" #months value="1" min="1" max="24"
                               [title]="'adminCenters.months' | t" />
                        <button class="btn btn-sm" [disabled]="busy()"
                                (click)="recordPayment(center, months.value)">
                          {{ 'adminCenters.recordPayment' | t }}
                        </button>
                        <input type="number" #price [value]="center.pricePerStudent" min="0" step="0.5"
                               [title]="'adminCenters.priceEgp' | t" />
                        <button class="btn btn-sm btn-outline" [disabled]="busy()"
                                (click)="setPrice(center, price.value)">
                          {{ 'adminCenters.setPrice' | t }}
                        </button>
                      </div>
                      <button class="btn btn-sm btn-outline" [disabled]="busy()"
                              [title]="'adminCenters.protectedLiveHint' | t" (click)="toggleProtectedLive(center)">
                        {{ (center.protectedLiveEnabled ? 'adminCenters.protectedLiveOn' : 'adminCenters.protectedLiveOff') | t }}
                      </button>
                      @if (center.isActive) {
                        <button class="btn btn-sm btn-outline-danger" [disabled]="busy()" (click)="deactivate(center)">
                          {{ 'adminCenters.deactivate' | t }}
                        </button>
                      } @else {
                        <button class="btn btn-sm" [disabled]="busy()" (click)="reactivate(center)">
                          {{ 'adminCenters.reactivate' | t }}
                        </button>
                      }
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .page-head select { border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.7rem; }
    .actions { display: flex; gap: 0.4rem; flex-wrap: wrap; align-items: center; }
    .btn-sm { padding: 0.3rem 0.8rem; font-size: 0.85rem; }
    .btn-outline-danger { background: none; color: var(--danger, #c33); border: 1px solid currentColor; }
    .billing-detail { font-size: 0.78rem; margin-top: 0.25rem; }
    .billing-controls { display: flex; gap: 0.3rem; align-items: center; flex-wrap: wrap; }
    .billing-controls input { width: 4.5rem; border: 1px solid var(--line); border-radius: 8px; padding: 0.3rem 0.4rem; }
  `,
})
export class CenterApprovalsPage {
  private readonly api = inject(AdminTenantsApi);
  private readonly i18n = inject(I18n);

  protected readonly centers = signal<TenantAdminListItem[] | null>(null);
  protected readonly filter = signal('Pending');
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);

  constructor() {
    this.reload();
  }

  setFilter(value: string): void {
    this.filter.set(value);
    this.reload();
  }

  approve(center: TenantAdminListItem): void {
    this.mutate(this.api.approve(center.id), `${this.i18n.t('adminCenters.approved')} — ${center.name}`);
  }

  reject(center: TenantAdminListItem): void {
    this.mutate(this.api.reject(center.id), `${this.i18n.t('adminCenters.rejected')} — ${center.name}`);
  }

  deactivate(center: TenantAdminListItem): void {
    this.mutate(this.api.deactivate(center.id), `${this.i18n.t('adminCenters.deactivatedMsg')} — ${center.name}`);
  }

  reactivate(center: TenantAdminListItem): void {
    this.mutate(this.api.reactivate(center.id), `${this.i18n.t('adminCenters.reactivatedMsg')} — ${center.name}`);
  }

  recordPayment(center: TenantAdminListItem, monthsRaw: string): void {
    const months = Math.trunc(Number(monthsRaw));
    if (!Number.isFinite(months) || months < 1 || months > 24) return;
    this.mutate(
      this.api.recordPayment(center.id, months, null),
      `${this.i18n.t('adminCenters.paymentRecorded')} — ${center.name}`,
    );
  }

  setPrice(center: TenantAdminListItem, priceRaw: string): void {
    const price = Number(priceRaw);
    if (!Number.isFinite(price) || price < 0) return;
    this.mutate(
      this.api.setPrice(center.id, price),
      `${this.i18n.t('adminCenters.priceSaved')} — ${center.name}`,
    );
  }

  toggleProtectedLive(center: TenantAdminListItem): void {
    const enable = !center.protectedLiveEnabled;
    this.mutate(
      this.api.setProtectedLive(center.id, enable),
      `${this.i18n.t(enable ? 'adminCenters.protectedLiveEnabledMsg' : 'adminCenters.protectedLiveDisabledMsg')} — ${center.name}`,
    );
  }

  private mutate(request: Observable<unknown>, successText: string): void {
    this.busy.set(true);
    this.message.set(null);
    request.subscribe({
      next: () => {
        this.message.set(successText);
        this.isError.set(false);
        this.busy.set(false);
        this.reload();
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.message.set(problem?.detail ?? this.i18n.t('common.error'));
        this.isError.set(true);
        this.busy.set(false);
      },
    });
  }

  private reload(): void {
    this.centers.set(null);
    this.api.list(this.filter() || undefined).subscribe((list) => this.centers.set(list));
  }
}
