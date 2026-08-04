import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PaymentsApi, StudentsApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import {
  ApiProblem,
  PagedResult,
  PaymentPlan,
  PaymentTransactionInfo,
  StudentListItem,
  StudentPaymentStatus,
  WhatsAppContact,
} from '../../core/models';
import { WhatsAppShareList } from '../notifications/whatsapp-share';

@Component({
  selector: 'app-payments-page',
  imports: [DatePipe, FormsModule, RouterLink, TPipe, WhatsAppShareList],
  template: `
    <div class="page-head">
      <h1>{{ 'pay.title' | t }}</h1>
      <button class="btn" [disabled]="busy()" (click)="sendReminders()">{{ 'pay.sendReminders' | t }}</button>
    </div>

    @if (message()) {
      <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ message() }}</div>
    }

    <app-whatsapp-share [contacts]="whatsAppContacts()" />

    <div class="columns">
      <div class="card">
        <h3>{{ 'pay.overdue' | t }}</h3>
        @if (overdue(); as list) {
          @if (list.length === 0) {
            <p class="muted">{{ 'pay.noOverdue' | t }}</p>
          } @else {
            <table class="table">
              <thead>
                <tr>
                  <th>{{ 'pay.student' | t }}</th>
                  <th>{{ 'pay.expected' | t }}</th>
                  <th>{{ 'pay.paid' | t }}</th>
                  <th>{{ 'pay.balance' | t }}</th>
                </tr>
              </thead>
              <tbody>
                @for (entry of list; track entry.studentId) {
                  <tr>
                    <td>
                      <a [routerLink]="['/students', entry.studentId, 'edit']">{{ i18n.name(entry.studentName, entry.studentNameAr) }}</a>
                      @if (perSessionDue(entry); as due) {
                        <span class="badge badge-warn perses">{{ 'pay.perSessionDue' | t }} · {{ due }}</span>
                      }
                    </td>
                    <td>{{ entry.expectedTotal }}</td>
                    <td>{{ entry.paidTotal }}</td>
                    <td class="balance">{{ entry.balance }}</td>
                  </tr>
                }
              </tbody>
            </table>
          }
        } @else {
          <p class="muted">{{ 'common.loading' | t }}</p>
        }
      </div>

      <div class="card">
        <h3>{{ 'pay.record' | t }}</h3>
        <div class="field">
          <label>{{ 'pay.student' | t }}</label>
          <label class="pick-all">
            <input type="checkbox" [checked]="allSelected()" (change)="toggleAll()" />
            {{ 'pay.selectAllStudents' | t }}
          </label>
          <div class="student-picker">
            @for (student of students(); track student.id) {
              <label class="pick-row">
                <input type="checkbox" [checked]="selected().has(student.id)" (change)="toggle(student.id)" />
                {{ i18n.name(student.fullName, student.fullNameAr) }}
              </label>
            }
          </div>
        </div>
        <div class="row">
          <div class="field">
            <label>{{ 'pay.amount' | t }}</label>
            <input type="number" min="1" [(ngModel)]="recordAmount" dir="ltr" />
          </div>
          <div class="field">
            <label>{{ 'pay.method' | t }}</label>
            <select [(ngModel)]="recordMethod">
              <option value="Cash">{{ 'pay.cash' | t }}</option>
              <option value="BankTransfer">{{ 'pay.transfer' | t }}</option>
              <option value="Wallet">{{ 'pay.wallet' | t }}</option>
            </select>
          </div>
          <div class="field">
            <label>{{ 'pay.reference' | t }}</label>
            <input [(ngModel)]="recordReference" dir="ltr" />
          </div>
        </div>
        <button class="btn" [disabled]="selected().size === 0 || !recordAmount || busy()" (click)="record()">
          {{ 'pay.record' | t }} ({{ selected().size }})
        </button>

        <h3 class="plans-title">{{ 'pay.plans' | t }}</h3>
        @for (plan of plans(); track plan.id) {
          <div class="plan-row">
            <span>{{ plan.name }}</span>
            <span class="muted">{{ plan.amount }} {{ plan.currencyCode }} · {{ 'pay.cycle.' + plan.billingCycle | t }}</span>
            <button class="btn btn-outline assign-btn" [disabled]="busy()" (click)="assignAll(plan)">
              {{ 'pay.assignAll' | t }}
            </button>
          </div>
        }
        <div class="row plan-add">
          <input [placeholder]="'pay.planName' | t" [(ngModel)]="planName" />
          <input type="number" min="1" [placeholder]="'pay.amount' | t" [(ngModel)]="planAmount" dir="ltr" />
          <select [(ngModel)]="planCycle">
            <option value="Monthly">{{ 'pay.cycle.Monthly' | t }}</option>
            <option value="Quarterly">{{ 'pay.cycle.Quarterly' | t }}</option>
            <option value="OneTime">{{ 'pay.cycle.OneTime' | t }}</option>
            <option value="PerSession">{{ 'pay.cycle.PerSession' | t }}</option>
          </select>
          <button class="btn btn-outline" [disabled]="!planName.trim() || !planAmount" (click)="addPlan()">
            {{ 'common.add' | t }}
          </button>
        </div>
      </div>
    </div>

    <div class="card transactions">
      <h3>{{ 'pay.transactions' | t }}</h3>
      @if (transactions(); as r) {
        <table class="table">
          <tbody>
            @for (tx of r.items; track tx.id) {
              <tr>
                <td>{{ i18n.name(tx.studentName, tx.studentNameAr) }}</td>
                <td>{{ tx.amount }} {{ tx.currencyCode }}</td>
                <td>{{ tx.paymentDateUtc | date: 'medium' }}</td>
                <td>{{ tx.paymentMethod ?? '—' }}</td>
                <td class="muted">{{ tx.referenceNumber ?? '' }}</td>
              </tr>
            } @empty {
              <tr><td class="muted">—</td></tr>
            }
          </tbody>
        </table>
      }
    </div>
  `,
  styles: `
    .columns { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 1rem; }
    .balance { color: var(--danger); font-weight: 700; }
    .row { display: flex; gap: 0.6rem; flex-wrap: wrap; }
    .row .field { flex: 1; min-width: 120px; }
    .plans-title { margin-top: 1.4rem; }
    .student-picker {
      max-height: 190px; overflow-y: auto; border: 1px solid var(--line);
      border-radius: 8px; padding: 0.35rem 0.6rem; display: grid; gap: 0.15rem;
    }
    .pick-row, .pick-all { display: flex; align-items: center; gap: 0.5rem; font-size: 0.92rem; cursor: pointer; }
    .pick-all { margin-bottom: 0.35rem; color: var(--ink-soft); }
    .plan-row { display: flex; justify-content: space-between; align-items: center; gap: 0.6rem; padding: 0.4rem 0; border-bottom: 1px solid var(--line); }
    .assign-btn { padding: 0.25rem 0.7rem; font-size: 0.8rem; min-height: 0; }
    .plan-add { margin-top: 0.7rem; align-items: center; }
    .plan-add input, .plan-add select { flex: 1; min-width: 100px; border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.6rem; }
    .transactions { margin-top: 1rem; }
  `,
})
export class PaymentsPage {
  private readonly api = inject(PaymentsApi);
  private readonly dialog = inject(DialogService);
  private readonly studentsApi = inject(StudentsApi);
  protected readonly i18n = inject(I18n);

