import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, TelegramLinkCode, TelegramStatus } from '../../core/models';

/** Role-agnostic account page: change password + link Telegram for notifications. */
@Component({
  selector: 'app-account-settings',
  imports: [ReactiveFormsModule, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'account.title' | t }}</h1>
    </div>

    <div class="card form-card">
      <h2>{{ 'account.changePassword' | t }}</h2>

      @if (passwordMessage()) {
        <div class="alert" [class.alert-ok]="!passwordError()" [class.alert-danger]="passwordError()">
          {{ passwordMessage() }}
        </div>
      }

      <form [formGroup]="form" (ngSubmit)="changePassword()">
        <div class="field">
          <label for="current">{{ 'account.currentPassword' | t }}</label>
          <input id="current" type="password" formControlName="currentPassword"
                 autocomplete="current-password" dir="ltr" />
        </div>
        <div class="field">
          <label for="new">{{ 'auth.newPassword' | t }}</label>
          <input id="new" type="password" formControlName="newPassword"
                 autocomplete="new-password" dir="ltr" />
          <small class="muted">{{ 'auth.passwordHint' | t }}</small>
        </div>
        <button class="btn" type="submit" [disabled]="form.invalid || saving()">
          {{ (saving() ? 'common.saving' : 'common.save') | t }}
        </button>
      </form>
    </div>

    <div class="card form-card">
      <h2>{{ 'account.telegram' | t }}</h2>
      <p class="muted">{{ 'account.telegramHint' | t }}</p>

      @if (telegram(); as status) {
        @if (!status.configured) {
          <p class="muted">{{ 'account.telegramNotConfigured' | t }}</p>
        } @else if (status.linked) {
          <div class="alert alert-ok">{{ 'account.telegramLinked' | t }}</div>
          <button class="btn btn-outline-danger" (click)="unlink()" [disabled]="busy()">
            {{ 'account.telegramUnlink' | t }}
          </button>
        } @else if (linkCode(); as link) {
          <p>{{ 'account.telegramOpen' | t }}</p>
          <a class="btn" [href]="link.deepLink" target="_blank" rel="noopener"
             (click)="startPollingStatus()">
            {{ 'account.telegramOpenBot' | t }} (&#64;{{ telegram()?.botUsername }})
          </a>
          <p class="muted code-hint" dir="ltr">/start {{ link.code }}</p>
        } @else {
          <button class="btn" (click)="createLink()" [disabled]="busy()">
            {{ 'account.telegramLink' | t }}
          </button>
        }
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  styles: `
    .form-card { max-width: 560px; margin-bottom: 1rem; }
    h2 { font-size: 1.05rem; margin-bottom: 0.6rem; }
    form { display: flex; flex-direction: column; }
    .btn { align-self: flex-start; }
    small { display: block; margin-top: 0.3rem; }
    .code-hint { margin-top: 0.6rem; font-size: 0.85rem; }
    .btn-outline-danger { background: none; color: var(--danger, #c33); border: 1px solid currentColor; }
  `,
})
export class AccountSettingsPage {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);

  protected readonly saving = signal(false);
  protected readonly busy = signal(false);
  protected readonly passwordMessage = signal<string | null>(null);
  protected readonly passwordError = signal(false);
  protected readonly telegram = signal<TelegramStatus | null>(null);
  protected readonly linkCode = signal<TelegramLinkCode | null>(null);

  private statusPoll?: ReturnType<typeof setInterval>;

  protected readonly form = this.fb.nonNullable.group({
    currentPassword: ['', Validators.required],
    newPassword: ['', [Validators.required, Validators.minLength(8)]],
  });

  constructor() {
    this.refreshStatus();
  }

  changePassword(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.passwordMessage.set(null);

    const { currentPassword, newPassword } = this.form.getRawValue();
    this.auth.changePassword(currentPassword, newPassword).subscribe({
      next: () => {
        this.form.reset();
        this.passwordMessage.set(this.i18n.t('account.passwordChanged'));
        this.passwordError.set(false);
        this.saving.set(false);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        const validation = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
        this.passwordMessage.set(validation ?? problem?.detail ?? this.i18n.t('common.error'));
        this.passwordError.set(true);
        this.saving.set(false);
      },
    });
  }

  createLink(): void {
    this.busy.set(true);
    this.auth.telegramLinkCode().subscribe({
      next: (link) => {
        this.linkCode.set(link);
        this.busy.set(false);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.passwordMessage.set(problem?.detail ?? this.i18n.t('common.error'));
        this.passwordError.set(true);
        this.busy.set(false);
      },
    });
  }

  /** After the bot chat opens, watch for the link to complete so the UI flips itself. */
  startPollingStatus(): void {
    clearInterval(this.statusPoll);
    let ticks = 0;
    this.statusPoll = setInterval(() => {
      if (++ticks > 24 || this.telegram()?.linked) {
        clearInterval(this.statusPoll);
        return;
      }
      this.refreshStatus();
    }, 5000);
  }

  unlink(): void {
    this.busy.set(true);
    this.auth.telegramUnlink().subscribe({
      next: () => {
        this.linkCode.set(null);
        this.busy.set(false);
        this.refreshStatus();
      },
      error: () => this.busy.set(false),
    });
  }

  private refreshStatus(): void {
    this.auth.telegramStatus().subscribe((status) => {
      this.telegram.set(status);
      if (status.linked) this.linkCode.set(null);
    });
  }
}
