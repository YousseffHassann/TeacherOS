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
import { StudyLamp } from './study-lamp';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink, TPipe, PasswordField, Brand, StudyLamp],
  template: `
    <div class="login-wrap">
      <div class="login-scene">
      <aside class="study-space">
        <span class="study-label">{{ 'auth.studyLabel' | t }}</span>
        <button type="button" class="lamp-switch" (click)="activateLamp($event)"
                [attr.aria-pressed]="lampOn()" [attr.aria-expanded]="lampOn()"
                aria-controls="login-card" [attr.aria-label]="(lampOn() ? 'auth.lampOff' : 'auth.lampOn') | t">
          <app-study-lamp [on]="lampOn()" (pulled)="lampOn.set(!lampOn())" />
          <span class="lamp-hint">{{ (lampOn() ? 'auth.lampOff' : 'auth.lampOn') | t }}</span>
        </button>
        <h2>{{ 'auth.studyTitle' | t }}</h2>
        <p>{{ 'auth.studyDescription' | t }}</p>
      </aside>
      <form id="login-card" class="card login-card" [class.is-off]="!lampOn()"
            [inert]="!lampOn()" [attr.aria-hidden]="!lampOn()" [formGroup]="form" (ngSubmit)="submit()">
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
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./login.scss'],
})
export class LoginPage {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly i18n = inject(I18n);
  protected readonly theme = inject(ThemeService);
  protected readonly lampOn = signal(true);

  protected activateLamp(event: MouseEvent): void {
    // Native button activation from Enter, Space, and assistive technology.
    // Pointer users toggle by pulling the SVG cord instead.
    if (event.detail === 0) this.lampOn.set(!this.lampOn());
  }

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
