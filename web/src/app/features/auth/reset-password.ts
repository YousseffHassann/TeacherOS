import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem } from '../../core/models';
import { PasswordField } from '../../core/password-field';

/**
 * Two entry modes: with ?token=… from the email link (email/code fields hidden),
 * or manual email + 6-digit code received over Telegram.
 */
@Component({
  selector: 'app-reset-password',
  imports: [ReactiveFormsModule, RouterLink, TPipe, PasswordField],
  template: `
    <div class="login-wrap">
      <form class="card login-card" [formGroup]="form" (ngSubmit)="submit()">
        <h1>{{ 'auth.resetTitle' | t }}</h1>

        @if (error()) {
          <div class="alert alert-danger">{{ error() }}</div>
        }
        @if (done()) {
          <div class="alert alert-ok">{{ 'auth.resetDone' | t }}</div>
          <a class="btn" routerLink="/login">{{ 'auth.signin' | t }}</a>
        } @else {
          @if (!token) {
            <div class="field">
              <label for="email">{{ 'auth.email' | t }}</label>
              <input id="email" type="email" formControlName="email" autocomplete="username" dir="ltr" />
            </div>
            <div class="field">
              <label for="code">{{ 'auth.resetCode' | t }}</label>
              <input id="code" formControlName="code" inputmode="numeric" maxlength="6" dir="ltr" />
            </div>
          }
          <div class="field">
            <label for="newPassword">{{ 'auth.newPassword' | t }}</label>
            <app-password-field #pw>
              <input id="newPassword" [type]="pw.type()" formControlName="newPassword"
                     autocomplete="new-password" dir="ltr" />
            </app-password-field>
            <small class="muted">{{ 'auth.passwordHint' | t }}</small>
          </div>
          <button class="btn" type="submit" [disabled]="form.invalid || loading()">
            {{ (loading() ? 'common.saving' : 'auth.resetSubmit') | t }}
          </button>
        }

        <a class="muted back-link" routerLink="/login">{{ 'auth.backToLogin' | t }}</a>
      </form>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .login-wrap { min-height: 100dvh; display: grid; place-items: center; }
    .login-card { width: min(400px, calc(100vw - 2rem)); display: flex; flex-direction: column; padding: clamp(1.25rem, 5vw, 2.2rem); }
    .btn { justify-content: center; margin-top: 0.4rem; padding-block: 0.65rem; text-align: center; }
    .back-link { margin-top: 1rem; text-align: center; font-size: 0.85rem; }
    small { display: block; margin-top: 0.3rem; }
  `,
})
export class ResetPasswordPage {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly i18n = inject(I18n);

  protected readonly token = inject(ActivatedRoute).snapshot.queryParamMap.get('token');
  protected readonly loading = signal(false);
  protected readonly done = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = this.fb.nonNullable.group({
    email: ['', this.token ? [] : [Validators.required, Validators.email]],
    code: ['', this.token ? [] : [Validators.required, Validators.minLength(6)]],
    newPassword: ['', [Validators.required, Validators.minLength(8)]],
  });

  submit(): void {
    if (this.form.invalid) return;
    this.loading.set(true);
    this.error.set(null);

    const { email, code, newPassword } = this.form.getRawValue();
    this.auth
      .resetPassword(this.token ? { token: this.token, newPassword } : { email, code, newPassword })
      .subscribe({
        next: () => {
          this.done.set(true);
          setTimeout(() => void this.router.navigateByUrl('/login'), 2500);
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
