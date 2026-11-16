import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiProblem } from '../../core/models';
import { AuthService } from '../../core/auth.service';
import { Brand } from '../../core/brand';
import { I18n, TPipe } from '../../core/i18n';
import { PasswordField } from '../../core/password-field';
import { ThemeService } from '../../core/theme';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink, TPipe, PasswordField, Brand],
  template: `
    <div class="login-wrap">
      <form class="card login-card" [formGroup]="form" (ngSubmit)="submit()">
        <div class="lang-row">
          <button type="button" class="lang" (click)="i18n.toggle()">
            {{ i18n.lang() === 'en' ? 'العربية' : 'English' }}
          </button>
          <button type="button" class="lang" (click)="theme.toggle()"
                  [attr.aria-label]="'theme.toggle' | t" [title]="'theme.toggle' | t">
            {{ theme.isDark() ? '☀️' : '🌙' }}
          </button>
        </div>
        <h1 class="brand-head"><app-brand size="lg" tone="brand" /></h1>
        <p class="muted">{{ 'auth.subtitle' | t }}</p>

        @if (error()) {
          <div class="alert alert-danger">{{ error() }}</div>
        }

        <div class="field">
          <label for="email">{{ 'auth.email' | t }}</label>
          <input id="email" type="email" formControlName="email" autocomplete="username" dir="ltr" />
        </div>
        <div class="field">
          <label for="password">{{ 'auth.password' | t }}</label>
          <app-password-field #pw>
            <input id="password" [type]="pw.type()" formControlName="password" autocomplete="current-password" dir="ltr" />
          </app-password-field>
        </div>

        <button class="btn" type="submit" [disabled]="form.invalid || loading()">
          {{ (loading() ? 'auth.signingIn' : 'auth.signin') | t }}
        </button>

        <a class="muted forgot-link" routerLink="/forgot-password">{{ 'auth.forgot' | t }}</a>
        <a class="muted forgot-link" routerLink="/register">{{ 'auth.noAccount' | t }}</a>
        <a class="muted forgot-link" routerLink="/">{{ 'auth.backHome' | t }}</a>
      </form>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .login-wrap { min-height: 100dvh; display: grid; place-items: center; padding: max(2rem, env(safe-area-inset-top)) 1rem max(2rem, env(safe-area-inset-bottom)); background: radial-gradient(ellipse at 15% 10%, var(--brand-soft), transparent 55%), radial-gradient(ellipse at 85% 90%, var(--brand-soft), transparent 50%); }
    .login-card {
      width: min(440px, 100%);
      display: flex; flex-direction: column;
      padding: clamp(1.25rem, 5vw, 2.5rem);
      box-shadow: var(--shadow-2);
      border-top: 4px solid var(--brand);
    }
    .field { margin-bottom: 1.15rem; }
    .field input { min-height: 48px; }
    .lang { min-height: 44px; }
    .forgot-link { min-height: 32px; display: grid; place-items: center; }
    .brand-head { margin: 0.3rem 0 0.35rem; color: var(--ink); }
    .btn { justify-content: center; margin-top: 0.4rem; padding-block: 0.65rem; }
    .forgot-link { margin-top: 0.7rem; text-align: center; font-size: 0.85rem; }
    .lang-row { display: flex; justify-content: flex-end; gap: 0.4rem; }
    .lang {
      background: none; border: 1px solid var(--line); border-radius: var(--radius-sm);
      padding: 0.25rem 0.7rem; cursor: pointer; color: var(--ink-soft);
      transition: background-color 0.15s ease, border-color 0.15s ease;
    }
    .lang:hover { background: var(--brand-soft); border-color: var(--brand); }
  `,
})
export class LoginPage {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly i18n = inject(I18n);
  protected readonly theme = inject(ThemeService);

  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  submit(): void {
    if (this.form.invalid) return;
    this.loading.set(true);
    this.error.set(null);

    const { email, password } = this.form.getRawValue();
    this.auth.login(email, password).subscribe({
      next: () => {
        // A temporary-password account is sent straight to the change-password screen.
        const returnUrl = this.auth.mustChangePassword()
          ? this.auth.settingsUrl()
          : (this.route.snapshot.queryParamMap.get('returnUrl') ?? this.auth.homeUrl());
        void this.router.navigateByUrl(returnUrl);
      },
      error: (response: HttpErrorResponse) => {
        // Wrong credentials / rate limit get a localized message; anything else shows the server detail.
        const problem = response.error as ApiProblem | null;
        const message =
          response.status === 401
            // The server's detail is already localized and distinguishes "wrong
            // credentials" from "center awaiting approval".
            ? (problem?.detail ?? this.i18n.t('auth.invalid'))
            : response.status === 429
              ? this.i18n.t('auth.tooMany')
              : (problem?.detail ?? problem?.title ?? this.i18n.t('auth.failed'));
        this.error.set(message);
        this.loading.set(false);
      },
    });
  }
}
