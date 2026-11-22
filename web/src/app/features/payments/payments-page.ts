import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { GroupsApi, PaymentsApi, StudentsApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import {
  ApiProblem,
  Group,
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
  imports: [ResponsiveTable, DatePipe, FormsModule, RouterLink, TPipe, WhatsAppShareList],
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
            <table appResponsiveTable class="table">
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
          <input
            type="search"
            class="student-search"
            [placeholder]="'pay.searchStudents' | t"
            [ngModel]="studentSearch()"
            (ngModelChange)="studentSearch.set($event)"
          />
          <label class="pick-all">
            <input type="checkbox" [checked]="allSelected()" (change)="toggleAll()" />
            {{ 'pay.selectAllStudents' | t }}
          </label>
          <div class="student-picker">
            @for (student of filteredStudents(); track student.id) {
              <label class="pick-row">
                <input type="checkbox" [checked]="selected().has(student.id)" (change)="toggle(student.id)" />
                {{ i18n.name(student.fullName, student.fullNameAr) }}
              </label>
            } @empty {
              <span class="muted">{{ 'pay.noStudentsMatch' | t }}</span>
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
            @if (plan.isAssigned) {
              <span class="muted hint">{{ 'pay.planAssigned' | t }}</span>
            } @else {
              <button type="button" class="btn btn-outline assign-btn danger" [disabled]="busy()"
                      (click)="deletePlan(plan)">
                {{ 'common.delete' | t }}
              </button>
            }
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

        <h4 class="assign-title">{{ 'pay.assignPlan' | t }}</h4>
        <div class="row plan-add">
          <select [(ngModel)]="assignPlanId">
            <option value="">{{ 'pay.choosePlan' | t }}</option>
            @for (plan of plans(); track plan.id) {
              <option [value]="plan.id">{{ plan.name }}</option>
            }
          </select>
          <select [(ngModel)]="assignTarget">
            <option value="all">{{ 'pay.target.all' | t }}</option>
            <option value="group">{{ 'pay.target.group' | t }}</option>
            <option value="students">{{ 'pay.target.students' | t }} ({{ selected().size }})</option>
          </select>
          @if (assignTarget === 'group') {
            <select [(ngModel)]="assignGroupId">
              <option value="">{{ 'pay.chooseGroup' | t }}</option>
              @for (group of groups(); track group.id) {
                <option [value]="group.id">{{ group.name }} · {{ group.courseTitle }} ({{ group.activeStudentCount }})</option>
              }
            </select>
          }
          <button class="btn btn-outline" [disabled]="!canAssign() || busy()" (click)="assign()">
            {{ 'pay.assign' | t }}
          </button>
        </div>
        @if (assignTarget === 'students') {
          <p class="muted hint">{{ 'pay.target.studentsHint' | t }}</p>
        }
      </div>
    </div>

    <div class="card transactions">
      <h3>{{ 'pay.transactions' | t }}</h3>
      @if (transactions(); as r) {
        <table appResponsiveTable class="table">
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
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .columns { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 340px), 1fr)); gap: 1rem; }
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
    .student-search { margin-bottom: 0.45rem; }
    .plan-row { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 0.6rem; padding: 0.4rem 0; border-bottom: 1px solid var(--line); }
    .danger { color: var(--danger); border-color: var(--danger); }
    .assign-btn { padding: 0.25rem 0.7rem; font-size: 0.8rem; min-height: 0; }
    .plan-add { margin-top: 0.7rem; align-items: center; }
    .plan-add input, .plan-add select { flex: 1; min-width: 100px; border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.6rem; }
    .assign-title { margin: 1.1rem 0 0; }
    .hint { font-size: 0.82rem; margin: 0.35rem 0 0; }
    .transactions { margin-top: 1rem; }
  `,
})
export class PaymentsPage {
  private readonly api = inject(PaymentsApi);
  private readonly dialog = inject(DialogService);
  private readonly studentsApi = inject(StudentsApi);
  private readonly groupsApi = inject(GroupsApi);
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
  protected readonly studentSearch = signal('');
  protected readonly filteredStudents = computed(() => {
    const query = normalizeSearch(this.studentSearch());
    if (!query) return this.students();
    return this.students().filter((s) =>
      [s.fullName, s.fullNameAr, s.phoneNumber].some((v) => v && normalizeSearch(v).includes(query)),
    );
  });
  protected recordAmount: number | null = null;
  protected recordMethod = 'Cash';
  protected recordReference = '';
  protected planName = '';
  protected planAmount: number | null = null;
  protected planCycle = 'Monthly';
  protected readonly groups = signal<Group[]>([]);
  protected assignPlanId = '';
  protected assignTarget: 'all' | 'group' | 'students' = 'all';
  protected assignGroupId = '';

  /** Unpaid attended sessions across this student's per-session plans (0 when none),
   *  so the overdue list distinguishes per-session dues from time-based overdue. */
  protected perSessionDue(entry: StudentPaymentStatus): number {
    return entry.subscriptions
      .filter((s) => s.billingCycle === 'PerSession' && s.balance > 0)
      .reduce((sum, s) => sum + (s.planAmount > 0 ? Math.round(s.balance / s.planAmount) : 0), 0);
  }

  constructor() {
    this.loadAllStudents();
    this.groupsApi.list(1, 100).subscribe((r) => this.groups.set(r.items));
    this.reload();
  }

  /** The API caps a page at 100, so fetch every page; otherwise students past
   *  the first 100 would be missing from the picker and its search. */
  private loadAllStudents(): void {
    const pageSize = 100;
    this.studentsApi.list(1, pageSize).subscribe((first) => {
      this.students.set(first.items);
      if (first.totalPages <= 1) return;
      const rest = Array.from({ length: first.totalPages - 1 }, (_, i) => this.studentsApi.list(i + 2, pageSize));
      forkJoin(rest).subscribe((pages) =>
        this.students.set([...first.items, ...pages.flatMap((p) => p.items)]),
      );
    });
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

  /** "Select all" acts on the students currently visible, so a search can narrow it. */
  allSelected(): boolean {
    const visible = this.filteredStudents();
    const selected = this.selected();
    return visible.length > 0 && visible.every((s) => selected.has(s.id));
  }

  toggleAll(): void {
    const visibleIds = this.filteredStudents().map((s) => s.id);
    const deselect = this.allSelected();
    this.selected.update((set) => {
      const next = new Set(set);
      for (const id of visibleIds) {
        if (deselect) next.delete(id); else next.add(id);
      }
      return next;
    });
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

  async deletePlan(plan: PaymentPlan): Promise<void> {
    if (this.busy() || plan.isAssigned) return;
    const confirmed = await this.dialog.confirm({
      title: this.i18n.t('pay.deletePlan'),
      message: this.i18n.t('pay.deletePlanConfirm').replace('{plan}', plan.name),
      confirmText: this.i18n.t('common.delete'),
      danger: true,
    });
    if (!confirmed || this.busy()) return;
    this.busy.set(true);
    this.api.deletePlan(plan.id).subscribe({
      next: () => {
        this.plans.update((plans) => plans.filter((p) => p.id !== plan.id));
        if (this.assignPlanId === plan.id) this.assignPlanId = '';
        this.notify(this.i18n.t('pay.planDeleted'), false);
      },
      error: (response: HttpErrorResponse) => {
        this.fail(response);
        // Refresh eligibility if another user assigned the plan after this page loaded.
        this.api.plans().subscribe((plans) => this.plans.set(plans));
      },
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

  canAssign(): boolean {
    if (!this.assignPlanId) return false;
    if (this.assignTarget === 'group') return !!this.assignGroupId;
    if (this.assignTarget === 'students') return this.selected().size > 0;
    return true;
  }

  /** "All" reuses the existing assign-to-all flow; group/students go through the bulk endpoint. */
  async assign(): Promise<void> {
    const plan = this.plans().find((p) => p.id === this.assignPlanId);
    if (!plan || !this.canAssign()) return;
    if (this.assignTarget === 'all') {
      await this.assignAll(plan);
      return;
    }

    const group = this.groups().find((g) => g.id === this.assignGroupId);
    const targetLabel = this.assignTarget === 'group'
      ? (group?.name ?? '')
      : `${this.selected().size} ${this.i18n.t('pay.studentsCount')}`;
    const confirmed = await this.dialog.confirm({
      title: this.i18n.t('pay.assignPlan'),
      message: this.i18n.t('pay.assignConfirm').replace('{plan}', plan.name).replace('{target}', targetLabel),
      confirmText: this.i18n.t('pay.assign'),
    });
    if (!confirmed) return;

    const target = this.assignTarget === 'group'
      ? { groupId: this.assignGroupId }
      : { studentIds: [...this.selected()] };
    this.busy.set(true);
    this.api.subscribeBulk(plan.id, target).subscribe({
      next: (result) => {
        this.notify(
          `${this.i18n.t('pay.assignedTo')} ${result.subscribedCount} · ${this.i18n.t('pay.assignSkippedSamePlan')} ${result.skippedCount}`,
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

/** Lower-cases and folds common Arabic spelling variants so "احمد" matches "أحمد". */
function normalizeSearch(value: string): string {
  return value
    .trim()
    .toLowerCase()
    .replace(/[أإآ]/g, 'ا')
    .replace(/ة/g, 'ه')
    .replace(/ى/g, 'ي')
    .replace(/[ً-ْ]/g, '');
}