  protected readonly overdue = signal<StudentPaymentStatus[] | null>(null);
  protected readonly plans = signal<PaymentPlan[]>([]);
  protected readonly students = signal<StudentListItem[]>([]);
  protected readonly transactions = signal<PagedResult<PaymentTransactionInfo> | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly whatsAppContacts = signal<WhatsAppContact[]>([]);
  protected readonly isError = signal(false);

  protected readonly selected = signal<Set<string>>(new Set());
  protected recordAmount: number | null = null;
  protected recordMethod = 'Cash';
  protected recordReference = '';
  protected planName = '';
  protected planAmount: number | null = null;
  protected planCycle = 'Monthly';

  /** Unpaid attended sessions across this student's per-session plans (0 when none),
   *  so the overdue list distinguishes per-session dues from time-based overdue. */
  protected perSessionDue(entry: StudentPaymentStatus): number {
    return entry.subscriptions
      .filter((s) => s.billingCycle === 'PerSession' && s.balance > 0)
      .reduce((sum, s) => sum + (s.planAmount > 0 ? Math.round(s.balance / s.planAmount) : 0), 0);
  }

  constructor() {
    this.studentsApi.list(1, 100).subscribe((r) => this.students.set(r.items));
    this.reload();
  }

  record(): void {
    const ids = [...this.selected()];
    if (ids.length === 0 || !this.recordAmount) return;
    this.busy.set(true);
    this.api.recordBulk(ids, this.recordAmount, this.recordMethod, this.recordReference || null)
      .subscribe({
        next: (result) => {
          this.recordAmount = null;
          this.recordReference = '';
          this.selected.set(new Set());
          this.notify(`${this.i18n.t('pay.recorded')} × ${result.recordedCount}`, false);
          this.reload();
        },
        error: (response: HttpErrorResponse) => this.fail(response),
      });
  }

