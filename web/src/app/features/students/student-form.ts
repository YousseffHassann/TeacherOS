import { ResponsiveTable } from '../../core/responsive-table';
import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, signal, effect, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  AttendanceApi,
  GroupsApi,
  ParentsApi,
  PaymentsApi,
  StudentCreated,
  StudentCredentials,
  StudentParentLinkPayload,
  StudentsApi,
} from '../../core/api.services';
import { GRADE_STAGES, isKnownGradeLevel, normalizeGradeLevel } from '../../core/grade-levels';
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
import { PasswordField } from '../../core/password-field';

/** A parent queued to be linked while creating a student (before the student id exists). */
interface StagedParent {
  label: string;
  link: StudentParentLinkPayload;
}

// Name script constraints (mirrors the backend validators): Latin-only vs Arabic-only,
// allowing spaces / hyphens / apostrophes for compound names.
const EN_NAME = /^[A-Za-z][A-Za-z '-]*$/;
const AR_NAME = /^[ء-ي][ء-يً-ْـ '-]*$/;

@Component({
  selector: 'app-student-form',
  imports: [ResponsiveTable, ReactiveFormsModule, FormsModule, RouterLink, DatePipe, TPipe, PasswordField],
  template: `
    <div class="page-head">
      <h1>{{ (id() ? 'students.edit' : 'students.new') | t }}</h1>
      <div class="head-actions">
        @if (id(); as studentId) {
          <a class="btn btn-outline" [routerLink]="['/students', studentId, 'videos']">{{ 'students.videoProgress' | t }}</a>
        }
        <a class="btn btn-outline" routerLink="/students">{{ 'common.back' | t }}</a>
      </div>
    </div>

    <form class="card form-card" [formGroup]="form" (ngSubmit)="submit()">
      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      <div class="grid">
        <div class="field">
          <label for="firstName">{{ 'students.firstNameEn' | t }}</label>
          <input id="firstName" formControlName="firstName" dir="ltr" />
          @if (form.controls.firstName.touched && form.controls.firstName.hasError('pattern')) {
            <span class="field-error">{{ 'students.englishOnly' | t }}</span>
          } @else if (fieldErrors()['FirstName']; as messages) {
            <span class="field-error">{{ messages[0] }}</span>
          }
        </div>
        <div class="field">
          <label for="lastName">{{ 'students.lastNameEn' | t }}</label>
          <input id="lastName" formControlName="lastName" dir="ltr" />
          @if (form.controls.lastName.touched && form.controls.lastName.hasError('pattern')) {
            <span class="field-error">{{ 'students.englishOnly' | t }}</span>
          } @else if (fieldErrors()['LastName']; as messages) {
            <span class="field-error">{{ messages[0] }}</span>
          }
        </div>
        <div class="field">
          <label for="firstNameAr">{{ 'students.firstNameAr' | t }}</label>
          <input id="firstNameAr" formControlName="firstNameAr" dir="rtl" />
          @if (form.controls.firstNameAr.touched && form.controls.firstNameAr.hasError('pattern')) {
            <span class="field-error">{{ 'students.arabicOnly' | t }}</span>
          } @else if (fieldErrors()['FirstNameAr']; as messages) {
            <span class="field-error">{{ messages[0] }}</span>
          }
        </div>
        <div class="field">
          <label for="lastNameAr">{{ 'students.lastNameAr' | t }}</label>
          <input id="lastNameAr" formControlName="lastNameAr" dir="rtl" />
          @if (form.controls.lastNameAr.touched && form.controls.lastNameAr.hasError('pattern')) {
            <span class="field-error">{{ 'students.arabicOnly' | t }}</span>
          } @else if (fieldErrors()['LastNameAr']; as messages) {
            <span class="field-error">{{ messages[0] }}</span>
          }
        </div>
        <div class="field">
          <label for="gradeLevel">{{ 'students.gradeLevel' | t }}</label>
          <select id="gradeLevel" formControlName="gradeLevel">
            <option [ngValue]="null">{{ 'students.selectGrade' | t }}</option>
            <!-- A stored value that is not on the ladder (legacy row, odd import) stays selectable
                 so opening the form never rewrites it. -->
            @if (customGrade(); as custom) {
              <option [ngValue]="custom">{{ custom }}</option>
            }
            @for (stage of gradeStages; track stage.stage) {
              <optgroup [label]="stage.key | t">
                @for (option of stage.options; track option.value) {
                  <option [ngValue]="option.value">{{ option.key | t }}</option>
                }
              </optgroup>
            }
          </select>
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
        <div class="field">
          <label for="isOnlineOnly">{{ 'students.mode' | t }}</label>
          <select id="isOnlineOnly" formControlName="isOnlineOnly">
            <option [ngValue]="false">{{ 'students.modeCenter' | t }}</option>
            <option [ngValue]="true">{{ 'students.modeOnline' | t }}</option>
          </select>
          @if (form.controls.isOnlineOnly.value) {
            <span class="muted hint">{{ 'students.onlineOnlyHint' | t }}</span>
          }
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

      @if (!id()) {
        <p class="muted hint">{{ 'students.autoLoginHint' | t }}</p>
      }

      <button class="btn" type="submit" [disabled]="form.invalid || saving()">
        {{ (saving() ? 'common.saving' : 'students.save') | t }}
      </button>
    </form>

    <!-- Create mode: stage parents to link when the student is saved. -->
    @if (!id()) {
      <div class="card form-card parents-card">
        <h3>{{ 'students.parents' | t }}</h3>

        @if (stagedParents().length === 0) {
          <p class="muted">{{ 'students.noParents' | t }}</p>
        } @else {
          <table appResponsiveTable class="table">
            <thead><tr><th>{{ 'common.name' | t }}</th><th>{{ 'students.relationship' | t }}</th><th></th></tr></thead>
            <tbody>
              @for (sp of stagedParents(); track $index) {
                <tr>
                  <td>{{ sp.label }}</td>
                  <td>
                    {{ 'rel.' + sp.link.relationshipType | t }}
                    @if (sp.link.isPrimaryContact) { · {{ 'students.primaryContact' | t }} }
                  </td>
                  <td><button type="button" class="btn btn-outline btn-small" (click)="removeStagedParent($index)">{{ 'common.remove' | t }}</button></td>
                </tr>
              }
            </tbody>
          </table>
        }

        <div class="link-row">
          <select [(ngModel)]="parentMode" [ngModelOptions]="{ standalone: true }">
            <option value="existing">{{ 'students.existingParent' | t }}</option>
            <option value="new">{{ 'students.newParent' | t }}</option>
          </select>
          @if (parentMode === 'existing') {
            <select [(ngModel)]="selectedParentId" [ngModelOptions]="{ standalone: true }">
              <option value="" disabled>{{ 'students.linkParent' | t }}</option>
              @for (parent of stageableParents(); track parent.id) {
                <option [value]="parent.id">{{ parent.fullName }}</option>
              }
            </select>
          } @else {
            <input [(ngModel)]="newParentFirst" [ngModelOptions]="{ standalone: true }" [placeholder]="'students.firstName' | t" />
            <input [(ngModel)]="newParentLast" [ngModelOptions]="{ standalone: true }" [placeholder]="'students.lastName' | t" />
            <input [(ngModel)]="newParentPhone" [ngModelOptions]="{ standalone: true }" dir="ltr" [placeholder]="'common.phone' | t" />
          }
          <select [(ngModel)]="relationship" [ngModelOptions]="{ standalone: true }">
            <option value="Mother">{{ 'rel.Mother' | t }}</option>
            <option value="Father">{{ 'rel.Father' | t }}</option>
            <option value="Guardian">{{ 'rel.Guardian' | t }}</option>
            <option value="Other">{{ 'rel.Other' | t }}</option>
          </select>
          <label class="primary-check">
            <input type="checkbox" [(ngModel)]="isPrimaryContact" [ngModelOptions]="{ standalone: true }" />
            {{ 'students.primaryContact' | t }}
          </label>
          <button type="button" class="btn" (click)="addStagedParent()">{{ 'common.add' | t }}</button>
        </div>
      </div>
    }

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
            <table appResponsiveTable class="table">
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
                @if (sub.status === 'Ended') {
                  <span class="badge badge-off">
                    {{ 'pay.subEnded' | t }}@if (sub.endDateUtc) { · {{ sub.endDateUtc | date: 'mediumDate' }}}
                  </span>
                } @else {
                  <button class="btn btn-outline btn-small"
                          [disabled]="sub.balance > 0"
                          [title]="sub.balance > 0 ? ('pay.endBlocked' | t) : ''"
                          (click)="endSubscription(sub.subscriptionId)">
                    {{ 'pay.endSub' | t }}
                  </button>
                }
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
            <div class="link-row">
              <button type="button" class="btn"
                      [disabled]="sendingCredentials() || form.controls.phoneNumber.dirty"
                      (click)="sendCredentials()">
                {{ (sendingCredentials() ? 'common.saving' : 'students.sendCredentials') | t }}
              </button>
            </div>
            <!-- The reset uses the SAVED phone; sending with an unsaved edit on screen would
                 message a working login to the old number. Block until the form is saved. -->
            @if (form.controls.phoneNumber.dirty) {
              <p class="muted hint">{{ 'students.savePhoneFirst' | t }}</p>
            } @else {
              <p class="muted hint">{{ 'students.sendCredentialsHint' | t }}</p>
            }
            @if (portalError()) {
              <p class="field-error">{{ portalError() }}</p>
            }
          } @else {
            <div class="portal-row">
              <input type="email" dir="ltr" [placeholder]="'common.email' | t"
                     [(ngModel)]="portalEmail" [ngModelOptions]="{ standalone: true }" />
              <app-password-field #pw>
                <input [type]="pw.type()" dir="ltr" [placeholder]="'auth.password' | t"
                       [(ngModel)]="portalPassword" [ngModelOptions]="{ standalone: true }" />
              </app-password-field>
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

    <!-- Credentials shown once after a student is created. -->
    @if (created(); as result) {
      <div class="modal-backdrop">
        <div class="card modal">
          <h3>{{ 'students.accountCreated' | t }}</h3>
          <p class="muted">{{ 'students.credentialsIntro' | t }}</p>
          <div class="cred-row"><span>{{ 'common.email' | t }}</span><code dir="ltr">{{ result.loginEmail }}</code></div>
          <div class="cred-row"><span>{{ 'auth.password' | t }}</span><code dir="ltr">{{ result.temporaryPassword }}</code></div>
          @if (result.credentialsSentWhatsApp) {
            <p class="sent-ok">{{ 'students.credentialsSent' | t }}</p>
          } @else {
            <p class="sent-warn">{{ 'students.credentialsNotSent' | t }}</p>
          }
          <button type="button" class="btn" (click)="finishCreate()">{{ 'common.done' | t }}</button>
        </div>
      </div>
    }

    <!-- Credentials shown once after a manual WhatsApp send from the edit page. -->
    @if (sentCredentials(); as creds) {
      <div class="modal-backdrop">
        <div class="card modal">
          <h3>{{ 'students.credentialsTitle' | t }}</h3>
          <div class="cred-row"><span>{{ 'common.email' | t }}</span><code dir="ltr">{{ creds.email }}</code></div>
          <div class="cred-row"><span>{{ 'auth.password' | t }}</span><code dir="ltr">{{ creds.password }}</code></div>
          @if (creds.sentWhatsApp) {
            <p class="sent-ok">{{ 'students.credentialsSent' | t }}</p>
          } @else {
            <p class="sent-warn">{{ 'students.credentialsNotSent' | t }}</p>
          }
          <button type="button" class="btn" (click)="sentCredentials.set(null)">{{ 'common.done' | t }}</button>
        </div>
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .head-actions { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr)); gap: 0 1rem; }
    .parents-card, .attendance-card, .portal-card, .payment-card { margin-top: 1rem; }
    .balance-due { color: var(--danger); }
    .sub-row { display: flex; justify-content: space-between; align-items: center; padding: 0.35rem 0; border-bottom: 1px solid var(--line); }
    .portal-row { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .portal-row input { flex: 1; min-width: 160px; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .portal-row app-password-field { flex: 1; min-width: 160px; }
    /* This sheet's own .portal-row input rule out-specifies the global wrapper
       rule once encapsulated, so re-state the reveal button's clearance here. */
    .portal-row app-password-field input { padding-inline-end: 2.5rem; }
    .att-row { display: flex; align-items: center; gap: 1.2rem; }
    .att-rate { font-size: 2.2rem; font-weight: 800; color: var(--brand); }
    .att-badges { display: flex; gap: 0.4rem; margin-top: 0.4rem; flex-wrap: wrap; }
    .link-row { display: flex; gap: 0.5rem; margin-top: 0.8rem; flex-wrap: wrap; align-items: center; }
    .link-row select, .link-row input { border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .primary-check { display: flex; align-items: center; gap: 0.35rem; font-size: 0.85rem; white-space: nowrap; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .hint { font-size: 0.82rem; margin-top: 0.6rem; }
    .modal-backdrop { position: fixed; inset: 0; background: rgba(0,0,0,0.45); display: flex; align-items: center; justify-content: center; z-index: 50; padding: 1rem; }
    .modal { max-width: 460px; width: 100%; }
    .cred-row { display: flex; justify-content: space-between; align-items: center; gap: 1rem; padding: 0.5rem 0; border-bottom: 1px solid var(--line); }
    .cred-row code { font-size: 1rem; font-weight: 700; user-select: all; }
    .sent-ok { color: var(--brand); font-size: 0.85rem; }
    .sent-warn { color: var(--danger); font-size: 0.85rem; }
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

  protected readonly gradeStages = GRADE_STAGES;
  /** An off-ladder grade already on the student, kept as an extra option instead of being dropped. */
  protected readonly customGrade = signal<string | null>(null);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly fieldErrors = signal<Record<string, string[]>>({});
  protected readonly attendance = signal<StudentAttendanceSummary | null>(null);

  protected readonly linkedParents = signal<Parent[] | null>(null);
  protected readonly allParents = signal<Parent[]>([]);
  protected selectedParentId = '';
  protected relationship: RelationshipType = 'Mother';

  // Create-mode parent staging.
  protected readonly stagedParents = signal<StagedParent[]>([]);
  protected parentMode: 'existing' | 'new' = 'existing';
  protected newParentFirst = '';
  protected newParentLast = '';
  protected newParentPhone = '';
  protected isPrimaryContact = false;

  // Credentials returned once when the student is created.
  protected readonly created = signal<StudentCreated | null>(null);

  protected readonly portal = signal<PortalAccount | null>(null);
  protected readonly portalError = signal<string | null>(null);
  protected portalEmail = '';
  protected portalPassword = '';

  // Manual credential send from the edit page (resets the password to the phone number).
  protected readonly sendingCredentials = signal(false);
  protected readonly sentCredentials = signal<StudentCredentials | null>(null);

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

  /** Existing parents not already queued in the create-mode staging list. */
  protected stageableParents(): Parent[] {
    const staged = new Set(this.stagedParents().map((s) => s.link.parentId).filter(Boolean));
    return this.allParents().filter((p) => !staged.has(p.id));
  }

  protected readonly form = this.fb.group({
    firstName: this.fb.nonNullable.control('', [Validators.required, Validators.pattern(EN_NAME)]),
    lastName: this.fb.nonNullable.control('', [Validators.required, Validators.pattern(EN_NAME)]),
    firstNameAr: this.fb.nonNullable.control('', [Validators.required, Validators.pattern(AR_NAME)]),
    lastNameAr: this.fb.nonNullable.control('', [Validators.required, Validators.pattern(AR_NAME)]),
    gradeLevel: this.fb.control<string | null>(null),
    phoneNumber: this.fb.control<string | null>(null),
    dateOfBirth: this.fb.control<string | null>(null),
    gender: this.fb.control<string | null>(null),
    notes: this.fb.control<string | null>(null),
    externalCode: this.fb.control<string | null>(null),
    isActive: this.fb.nonNullable.control(true),
    isOnlineOnly: this.fb.nonNullable.control(false),
  });

  constructor() {
    // Parent list is needed in both create (staging) and edit (linking) modes.
    this.parentsApi.list(1, 100).subscribe((r) => this.allParents.set(r.items));

    effect(() => {
      const studentId = this.id();
      if (!studentId) return;
      this.reloadParents(studentId);
      this.attendanceApi.studentSummary(studentId).subscribe((s) => this.attendance.set(s));
      this.api.portalAccount(studentId).subscribe((account) => this.portal.set(account));
      this.paymentsApi.plans().subscribe((list) => this.plans.set(list));
      this.groupsApi.list(1, 100).subscribe((r) => this.groups.set(r.items));
      this.reloadPayment(studentId);
      this.api.get(studentId).subscribe((student) => {
        // Free text saved before the dropdown existed ("grade 10", "أولى ثانوي") is matched to a
        // ladder option where that is unambiguous; anything else becomes the custom option.
        const gradeLevel = normalizeGradeLevel(student.gradeLevel);
        this.customGrade.set(gradeLevel && !isKnownGradeLevel(gradeLevel) ? gradeLevel : null);
        this.form.patchValue({
          firstName: student.firstName,
          lastName: student.lastName,
          firstNameAr: student.firstNameAr ?? '',
          lastNameAr: student.lastNameAr ?? '',
          gradeLevel,
          phoneNumber: student.phoneNumber,
          dateOfBirth: student.dateOfBirth,
          gender: student.gender,
          notes: student.notes,
          externalCode: student.externalCode,
          isActive: student.isActive,
          isOnlineOnly: student.isOnlineOnly,
        });
      });
    });
  }

  addStagedParent(): void {
    if (this.parentMode === 'existing') {
      const parent = this.allParents().find((p) => p.id === this.selectedParentId);
      if (!parent) return;
      if (this.stagedParents().some((s) => s.link.parentId === parent.id)) return;
      this.stagedParents.update((list) => [
        ...list,
        {
          label: parent.fullName,
          link: {
            parentId: parent.id,
            firstName: null,
            lastName: null,
            phoneNumber: null,
            email: null,
            relationshipType: this.relationship,
            isPrimaryContact: this.isPrimaryContact,
          },
        },
      ]);
      this.selectedParentId = '';
    } else {
      const first = this.newParentFirst.trim();
      const last = this.newParentLast.trim();
      if (!first || !last) return;
      this.stagedParents.update((list) => [
        ...list,
        {
          label: `${first} ${last}`,
          link: {
            parentId: null,
            firstName: first,
            lastName: last,
            phoneNumber: this.newParentPhone.trim() || null,
            email: null,
            relationshipType: this.relationship,
            isPrimaryContact: this.isPrimaryContact,
          },
        },
      ]);
      this.newParentFirst = '';
      this.newParentLast = '';
      this.newParentPhone = '';
    }
    this.isPrimaryContact = false;
  }

  removeStagedParent(index: number): void {
    this.stagedParents.update((list) => list.filter((_, i) => i !== index));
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
    this.error.set(null);
    this.paymentsApi.endSubscription(subscriptionId).subscribe({
      next: () => this.reloadPayment(this.id()!),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Could not remove the plan.');
      },
    });
  }

  private reloadPayment(studentId: string): void {
    this.paymentsApi.studentStatus(studentId).subscribe((status) => this.payment.set(status));
  }

  sendCredentials(): void {
    this.portalError.set(null);
    this.sendingCredentials.set(true);
    this.api.sendCredentials(this.id()!).subscribe({
      next: (creds) => {
        this.sendingCredentials.set(false);
        this.sentCredentials.set(creds);
      },
      error: (response: HttpErrorResponse) => {
        this.sendingCredentials.set(false);
        const problem = response.error as ApiProblem | null;
        this.portalError.set(problem?.detail ?? 'Could not send the credentials.');
      },
    });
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

  finishCreate(): void {
    this.created.set(null);
    void this.router.navigateByUrl('/students');
  }

  submit(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.error.set(null);
    this.fieldErrors.set({});

    const value = this.form.getRawValue();
    const base = { ...value, dateOfBirth: value.dateOfBirth || null };

    if (this.id()) {
      this.api.update(this.id()!, base).subscribe({
        next: () => void this.router.navigateByUrl('/students'),
        error: (response: HttpErrorResponse) => this.handleSaveError(response),
      });
    } else {
      const payload = { ...base, parents: this.stagedParents().map((s) => s.link) };
      this.api.create(payload).subscribe({
        // Hold on the page to surface the generated credentials, then navigate on "Done".
        next: (result) => {
          this.saving.set(false);
          this.created.set(result);
        },
        error: (response: HttpErrorResponse) => this.handleSaveError(response),
      });
    }
  }

  private handleSaveError(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    this.fieldErrors.set(problem?.errors ?? {});
    this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
    this.saving.set(false);
  }
}
