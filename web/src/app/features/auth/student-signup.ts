import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { RegistrationApi } from '../../core/api.services';
import { GRADE_STAGES } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, RegistrationLinkInfo, RelationshipType, SignupResult } from '../../core/models';
import { PasswordField } from '../../core/password-field';
import { isRegistrationPhone } from '../../core/registration-phone';

const parentDetailsValidator: ValidatorFn = (form) => {
  const name = form.get('parentName')?.value?.trim();
  return !name ? { parentNameRequired: true } : null;
};

/** Public student signup behind a teacher's registration link (/join/:token). The account
 *  is created locked; the student sees their auto-generated login email and waits for the
 *  teacher's approval. */
@Component({
  selector: 'app-student-signup',
  imports: [ReactiveFormsModule, RouterLink, TPipe, PasswordField],
  template: `
    <div class="join-wrap">
      <form class="card join-card" [formGroup]="form" (ngSubmit)="submit()">
        <div class="lang-row">
          <button type="button" class="lang" (click)="i18n.toggle()">
            {{ i18n.lang() === 'en' ? 'العربية' : 'English' }}
          </button>
        </div>

        @if (invalid()) {
          <div class="state-view">
            <div class="state-icon" aria-hidden="true">🔗</div>
            <h1>{{ 'reg.invalidTitle' | t }}</h1>
            <p class="muted">{{ invalidDetail() ?? ('reg.invalidBody' | t) }}</p>
            <a class="btn" routerLink="/login">{{ 'auth.backToLogin' | t }}</a>
          </div>
        } @else if (done(); as result) {
          <div class="state-view">
            <div class="state-icon" aria-hidden="true">✅</div>
            <h1>{{ (result.autoApproved ? 'reg.successTitleAuto' : 'reg.successTitle') | t }}</h1>
            <p class="muted">{{ (result.autoApproved ? 'reg.successBodyAuto' : 'reg.successBody') | t }}</p>
            @if (!result.autoApproved) {
              <p class="muted">{{ 'reg.parentCredentialsOnApproval' | t }}</p>
            } @else {
              <p [class.field-error]="!result.parentCredentialsSentWhatsApp">
                {{ (result.parentCredentialsSentWhatsApp ? 'reg.parentCredentialsSent' : 'reg.parentCredentialsFailed') | t }}
              </p>
            }
            <div class="email-box" dir="ltr">
              <code>{{ result.loginEmail }}</code>
              <button type="button" class="btn btn-outline copy-btn" (click)="copyEmail()">
                {{ (copied() ? 'reg.copied' : 'reg.copy') | t }}
              </button>
            </div>
            <a class="btn" routerLink="/login">{{ 'auth.backToLogin' | t }}</a>
          </div>
        } @else if (info(); as link) {
          <h1>{{ 'reg.joinTitle' | t }}</h1>
          <p class="muted">{{ 'reg.joinAt' | t }} <strong>{{ centerName() }}</strong></p>
          @if (link.groupName) {
            <p class="muted preset">{{ 'nav.groups' | t }}: {{ link.groupName }}</p>
          }
          @if (link.isOnlineOnly) {
            <p class="online-note">🌐 {{ 'reg.joinOnlineNote' | t }}</p>
          }

          @if (error()) {
            <div class="alert alert-danger">{{ error() }}</div>
          }

          <div class="name-row">
            <div class="field">
              <label for="firstName">{{ 'auth.firstNameEn' | t }}</label>
              <input id="firstName" formControlName="firstName" dir="ltr" />
            </div>
            <div class="field">
              <label for="lastName">{{ 'auth.lastNameEn' | t }}</label>
              <input id="lastName" formControlName="lastName" dir="ltr" />
            </div>
          </div>
          <div class="name-row">
            <div class="field">
              <label for="firstNameAr">{{ 'auth.firstNameAr' | t }}</label>
              <input id="firstNameAr" formControlName="firstNameAr" dir="rtl" />
              @if (form.controls.firstNameAr.touched && form.controls.firstNameAr.hasError('pattern')) {
                <span class="field-error">{{ 'auth.arabicOnly' | t }}</span>
              }
            </div>
            <div class="field">
              <label for="lastNameAr">{{ 'auth.lastNameAr' | t }}</label>
              <input id="lastNameAr" formControlName="lastNameAr" dir="rtl" />
              @if (form.controls.lastNameAr.touched && form.controls.lastNameAr.hasError('pattern')) {
                <span class="field-error">{{ 'auth.arabicOnly' | t }}</span>
              }
            </div>
          </div>

          @if (!link.gradeLevel) {
            <div class="field">
              <label for="gradeLevel">{{ 'reg.gradeSelf' | t }}</label>
              <select id="gradeLevel" formControlName="gradeLevel">
                <option value="" disabled hidden></option>
                @for (stage of gradeStages; track stage.stage) {
                  <optgroup [label]="stage.key | t">
                    @for (option of stage.options; track option.value) {
                      <option [value]="option.value">{{ option.key | t }}</option>
                    }
                  </optgroup>
                }
              </select>
            </div>
          }

          <div class="field">
            <label for="phoneNumber">{{ 'reg.phone' | t }}</label>
            <input id="phoneNumber" formControlName="phoneNumber" type="tel" dir="ltr" />
            <small class="muted">{{ 'reg.phoneHint' | t }}</small>
            @if (form.controls.phoneNumber.touched && form.controls.phoneNumber.invalid) {
              <span class="field-error">{{ 'reg.phoneInvalid' | t }}</span>
            }
          </div>
          <fieldset class="parent-details">
            <legend>{{ 'reg.parentDetails' | t }}</legend>
            <div class="name-row">
              <div class="field">
                <label for="parentName">{{ 'reg.parentName' | t }}</label>
                <input id="parentName" formControlName="parentName" maxlength="100" required autocomplete="section-parent name" />
                @if (form.hasError('parentNameRequired') && (form.controls.parentName.touched || form.controls.parentPhoneNumber.touched)) {
                  <span class="field-error">{{ 'reg.parentNameRequired' | t }}</span>
                }
              </div>
              <div class="field">
                <label for="parentPhoneNumber">{{ 'reg.parentPhone' | t }}</label>
                <input id="parentPhoneNumber" formControlName="parentPhoneNumber" type="tel" dir="ltr" maxlength="30" required autocomplete="section-parent tel" />
                <small class="muted">{{ 'reg.phoneHint' | t }}</small>
                @if (form.controls.parentPhoneNumber.touched && form.controls.parentPhoneNumber.invalid) {
                  <span class="field-error">{{ 'reg.phoneInvalid' | t }}</span>
                }
              </div>
            </div>
            <div class="field">
              <label for="parentRelationship">{{ 'students.relationship' | t }}</label>
              <select id="parentRelationship" formControlName="parentRelationship">
                <option value="Father">{{ 'rel.Father' | t }}</option>
                <option value="Mother">{{ 'rel.Mother' | t }}</option>
                <option value="Guardian">{{ 'rel.Guardian' | t }}</option>
                <option value="Other">{{ 'rel.Other' | t }}</option>
              </select>
            </div>
          </fieldset>

          <div class="field">
            <label for="password">{{ 'auth.password' | t }}</label>
            <app-password-field #pw>
              <input id="password" [type]="pw.type()" formControlName="password"
                     autocomplete="new-password" dir="ltr" />
            </app-password-field>
            <small class="muted">{{ 'auth.passwordHint' | t }}</small>
          </div>
          <div class="field">
            <label for="confirmPassword">{{ 'reg.confirmPassword' | t }}</label>
            <app-password-field #pw2>
              <input id="confirmPassword" [type]="pw2.type()" formControlName="confirmPassword"
                     autocomplete="new-password" dir="ltr" />
            </app-password-field>
            @if (form.controls.confirmPassword.touched && mismatch()) {
              <span class="field-error">{{ 'reg.passwordMismatch' | t }}</span>
            }
          </div>

          <button class="btn" type="submit" [disabled]="form.invalid || mismatch() || loading()">
            {{ (loading() ? 'reg.signingUp' : 'reg.signup') | t }}
          </button>
        } @else {
          <p class="muted loading-view">{{ 'common.loading' | t }}</p>
        }
      </form>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .join-wrap { min-height: 100dvh; display: grid; place-items: center; padding-block: 1.5rem; }
    .join-card { width: min(460px, calc(100vw - 2rem)); display: flex; flex-direction: column; padding: clamp(1.25rem, 5vw, 2.2rem); }
    .name-row { display: flex; gap: 0.8rem; }
    .name-row .field { flex: 1; min-width: 0; }
    .name-row input { width: 100%; }
    .parent-details { min-width: 0; margin: 0 0 1rem; padding: 0.8rem; border: 1px solid var(--line); border-radius: var(--radius-sm); }
    .parent-details legend { padding-inline: 0.35rem; font-weight: 600; }
    @media (max-width: 480px) { .name-row { flex-direction: column; gap: 0; } }
    .preset { margin-top: -0.4rem; }
    .online-note {
      border: 1px solid var(--line); border-radius: var(--radius-sm); padding: 0.55rem 0.8rem;
      font-size: 0.9rem; color: var(--ink-soft); margin-bottom: 0.6rem;
    }
    .btn { justify-content: center; margin-top: 0.4rem; padding-block: 0.65rem; }
    .state-view { text-align: center; padding: 1.2rem 0 0.6rem; }
    .state-view .state-icon { font-size: 2.6rem; margin-bottom: 0.6rem; }
    .state-view h1 { margin-bottom: 0.4rem; }
    .state-view p { margin-bottom: 1.2rem; }
    .state-view .btn { display: inline-flex; }
    .email-box {
      display: flex; align-items: center; justify-content: center; gap: 0.6rem;
      margin-bottom: 1.2rem; flex-wrap: wrap;
    }
    .email-box code {
      border: 1px dashed var(--line); border-radius: var(--radius-sm);
      padding: 0.45rem 0.8rem; font-size: 1rem; user-select: all;
    }
    .copy-btn { margin-top: 0; padding-block: 0.4rem; }
    .lang-row { display: flex; justify-content: flex-end; }
    .lang {
      background: none; border: 1px solid var(--line); border-radius: var(--radius-sm);
      padding: 0.25rem 0.7rem; cursor: pointer; color: var(--ink-soft);
    }
    .loading-view { text-align: center; padding: 1.5rem 0; }
    small { display: block; margin-top: 0.3rem; }
  `,
})
export class StudentSignupPage {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(RegistrationApi);
  private readonly token = inject(ActivatedRoute).snapshot.paramMap.get('token') ?? '';
  protected readonly i18n = inject(I18n);
  protected readonly gradeStages = GRADE_STAGES;

