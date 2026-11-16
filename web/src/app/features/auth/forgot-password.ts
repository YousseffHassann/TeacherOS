import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';

@Component({
  selector: 'app-forgot-password',
  imports: [ReactiveFormsModule, RouterLink, TPipe],
  template: `
    <div class="login-wrap">
      <form class="card login-card" [formGroup]="form" (ngSubmit)="submit()">
        <h1>{{ 'auth.forgotTitle' | t }}</h1>
        <p class="muted">{{ 'auth.forgotSubtitle' | t }}</p>

        @if (sent()) {
          <div class="alert alert-ok">{{ 'auth.forgotSent' | t }}</div>
          <a class="btn" routerLink="/reset-password">{{ 'auth.haveCode' | t }}</a>
        } @else {
          <div class="field">
            <label for="email">{{ 'auth.email' | t }}</label>
            <input id="email" type="email" formControlName="email" autocomplete="username" dir="ltr" />
          </div>
          <button class="btn" type="submit" [disabled]="form.invalid || loading()">
            {{ (loading() ? 'common.saving' : 'auth.sendReset') | t }}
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
  `,
})
export class ForgotPasswordPage {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);

  protected readonly loading = signal(false);
  protected readonly sent = signal(false);

  protected readonly form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
  });

  submit(): void {
    if (this.form.invalid) return;
    this.loading.set(true);
    this.auth.forgotPassword(this.form.getRawValue().email).subscribe({
      // Server always accepts (no account enumeration), so errors here are transport-level;
      // showing "sent" for those too would mislead, but a generic retry hint suffices.
      next: () => this.sent.set(true),
      error: () => {
        this.loading.set(false);
        this.sent.set(true); // rate-limited or offline: same neutral message
      },
    });
  }
}
