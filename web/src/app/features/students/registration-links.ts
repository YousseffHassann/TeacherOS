import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { GroupsApi, PaymentsApi, RegistrationApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { GRADE_STAGES, GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, Group, PaymentPlan, PendingSignup, RegistrationLink } from '../../core/models';

/** Teacher-side of student self-signup: create/share/revoke registration links and
 *  approve or reject the signups waiting behind them. An "online-only" link mints
 *  online students, who see lessons only through their group and unlock them only by
 *  paying a plan — so the form makes both required instead of hiding them. */
@Component({
  selector: 'app-registration-links',
  imports: [ResponsiveTable, ReactiveFormsModule, DatePipe, TPipe, GradeLevelPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'reg.title' | t }}</h1>
    </div>
    <p class="muted">{{ 'reg.subtitle' | t }}</p>

    @if (message()) {
      <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ message() }}</div>
    }

    <div class="card">
      <h2>{{ 'reg.pendingTitle' | t }}</h2>
      @if (pending(); as rows) {
        @if (rows.length === 0) {
          <p class="muted">{{ 'reg.pendingEmpty' | t }}</p>
        } @else {
          <div class="table-scroll">
            <table appResponsiveTable class="table">
              <thead>
                <tr>
                  <th>{{ 'common.name' | t }}</th>
                  <th>{{ 'common.grade' | t }}</th>
                  <th>{{ 'common.phone' | t }}</th>
                  <th>{{ 'reg.loginEmail' | t }}</th>
                  <th>{{ 'reg.viaLink' | t }}</th>
                  <th>{{ 'reg.submitted' | t }}</th>
                  <th>{{ 'common.actions' | t }}</th>
                </tr>
              </thead>
              <tbody>
                @for (row of rows; track row.studentId) {
                  <tr>
                    <td>
                      {{ i18n.name(row.fullName, row.fullNameAr) }}
                      @if (row.isOnlineOnly) {
                        <span class="badge badge-online">{{ 'students.onlineBadge' | t }}</span>
                      }
                    </td>
                    <td>{{ row.gradeLevel | gradeLevel }}</td>
                    <td dir="ltr">{{ row.phoneNumber ?? '—' }}</td>
                    <td dir="ltr">{{ row.loginEmail ?? '—' }}</td>
                    <td>{{ row.linkName ?? row.groupName ?? '—' }}</td>
                    <td>{{ row.submittedAtUtc | date: 'medium' }}</td>
                    <td class="row-actions">
                      <button class="btn btn-sm" [disabled]="busy()" (click)="approve(row)">
                        {{ 'reg.approve' | t }}
                      </button>
                      <button class="btn btn-sm btn-outline-danger" [disabled]="busy()" (click)="reject(row)">
                        {{ 'reg.reject' | t }}
                      </button>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>

    <div class="card">
      <h2>{{ 'reg.createTitle' | t }}</h2>
      <form class="create-row" [formGroup]="form" (ngSubmit)="create()">
        <div class="field">
          <label for="linkName">{{ 'reg.linkName' | t }}</label>
          <input id="linkName" formControlName="name" [placeholder]="'reg.linkNamePh' | t" />
        </div>
        <div class="field">
          <label for="gradeLevel">{{ 'reg.grade' | t }}</label>
          <select id="gradeLevel" formControlName="gradeLevel">
            <option value="">{{ 'reg.anyGrade' | t }}</option>
            @for (stage of gradeStages; track stage.stage) {
              <optgroup [label]="stage.key | t">
                @for (option of stage.options; track option.value) {
                  <option [value]="option.value">{{ option.key | t }}</option>
                }
              </optgroup>
            }
          </select>
        </div>
        <div class="field">
          <label for="groupId">
            {{ 'reg.group' | t }}
            @if (onlineOnly()) { <span class="req" [title]="'reg.requiredOnline' | t">*</span> }
          </label>
          <select id="groupId" formControlName="groupId">
            <option value="">{{ 'reg.noGroup' | t }}</option>
            @for (group of groups(); track group.id) {
              <option [value]="group.id">{{ group.courseTitle }} — {{ group.name }}</option>
            }
          </select>
        </div>
        <div class="field">
          <label for="paymentPlanId">
            {{ 'reg.plan' | t }}
            @if (onlineOnly()) { <span class="req" [title]="'reg.requiredOnline' | t">*</span> }
          </label>
          <select id="paymentPlanId" formControlName="paymentPlanId">
            <option value="">{{ 'reg.noPlan' | t }}</option>
            @for (plan of selectablePlans(); track plan.id) {
              <option [value]="plan.id">
                {{ plan.name }} ({{ plan.amount }} · {{ 'pay.cycle.' + plan.billingCycle | t }})
              </option>
            }
          </select>
        </div>
        <div class="field">
          <label for="expires">{{ 'reg.expires' | t }}</label>
          <input id="expires" type="date" formControlName="expiresOn" [title]="'reg.noExpiry' | t" />
        </div>
        <div class="field">
          <label for="maxUses">{{ 'reg.maxUses' | t }}</label>
          <input id="maxUses" type="number" min="1" formControlName="maxUses"
                 [placeholder]="'reg.unlimited' | t" />
        </div>
        <div class="actions">
          <div class="checks">
            <label class="auto-check" [title]="'reg.autoApproveHint' | t">
              <input type="checkbox" formControlName="autoApprove" />
              {{ 'reg.autoApprove' | t }}
            </label>
            <label class="auto-check" [title]="'reg.onlineOnlyHint' | t">
              <input type="checkbox" formControlName="isOnlineOnly" />
              {{ 'reg.onlineOnly' | t }}
            </label>
          </div>
          <button class="btn" type="submit" [disabled]="busy() || form.invalid">
            {{ (busy() ? 'reg.creating' : 'reg.create') | t }}
          </button>
        </div>
      </form>
      @if (onlineOnly()) {
        <p class="muted online-hint">{{ 'reg.onlineOnlyHint' | t }}</p>
      }

      @if (links(); as rows) {
        @if (rows.length === 0) {
          <p class="muted">{{ 'reg.linksEmpty' | t }}</p>
        } @else {
          <div class="table-scroll">
            <table appResponsiveTable class="table">
              <thead>
                <tr>
                  <th>{{ 'reg.linkName' | t }}</th>
                  <th>{{ 'reg.grade' | t }}</th>
                  <th>{{ 'reg.group' | t }}</th>
                  <th>{{ 'reg.uses' | t }}</th>
                  <th>{{ 'reg.expires' | t }}</th>
                  <th>{{ 'common.status' | t }}</th>
                  <th>{{ 'common.actions' | t }}</th>
                </tr>
              </thead>
              <tbody>
                @for (link of rows; track link.id) {
                  <tr>
                    <td>{{ link.name ?? '—' }}</td>
                    <td>{{ link.gradeLevel | gradeLevel }}</td>
                    <td>
                      {{ link.groupName ?? '—' }}
                      @if (link.planName) {
                        <div class="muted small">{{ link.planName }}</div>
                      }
                    </td>
                    <td>
                      {{ link.usesCount }}@if (link.maxUses) { / {{ link.maxUses }}}
                      @if (link.pendingCount > 0) {
                        <span class="badge badge-warn">{{ link.pendingCount }} {{ 'reg.pendingCount' | t }}</span>
                      }
                    </td>
                    <td>{{ link.expiresAtUtc ? (link.expiresAtUtc | date: 'mediumDate') : ('reg.noExpiry' | t) }}</td>
                    <td>
                      <span class="badge"
                            [class.badge-ok]="status(link) === 'active'"
                            [class.badge-off]="status(link) !== 'active'">
                        {{ statusKey(link) | t }}
                      </span>
                      @if (link.autoApprove) {
                        <span class="badge badge-warn">{{ 'reg.auto' | t }}</span>
                      }
                      @if (link.isOnlineOnly) {
                        <span class="badge badge-online">{{ 'students.onlineBadge' | t }}</span>
                      }
                    </td>
                    <td class="row-actions">
                      @if (status(link) === 'active') {
                        <button class="btn btn-sm btn-outline" (click)="copy(link)">
                          {{ (copiedId() === link.id ? 'reg.copied' : 'reg.copy') | t }}
                        </button>
                        <button class="btn btn-sm btn-outline-danger" [disabled]="busy()" (click)="revoke(link)">
                          {{ 'reg.revoke' | t }}
                        </button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .card { margin-bottom: 1.2rem; }
    .card h2 { margin-bottom: 0.8rem; font-size: 1.05rem; }
    .create-row { display: flex; gap: 0.8rem; flex-wrap: wrap; align-items: flex-end; margin-bottom: 1.2rem; }
    .create-row .field { display: flex; flex-direction: column; gap: 0.25rem; min-width: 9rem; flex: 1; }
    /* Scoped to .field on purpose: an unscoped ".create-row input" also hit the checkbox
       inputs, and WebKit honours width:100% on a checkbox — it swallowed the whole label
       and pushed the label text outside the card on iPhone. */
    .create-row .field input, .create-row .field select {
      border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.6rem; width: 100%;
    }
    .create-row .btn { padding-block: 0.5rem; }
    /* Checkboxes and the submit share one full-width footer line: checkboxes at the
       inline start, button at the end; on phones the button wraps onto its own line. */
    .actions {
      flex-basis: 100%; display: flex; flex-wrap: wrap; align-items: center;
      justify-content: space-between; gap: 0.8rem;
    }
    .auto-check {
      display: flex; align-items: center; gap: 0.45rem; padding-block: 0.15rem;
      cursor: pointer; white-space: nowrap; user-select: none;
    }
    .auto-check input { accent-color: var(--accent, currentColor); }
    @media (max-width: 600px) {
      .actions .btn { flex: 1 1 100%; }
    }
    .req { color: var(--danger, #c33); margin-inline-start: 0.2rem; }
    .online-hint { margin: -0.6rem 0 1.2rem; font-size: 0.9rem; }
    .small { font-size: 0.8rem; }
    .badge-online { background: var(--brand-soft); color: var(--brand); margin-inline-start: 0.35rem; }
    .table-scroll { overflow-x: auto; }
    .row-actions { display: flex; gap: 0.4rem; flex-wrap: wrap; }
    .btn-sm { padding: 0.3rem 0.8rem; font-size: 0.85rem; }
    .btn-outline-danger { background: none; color: var(--danger, #c33); border: 1px solid currentColor; }
    .badge-warn { margin-inline-start: 0.35rem; }
  `,
})
export class RegistrationLinksPage {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(RegistrationApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly paymentsApi = inject(PaymentsApi);
  private readonly dialog = inject(DialogService);
  protected readonly i18n = inject(I18n);
  protected readonly gradeStages = GRADE_STAGES;

  protected readonly links = signal<RegistrationLink[] | null>(null);
  protected readonly pending = signal<PendingSignup[] | null>(null);
  protected readonly groups = signal<Group[]>([]);
  protected readonly plans = signal<PaymentPlan[]>([]);
  /** Mirrors the form's online-only checkbox for the template. */
  protected readonly onlineOnly = signal(false);
  /** Per-session plans bill attended sessions, which online students never have. */
  protected readonly selectablePlans = computed(() =>
    this.onlineOnly() ? this.plans().filter((p) => p.billingCycle !== 'PerSession') : this.plans(),
  );
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);
  protected readonly copiedId = signal<string | null>(null);

  protected readonly form = this.fb.nonNullable.group({
    name: [''],
    gradeLevel: [''],
    groupId: [''],
    paymentPlanId: [''],
    expiresOn: [''],
    maxUses: [''],
    autoApprove: [false],
    isOnlineOnly: [false],
  });

  constructor() {
    this.reload();
    this.groupsApi.list(1, 200).subscribe((page) => this.groups.set(page.items));
    this.paymentsApi.plans().subscribe((list) => this.plans.set(list));
    this.form.controls.isOnlineOnly.valueChanges.subscribe((online) => this.applyOnlineRules(online));
  }

  /** Online students can only receive lessons through a group and only unlock them by
   *  paying a plan, so switching the link to online-only makes both required (the server
   *  enforces the same) and drops a per-session plan that could never bill them. */
  private applyOnlineRules(online: boolean): void {
    this.onlineOnly.set(online);
    const { groupId, paymentPlanId } = this.form.controls;
    for (const control of [groupId, paymentPlanId]) {
      control.setValidators(online ? Validators.required : null);
      control.updateValueAndValidity();
    }
    const selected = this.plans().find((p) => p.id === paymentPlanId.value);
    if (online && selected?.billingCycle === 'PerSession') paymentPlanId.setValue('');
  }

  protected status(link: RegistrationLink): 'active' | 'revoked' | 'expired' | 'full' {
    if (link.isRevoked) return 'revoked';
    if (link.isExpired) return 'expired';
    if (link.maxUses !== null && link.usesCount >= link.maxUses) return 'full';
    return 'active';
  }

  protected statusKey(link: RegistrationLink): string {
    return { active: 'reg.active', revoked: 'reg.revoked', expired: 'reg.expired', full: 'reg.full' }[
      this.status(link)
    ];
  }

  create(): void {
    const value = this.form.getRawValue();
    const maxUses = Math.trunc(Number(value.maxUses));
    this.mutate(
      this.api.createLink({
        name: value.name.trim() || null,
        gradeLevel: value.gradeLevel || null,
        groupId: value.groupId || null,
        paymentPlanId: value.paymentPlanId || null,
        // The date input yields a local calendar day; the link stays usable through it.
        expiresAtUtc: value.expiresOn ? new Date(`${value.expiresOn}T23:59:59`).toISOString() : null,
        maxUses: Number.isFinite(maxUses) && maxUses > 0 ? maxUses : null,
        autoApprove: value.autoApprove,
        isOnlineOnly: value.isOnlineOnly,
      }),
      () => {
        this.form.reset();
        return null;
      },
    );
  }

  copy(link: RegistrationLink): void {
    navigator.clipboard?.writeText(link.url).then(() => {
      this.copiedId.set(link.id);
      setTimeout(() => this.copiedId.set(null), 2000);
    });
  }

  revoke(link: RegistrationLink): void {
    this.mutate(this.api.revokeLink(link.id), () => null);
  }

  approve(row: PendingSignup): void {
    this.mutate(this.api.approve(row.studentId), (result) => {
      // Approval never fails on these, but the teacher must hear when a preset did not land.
      const misses: string[] = [];
      if (row.groupName && !result.enrolledInGroup) misses.push(this.i18n.t('reg.approvedNoGroup'));
      if (row.planName && !result.subscribedToPlan) misses.push(this.i18n.t('reg.approvedNoPlan'));
      // The password exists only in this response: when its WhatsApp did not land, the
      // teacher is the parent's only way in.
      if (result.parentTemporaryPassword && !result.parentCredentialsSentWhatsApp)
        misses.push(`${this.i18n.t('reg.approvedParentNotSent')} ${result.parentLoginEmail} · ${result.parentTemporaryPassword}`);
      return misses.length > 0
        ? misses.join(' ')
        : `${this.i18n.t('reg.approvedMsg')} — ${this.i18n.name(row.fullName, row.fullNameAr)}`;
    });
  }

  async reject(row: PendingSignup): Promise<void> {
    const confirmed = await this.dialog.confirm({
      title: this.i18n.t('reg.reject'),
      message: this.i18n.t('reg.rejectConfirm'),
      danger: true,
    });
    if (!confirmed) return;
    this.mutate(
      this.api.reject(row.studentId),
      () => `${this.i18n.t('reg.rejectedMsg')} — ${this.i18n.name(row.fullName, row.fullNameAr)}`,
    );
  }

  private mutate<T>(request: Observable<T>, successText: (result: T) => string | null): void {
    this.busy.set(true);
    this.message.set(null);
    request.subscribe({
      next: (result: T) => {
        this.message.set(successText(result));
        this.isError.set(false);
        this.busy.set(false);
        this.reload();
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        const validation = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
        this.message.set(validation ?? problem?.detail ?? this.i18n.t('common.error'));
        this.isError.set(true);
        this.busy.set(false);
      },
    });
  }

  private reload(): void {
    this.api.links().subscribe((rows) => this.links.set(rows));
    this.api.pending().subscribe((rows) => this.pending.set(rows));
  }
}