  protected readonly info = signal<RegistrationLinkInfo | null>(null);
  protected readonly invalid = signal(false);
  protected readonly invalidDetail = signal<string | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly done = signal<SignupResult | null>(null);
  protected readonly copied = signal(false);
  private readonly phoneValidator: ValidatorFn = (control) =>
    isRegistrationPhone(control.value ?? '', this.info()?.defaultPhoneCountryCode ?? '20') ? null : { phone: true };

  protected readonly form = this.fb.nonNullable.group({
    firstName: ['', Validators.required],
    lastName: ['', Validators.required],
    firstNameAr: ['', [Validators.required, Validators.pattern(/[؀-ۿ]/)]],
    lastNameAr: ['', [Validators.required, Validators.pattern(/[؀-ۿ]/)]],
    gradeLevel: [''],
    phoneNumber: ['', [Validators.required, Validators.maxLength(30), this.phoneValidator]],
    parentName: ['', [Validators.required, Validators.maxLength(100)]],
    parentPhoneNumber: ['', [Validators.required, Validators.maxLength(30), this.phoneValidator]],
    parentRelationship: this.fb.nonNullable.control<RelationshipType>('Guardian'),
    password: ['', [Validators.required, Validators.minLength(8)]],
    confirmPassword: ['', Validators.required],
  }, { validators: parentDetailsValidator });