  toggle(id: string): void {
    this.selected.update((set) => {
      const next = new Set(set);
      if (next.has(id)) next.delete(id); else next.add(id);
      return next;
    });
  }

  allSelected(): boolean {
    return this.students().length > 0 && this.selected().size === this.students().length;
  }

  toggleAll(): void {
    this.selected.set(this.allSelected() ? new Set() : new Set(this.students().map((s) => s.id)));
  }

  addPlan(): void {
    if (!this.planName.trim() || !this.planAmount) return;
    this.api.createPlan(this.planName.trim(), this.planAmount, this.planCycle).subscribe({
      next: () => {
        this.planName = '';
        this.planAmount = null;
        this.reload();
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  async assignAll(plan: PaymentPlan): Promise<void> {
    const confirmed = await this.dialog.confirm({
      title: this.i18n.t('pay.assignAll'),
      message: this.i18n.t('pay.assignAllConfirm').replace('{plan}', plan.name),
      confirmText: this.i18n.t('pay.assignAll'),
    });
    if (!confirmed) return;
    this.busy.set(true);
    this.api.subscribeAll(plan.id).subscribe({
      next: (result) => {
        this.notify(
          `${this.i18n.t('pay.assignedTo')} ${result.subscribedCount} · ${this.i18n.t('pay.assignSkipped')} ${result.skippedCount}`,
          false,
        );
        this.reload();
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  sendReminders(): void {
    this.busy.set(true);
    this.api.sendReminders().subscribe({
      next: (result) => {
        this.whatsAppContacts.set(result.whatsAppContacts ?? []);
        this.notify(`${result.notifiedUsers} ${this.i18n.t('pay.remindersSent')}`, false);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  private reload(): void {
    this.api.overdue().subscribe((list) => this.overdue.set(list));
    this.api.plans().subscribe((list) => this.plans.set(list));
    this.api.transactions(1, 10).subscribe((r) => this.transactions.set(r));
    this.busy.set(false);
  }

  private notify(text: string, error: boolean): void {
    this.message.set(text);
    this.isError.set(error);
    this.busy.set(false);
  }

  private fail(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    const fieldError = problem?.errors ? Object.values(problem.errors)[0]?.[0] : null;
    this.notify(fieldError ?? problem?.detail ?? this.i18n.t('common.error'), true);
  }
}
