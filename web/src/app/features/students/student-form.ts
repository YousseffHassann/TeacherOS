import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, signal, effect } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AttendanceApi, GroupsApi, ParentsApi, PaymentsApi, StudentsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import {
  ApiProblem,
  Group,
  Parent,
  PaymentPlan,
  PortalAccount,
  RelationshipType,
  StudentAttendanceSummary,
  StudentPaymentStatus,
} from '../../core/models';

@Component({
  selector: 'app-student-form',
  imports: [ReactiveFormsModule, FormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ (id() ? 'students.edit' : 'students.new') | t }}</h1>
      <a class="btn btn-outline" routerLink="/students">{{ 'common.back' | t }}</a>
    </div>

    <form class="card form-card" [formGroup]="form" (ngSubmit)="submit()">
      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      <div class="grid">
        <div class="field">
          <label for="firstName">{{ 'students.firstName' | t }}</label>
          <input id="firstName" formControlName="firstName" />
          @if (fieldErrors()['FirstName']; as messages) {
            <span class="field-error">{{ messages[0] }}</span>
          }
        </div>
        <div class="field">
          <label for="lastName">{{ 'students.lastName' | t }}</label>
          <input id="lastName" formControlName="lastName" />
          @if (fieldErrors()['LastName']; as messages) {
            <span class="field-error">{{ messages[0] }}</span>
          }
        </div>
        <div class="field">
          <label for="gradeLevel">{{ 'students.gradeLevel' | t }}</label>
          <input id="gradeLevel" formControlName="gradeLevel" />
        </div>
        <div class="field">
          <label for="phoneNumber">{{ 'common.phone' | t }}</label>
          <input id="phoneNumber" formControlName="phoneNumber" dir="ltr" />
        </div>
        <div class="field">
          <label for="dateOfBirth">{{ 'students.dateOfBirth' | t }}</label>
          <input id="dateOfBirth" type="date" formControlName="dateOfBirth" />
        </div>
        <div class="field">
          <label for="gender">{{ 'students.gender' | t }}</label>
          <select id="gender" formControlName="gender">
            <option [ngValue]="null">—</option>
            <option value="Male">{{ 'students.male' | t }}</option>
            <option value="Female">{{ 'students.female' | t }}</option>
          </select>
        </div>
        <div class="field">
          <label for="externalCode">{{ 'students.externalCode' | t }}</label>
          <input id="externalCode" formControlName="externalCode" />
        </div>
        @if (id()) {
          <div class="field">
            <label for="isActive">{{ 'common.status' | t }}</label>
            <select id="isActive" formControlName="isActive">
              <option [ngValue]="true">{{ 'common.active' | t }}</option>
              <option [ngValue]="false">{{ 'common.inactive' | t }}</option>
            </select>
          </div>
        }
      </div>

      <div class="field">
        <label for="notes">{{ 'common.notes' | t }}</label>
        <textarea id="notes" formControlName="notes" rows="3"></textarea>
      </div>

      <button class="btn" type="submit" [disabled]="form.invalid || saving()">
        {{ (saving() ? 'common.saving' : 'students.save') | t }}
      </button>
    </form>

    @if (id()) {
      @if (attendance(); as summary) {
        @if (summary.totalSessions > 0) {
          <div class="card form-card attendance-card">
            <h3>{{ 'students.attendanceSummary' | t }}</h3>
            <div class="att-row">
              <div class="att-rate">{{ summary.attendanceRate }}%</div>
              <div class="att-detail">
                <div class="muted">{{ 'students.attendanceRate' | t }} · {{ summary.totalSessions }} {{ 'students.sessions' | t }}</div>
                <div class="att-badges">
                  <span class="badge badge-ok">{{ 'att.Present' | t }} {{ summary.present }}</span>
                  <span class="badge badge-danger">{{ 'att.Absent' | t }} {{ summary.absent }}</span>
                  <span class="badge badge-warn">{{ 'att.Late' | t }} {{ summary.late }}</span>
                  <span class="badge badge-off">{{ 'att.Excused' | t }} {{ summary.excused }}</span>
                </div>
              </div>
            </div>
          </div>
        }
      }

      <div class="card form-card parents-card">
        <h3>{{ 'students.parents' | t }}</h3>

        @if (linkedParents(); as parents) {
          @if (parents.length === 0) {
            <p class="muted">{{ 'students.noParents' | t }}</p>
          } @else {
            <table class="table">
              <thead><tr><th>{{ 'common.name' | t }}</th><th>{{ 'common.phone' | t }}</th><th></th></tr></thead>
              <tbody>
                @for (parent of parents; track parent.id) {
                  <tr>
                    <td><a [routerLink]="['/parents', parent.id, 'edit']">{{ parent.fullName }}</a></td>
                    <td>{{ parent.phoneNumber ?? '—' }}</td>
                    <td><button class="btn btn-outline btn-small" (click)="unlink(parent)">{{ 'students.unlink' | t }}</button></td>
                  </tr>
                }
              </tbody>
            </table>
          }
        }

        <div class="link-row">
          <select [(ngModel)]="selectedParentId" [ngModelOptions]="{ standalone: true }">
            <option value="" disabled>{{ 'students.linkParent' | t }}</option>
            @for (parent of linkableParents(); track parent.id) {
              <option [value]="parent.id">{{ parent.fullName }}</option>
            }
          </select>
          <select [(ngModel)]="relationship" [ngModelOptions]="{ standalone: true }">
            <option value="Mother">{{ 'rel.Mother' | t }}</option>
            <option value="Father">{{ 'rel.Father' | t }}</option>
            <option value="Guardian">{{ 'rel.Guardian' | t }}</option>
            <option value="Other">{{ 'rel.Other' | t }}</option>
          </select>
          <button class="btn" [disabled]="!selectedParentId" (click)="link()">{{ 'students.link' | t }}</button>
        </div>
        <p class="muted hint">
          {{ 'students.missingParent' | t }}
          <a routerLink="/parents/new">{{ 'students.createParentFirst' | t }}</a>
          {{ 'students.first' | t }}
        </p>
      </div>

      <div class="card form-card payment-card">
        <h3>{{ 'pay.subscription' | t }}</h3>
        @if (payment(); as pay) {
          <p>
            <span class="badge"
                  [class.badge-ok]="pay.status === 'Paid'"
                  [class.badge-warn]="pay.status === 'Partial'"
                  [class.badge-danger]="pay.status === 'Unpaid'"
                  [class.badge-off]="pay.status === 'NoPlan'">
              {{ 'pay.status.' + pay.status | t }}
            </span>
            @if (pay.status !== 'NoPlan') {
              {{ 'pay.expected' | t }}: <strong>{{ pay.expectedTotal }}</strong> ·
              {{ 'pay.paid' | t }}: <strong>{{ pay.paidTotal }}</strong> ·
              {{ 'pay.balance' | t }}: <strong [class.balance-due]="pay.balance > 0">{{ pay.balance }}</strong>
            }
          </p>
          @for (sub of pay.subscriptions; track sub.subscriptionId) {
            <div class="sub-row">
              <span>{{ sub.planName }} <span class="muted">({{ sub.periodsElapsed }} {{ (sub.billingCycle === 'PerSession' ? 'pay.sessions' : 'pay.periods') | t }})</span></span>
              <span>
                {{ sub.paid }} / {{ sub.expected }}
                <button class="btn btn-outline btn-small" (click)="endSubscription(sub.subscriptionId)">
                  {{ 'pay.endSub' | t }}
                </button>
              </span>
            </div>
          }
          <div class="link-row">
            <select [(ngModel)]="selectedPlanId" [ngModelOptions]="{ standalone: true }">
              <option value="" disabled>{{ 'pay.selectPlan' | t }}</option>
              @for (plan of plans(); track plan.id) {
                <option [value]="plan.id">{{ plan.name }} ({{ plan.amount }} · {{ 'pay.cycle.' + plan.billingCycle | t }})</option>
              }
            </select>
            @if (isPerSessionSelected()) {
              <select [(ngModel)]="selectedGroupId" [ngModelOptions]="{ standalone: true }">
                <option value="">{{ 'pay.scopeAllGroups' | t }}</option>
                @for (group of groups(); track group.id) {
                  <option [value]="group.id">{{ group.name }} · {{ group.courseTitle }}</option>
                }
              </select>
            }
            <button class="btn" [disabled]="!selectedPlanId" (click)="subscribe()">{{ 'pay.subscribe' | t }}</button>
          </div>
          @if (isPerSessionSelected()) {
            <p class="muted hint">{{ 'pay.scopeHint' | t }}</p>
          }
        }
      </div>

      <div class="card form-card portal-card">
        <h3>{{ 'portal.title' | t }}</h3>
        @if (portal(); as account) {
          @if (account.hasAccount) {
            <p><span class="badge badge-ok">{{ 'common.active' | t }}</span>
              {{ 'portal.exists' | t }} <strong dir="ltr">{{ account.email }}</strong></p>
          } @else {
            <div class="portal-row">
              <input type="email" dir="ltr" [placeholder]="'common.email' | t"
                     [(ngModel)]="portalEmail" [ngModelOptions]="{ standalone: true }" />
              <input type="password" dir="ltr" [placeholder]="'auth.password' | t"
                     [(ngModel)]="portalPassword" [ngModelOptions]="{ standalone: true }" />
              <button class="btn" [disabled]="!portalEmail.trim() || portalPassword.length < 8"
                      (click)="createPortalAccount()">
                {{ 'portal.create' | t }}
              </button>
            </div>
            @if (portalError()) {
              <p class="field-error">{{ portalError() }}</p>
            }
          }
          <p class="muted hint">{{ 'portal.hint' | t }}</p>
        }
      </div>
    }
  `,
  styles: `
    .form-card { max-width: 720px; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 0 1rem; }
    .parents-card, .attendance-card, .portal-card, .payment-card { margin-top: 1rem; }
    .balance-due { color: var(--danger); }
    .sub-row { display: flex; justify-content: space-between; align-items: center; padding: 0.35rem 0; border-bottom: 1px solid var(--line); }
    .portal-row { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .portal-row input { flex: 1; min-width: 160px; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .att-row { display: flex; align-items: center; gap: 1.2rem; }
    .att-rate { font-size: 2.2rem; font-weight: 800; color: var(--brand); }
    .att-badges { display: flex; gap: 0.4rem; margin-top: 0.4rem; flex-wrap: wrap; }
    .link-row { display: flex; gap: 0.5rem; margin-top: 0.8rem; }
    .link-row select { border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .link-row select:first-child { flex: 1; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .hint { font-size: 0.82rem; margin-top: 0.6rem; }
  `,
})
export class StudentFormPage {
  /** Bound from the route param via withComponentInputBinding. */
  readonly id = input<string | undefined>();

  private readonly fb = inject(FormBuilder);
  private readonly api = inject(StudentsApi);
  private readonly parentsApi = inject(ParentsApi);
  private readonly attendanceApi = inject(AttendanceApi);
  private readonly paymentsApi = inject(PaymentsApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly router = inject(Router);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly fieldErrors = signal<Record<string, string[]>>({});
  protected readonly attendance = signal<StudentAttendanceSummary | null>(null);

  protected readonly linkedParents = signal<Parent[] | null>(null);
  protected readonly allParents = signal<Parent[]>([]);
  protected selectedParentId = '';
  protected relationship: RelationshipType = 'Mother';

  protected readonly portal = signal<PortalAccount | null>(null);
  protected readonly portalError = signal<string | null>(null);
  protected portalEmail = '';
  protected portalPassword = '';

  protected readonly payment = signal<StudentPaymentStatus | null>(null);
  protected readonly plans = signal<PaymentPlan[]>([]);
  protected readonly groups = signal<Group[]>([]);
  protected selectedPlanId = '';
  protected selectedGroupId = '';

  /// A group only scopes per-session (بالحصة) plans; other cycles bill regardless of group.
  protected isPerSessionSelected(): boolean {
    return this.plans().find((p) => p.id === this.selectedPlanId)?.billingCycle === 'PerSession';
  }

  protected linkableParents(): Parent[] {
    const linkedIds = new Set((this.linkedParents() ?? []).map((p) => p.id));
    return this.allParents().filter((p) => !linkedIds.has(p.id));
  }

  protected readonly form = this.fb.group({
    firstName: this.fb.nonNullable.control('', Validators.required),
    lastName: this.fb.nonNullable.control('', Validators.required),
    gradeLevel: this.fb.control<string | null>(null),
    phoneNumber: this.fb.control<string | null>(null),
    dateOfBirth: this.fb.control<string | null>(null),
    gender: this.fb.control<string | null>(null),
    notes: this.fb.control<string | null>(null),
    externalCode: this.fb.control<string | null>(null),
    isActive: this.fb.nonNullable.control(true),
  });

  constructor() {
    effect(() => {
      const studentId = this.id();
      if (!studentId) return;
      this.parentsApi.list(1, 100).subscribe((r) => this.allParents.set(r.items));
      this.reloadParents(studentId);
      this.attendanceApi.studentSummary(studentId).subscribe((s) => this.attendance.set(s));
      this.api.portalAccount(studentId).subscribe((account) => this.portal.set(account));
      this.paymentsApi.plans().subscribe((list) => this.plans.set(list));
      this.groupsApi.list(1, 100).subscribe((r) => this.groups.set(r.items));
      this.reloadPayment(studentId);
      this.api.get(studentId).subscribe((student) =>
        this.form.patchValue({
          firstName: student.firstName,
          lastName: student.lastName,
          gradeLevel: student.gradeLevel,
          phoneNumber: student.phoneNumber,
          dateOfBirth: student.dateOfBirth,
          gender: student.gender,
          notes: student.notes,
          externalCode: student.externalCode,
          isActive: student.isActive,
        }),
      );
    });
  }

  link(): void {
    if (!this.selectedParentId) return;
    this.api.linkParent(this.id()!, this.selectedParentId, this.relationship, false).subscribe({
      next: () => {
        this.selectedParentId = '';
        this.reloadParents(this.id()!);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Linking failed.');
      },
    });
  }

  unlink(parent: Parent): void {
    this.api.unlinkParent(this.id()!, parent.id).subscribe(() => this.reloadParents(this.id()!));
  }

  private reloadParents(studentId: string): void {
    this.api.parents(studentId).subscribe((parents) => this.linkedParents.set(parents));
  }

  subscribe(): void {
    if (!this.selectedPlanId) return;
    const groupId = this.isPerSessionSelected() && this.selectedGroupId ? this.selectedGroupId : null;
    this.paymentsApi.subscribe(this.id()!, this.selectedPlanId, groupId).subscribe({
      next: () => {
        this.selectedPlanId = '';
        this.selectedGroupId = '';
        this.reloadPayment(this.id()!);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Could not assign the plan.');
      },
    });
  }

  endSubscription(subscriptionId: string): void {
    this.paymentsApi.endSubscription(subscriptionId).subscribe(() => this.reloadPayment(this.id()!));
  }

  private reloadPayment(studentId: string): void {
    this.paymentsApi.studentStatus(studentId).subscribe((status) => this.payment.set(status));
  }

  createPortalAccount(): void {
    this.portalError.set(null);
    this.api.createPortalAccount(this.id()!, this.portalEmail.trim(), this.portalPassword).subscribe({
      next: (account) => this.portal.set(account),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        const fieldError = problem?.errors ? Object.values(problem.errors)[0]?.[0] : null;
        this.portalError.set(fieldError ?? problem?.detail ?? 'Could not create the account.');
      },
    });
  }

  submit(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.error.set(null);
    this.fieldErrors.set({});

    const value = this.form.getRawValue();
    const payload = { ...value, dateOfBirth: value.dateOfBirth || null };
    const request = this.id() ? this.api.update(this.id()!, payload) : this.api.create(payload);

    request.subscribe({
      next: () => void this.router.navigateByUrl('/students'),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.fieldErrors.set(problem?.errors ?? {});
        this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.saving.set(false);
      },
    });
  }
}
