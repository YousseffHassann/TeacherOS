import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiProblem } from '../../core/models';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';
import { PasswordField } from '../../core/password-field';

/** Self-service onboarding: creates the tenant + its owner account and signs in. */
@Component({
  selector: 'app-register',
  imports: [ReactiveFormsModule, RouterLink, TPipe, PasswordField],
  template: `
    <div class="login-wrap">
      <form class="card login-card" [formGroup]="form" (ngSubmit)="submit()">
        <div class="lang-row">
          <button type="button" class="lang" (click)="i18n.toggle()">
            {{ i18n.lang() === 'en' ? 'العربية' : 'English' }}
          </button>
        </div>
        @if (pending()) {
          <div class="pending-view">
            <div class="pending-icon" aria-hidden="true">⏳</div>
            <h1>{{ 'auth.pendingTitle' | t }}</h1>
            <p class="muted">{{ 'auth.registerPending' | t }}</p>
            <a class="btn" routerLink="/login">{{ 'auth.backToLogin' | t }}</a>
          </div>
        } @else {
        <h1>{{ 'auth.registerTitle' | t }}</h1>
        <p class="muted">{{ 'auth.registerSubtitle' | t }}</p>

        @if (error()) {
          <div class="alert alert-danger">{{ error() }}</div>
        }

        <div class="field">
          <label for="tenantName">{{ 'auth.centerNameEn' | t }}</label>
          <input id="tenantName" formControlName="tenantName" dir="ltr" />
          @if (form.controls.tenantName.touched && form.controls.tenantName.hasError('pattern')) {
            <span class="field-error">{{ 'auth.englishOnly' | t }}</span>
          }
          <small class="muted">{{ 'auth.centerNameEnHint' | t }}</small>
        </div>
        <div class="field">
          <label for="tenantNameAr">{{ 'auth.centerNameAr' | t }}</label>
          <input id="tenantNameAr" formControlName="tenantNameAr" dir="rtl" />
          @if (form.controls.tenantNameAr.touched && form.controls.tenantNameAr.hasError('pattern')) {
            <span class="field-error">{{ 'auth.arabicOnly' | t }}</span>
          }
        </div>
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
        <div class="field">
          <label for="email">{{ 'auth.email' | t }}</label>
          <input id="email" type="email" formControlName="email" autocomplete="username" dir="ltr" />
        </div>
        <div class="field">
          <label for="password">{{ 'auth.password' | t }}</label>
          <app-password-field #pw>
            <input id="password" [type]="pw.type()" formControlName="password"
                   autocomplete="new-password" dir="ltr" />
          </app-password-field>
          <small class="muted">{{ 'auth.passwordHint' | t }}</small>
        </div>

        <button class="btn" type="submit" [disabled]="form.invalid || loading()">
          {{ (loading() ? 'auth.registering' : 'auth.register') | t }}
        </button>

        <a class="muted switch-link" routerLink="/login">{{ 'auth.haveAccount' | t }}</a>
        <a class="muted switch-link" routerLink="/">{{ 'auth.backHome' | t }}</a>
        }
      </form>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .login-wrap { min-height: 100dvh; display: grid; place-items: center; }
    .login-card { width: min(440px, calc(100vw - 2rem)); display: flex; flex-direction: column; padding: clamp(1.25rem, 5vw, 2.2rem); }
    .name-row { display: flex; gap: 0.8rem; }
    @media (max-width: 480px) { .name-row { flex-direction: column; gap: 0; } }
    .name-row .field { flex: 1; min-width: 0; }
    .name-row input { width: 100%; }
    .btn { justify-content: center; margin-top: 0.4rem; padding-block: 0.65rem; }
    .switch-link { margin-top: 0.9rem; text-align: center; font-size: 0.85rem; }
    .pending-view { text-align: center; padding: 1.2rem 0 0.6rem; }
    .pending-view .pending-icon { font-size: 2.6rem; margin-bottom: 0.6rem; }
    .pending-view h1 { margin-bottom: 0.4rem; }
    .pending-view p { margin-bottom: 1.2rem; }
    .pending-view .btn { display: inline-flex; }
    .lang-row { display: flex; justify-content: flex-end; }
    .lang {
      background: none; border: 1px solid var(--line); border-radius: var(--radius-sm);
      padding: 0.25rem 0.7rem; cursor: pointer; color: var(--ink-soft);
    }
    small { display: block; margin-top: 0.3rem; }
  `,
})
export class RegisterPage {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);

  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly pending = signal(false);

  protected readonly form = this.fb.nonNullable.group({
    // English name drives the students' login domain, so it must carry Latin letters.
    tenantName: ['', [Validators.required, Validators.pattern(/[A-Za-z]/)]],
    tenantNameAr: ['', [Validators.required, Validators.pattern(/[؀-ۿ]/)]],
    firstName: ['', Validators.required],
    lastName: ['', Validators.required],
    firstNameAr: ['', [Validators.required, Validators.pattern(/[؀-ۿ]/)]],
    lastNameAr: ['', [Validators.required, Validators.pattern(/[؀-ۿ]/)]],
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required, Validators.minLength(8)]],
  });

  submit(): void {
    if (this.form.invalid) return;
    this.loading.set(true);
    this.error.set(null);

    this.auth.register(this.form.getRawValue()).subscribe({
      next: () => {
        this.pending.set(true);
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
}