  constructor() {
    this.api.linkInfo(this.token).subscribe({
      next: (info) => {
        this.info.set(info);
        this.form.controls.phoneNumber.updateValueAndValidity();
        this.form.controls.parentPhoneNumber.updateValueAndValidity();
        // A link without a preset grade asks the student to pick one.
        if (!info.gradeLevel) {
          this.form.controls.gradeLevel.addValidators(Validators.required);
          this.form.controls.gradeLevel.updateValueAndValidity();
        }
      },
      error: (response: HttpErrorResponse) => {
        // 409 carries a specific reason (e.g. the link filled up); anything else gets
        // the generic invalid-link explanation.
        const problem = response.error as ApiProblem | null;
        this.invalidDetail.set(response.status === 409 ? (problem?.detail ?? null) : null);
        this.invalid.set(true);
      },
    });
  }

  protected centerName(): string {
    const info = this.info();
    return info ? this.i18n.name(info.centerName, info.centerNameAr) : '';
  }

  protected mismatch(): boolean {
    const { password, confirmPassword } = this.form.getRawValue();
    return confirmPassword.length > 0 && password !== confirmPassword;
  }

  submit(): void {
    if (this.form.invalid || this.mismatch() || this.loading()) return;
    this.loading.set(true);
    this.error.set(null);

    const value = this.form.getRawValue();
    this.api
      .signup(this.token, {
        firstName: value.firstName.trim(),
        lastName: value.lastName.trim(),
        firstNameAr: value.firstNameAr.trim(),
        lastNameAr: value.lastNameAr.trim(),
        gradeLevel: value.gradeLevel || null,
        phoneNumber: value.phoneNumber.trim(),
        parentName: value.parentName.trim() || null,
        parentPhoneNumber: value.parentPhoneNumber.trim() || null,
        parentRelationship: value.parentRelationship,
        password: value.password,
      })
      .subscribe({
        next: (result) => {
          this.done.set(result);
          this.loading.set(false);
        },
        error: (response: HttpErrorResponse) => {
          const problem = response.error as ApiProblem | null;
          const validation = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
          this.error.set(validation ?? problem?.detail ?? this.i18n.t('common.error'));
          this.loading.set(false);
        },
      });
  }

  copyEmail(): void {
    const email = this.done()?.loginEmail;
    if (!email) return;
    navigator.clipboard?.writeText(email).then(() => {
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), 2000);
    });
  }
}
