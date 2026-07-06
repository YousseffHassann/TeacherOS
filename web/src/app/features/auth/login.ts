import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { ApiProblem } from '../../core/models';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, TPipe],
  template: `
    <div class="login-wrap">
      <form class="card login-card" [formGroup]="form" (ngSubmit)="submit()">
        <div class="lang-row">
          <button type="button" class="lang" (click)="i18n.toggle()">
            {{ i18n.lang() === 'en' ? 'العربية' : 'English' }}
          </button>
        </div>
        <h1>Teacher<span class="accent">OS</span></h1>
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
          <input id="password" type="password" formControlName="password" autocomplete="current-password" dir="ltr" />
        </div>

        <button class="btn" type="submit" [disabled]="form.invalid || loading()">
          {{ (loading() ? 'auth.signingIn' : 'auth.signin') | t }}
        </button>

        <p class="muted demo-hint" dir="ltr">{{ 'auth.demo' | t }}</p>
      </form>
    </div>
  `,
  styles: `
    .login-wrap { min-height: 100dvh; display: grid; place-items: center; }
    .login-card { width: min(380px, 92vw); display: flex; flex-direction: column; }
    .accent { color: var(--brand); }
    .btn { justify-content: center; margin-top: 0.4rem; }
    .demo-hint { font-size: 0.8rem; margin-top: 1rem; text-align: center; }
    .lang-row { display: flex; justify-content: flex-end; }
    .lang { background: none; border: 1px solid var(--line); border-radius: 8px; padding: 0.25rem 0.7rem; cursor: pointer; color: var(--ink-soft); }
  `,
})
export class LoginPage {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly i18n = inject(I18n);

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
        const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl') ?? this.auth.homeUrl();
        void this.router.navigateByUrl(returnUrl);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? problem?.title ?? this.i18n.t('auth.failed'));
        this.loading.set(false);
      },
    });
  }
}
