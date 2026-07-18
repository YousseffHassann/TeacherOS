import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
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
}

/** PlatformAdmin-only: approve or reject self-registered centers. */
@Component({
  selector: 'app-center-approvals',
  imports: [DatePipe, TPipe],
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
          <table class="table">
            <thead>
              <tr>
                <th>{{ 'adminCenters.center' | t }}</th>
                <th>{{ 'adminCenters.owner' | t }}</th>
                <th>{{ 'common.email' | t }}</th>
                <th>{{ 'adminCenters.requested' | t }}</th>
                <th>{{ 'common.status' | t }}</th>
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
  styles: `
    .page-head select { border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.7rem; }
    .actions { display: flex; gap: 0.4rem; }
    .btn-sm { padding: 0.3rem 0.8rem; font-size: 0.85rem; }
    .btn-outline-danger { background: none; color: var(--danger, #c33); border: 1px solid currentColor; }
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

  private mutate(request: ReturnType<AdminTenantsApi['approve']>, successText: string): void {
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
