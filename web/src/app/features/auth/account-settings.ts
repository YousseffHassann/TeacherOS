import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnDestroy, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, CenterBranding, TelegramLinkCode, TelegramStatus, WhatsAppGateway, WhatsAppSettings } from '../../core/models';
import { PasswordField } from '../../core/password-field';
import { WhatsAppSettingsApi } from '../../core/api.services';
import { DeviceNotifications } from '../notifications/device-notifications';
import { CenterLogo } from '../students/center-logo';
import { CenterIdentityForm } from './center-identity-form';

/** Role-agnostic account page: change password or email + link Telegram for notifications. */
@Component({
  selector: 'app-account-settings',
  imports: [FormsModule, PasswordField, ReactiveFormsModule, TPipe, CenterLogo, CenterIdentityForm, DeviceNotifications],
  template: `
    <div class="page-head">
      <h1>{{ 'account.title' | t }}</h1>
    </div>

    <div class="card form-card">
      <h2>{{ 'account.changePassword' | t }}</h2>

      @if (auth.mustChangePassword()) {
        <div class="alert alert-danger">{{ 'account.mustChange' | t }}</div>
      }

      @if (passwordMessage()) {
        <div class="alert" [class.alert-ok]="!passwordError()" [class.alert-danger]="passwordError()">
          {{ passwordMessage() }}
        </div>
      }

      <form [formGroup]="form" (ngSubmit)="changePassword()">
        <div class="field">
          <label for="current">{{ 'account.currentPassword' | t }}</label>
          <app-password-field #curPw>
            <input id="current" [type]="curPw.type()" formControlName="currentPassword"
                   autocomplete="current-password" dir="ltr" />
          </app-password-field>
        </div>
        <div class="field">
          <label for="new">{{ 'auth.newPassword' | t }}</label>
          <app-password-field #newPw>
            <input id="new" [type]="newPw.type()" formControlName="newPassword"
                   autocomplete="new-password" dir="ltr" />
          </app-password-field>
          <small class="muted">{{ 'auth.passwordHint' | t }}</small>
        </div>
        <button class="btn" type="submit" [disabled]="form.invalid || saving()">
          {{ (saving() ? 'common.saving' : 'common.save') | t }}
        </button>
      </form>
    </div>

    <div class="card form-card">
      <h2>{{ 'account.email' | t }}</h2>
      <p class="muted">
        {{ 'account.emailHint' | t }} <strong dir="ltr">{{ auth.user()?.email }}</strong>
      </p>

      @if (emailMessage()) {
        <div class="alert" [class.alert-ok]="!emailError()" [class.alert-danger]="emailError()">
          {{ emailMessage() }}
        </div>
      }

      <form [formGroup]="emailForm" (ngSubmit)="changeEmail()">
        <div class="field">
          <label for="newEmail">{{ 'account.newEmail' | t }}</label>
          <input id="newEmail" type="email" formControlName="newEmail" autocomplete="email" dir="ltr" />
        </div>
        <div class="field">
          <label for="emailPassword">{{ 'account.currentPassword' | t }}</label>
          <app-password-field #emailPw>
            <input id="emailPassword" [type]="emailPw.type()" formControlName="currentPassword"
                   autocomplete="current-password" dir="ltr" />
          </app-password-field>
        </div>
        <button class="btn" type="submit" [disabled]="emailForm.invalid || savingEmail()">
          {{ (savingEmail() ? 'common.saving' : 'common.save') | t }}
        </button>
      </form>
    </div>

    <app-device-notifications />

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

    @if (isStaff) {
    <div class="card form-card">
      <h2>{{ 'branding.title' | t }}</h2>
      <p class="muted">{{ 'branding.hint' | t }}</p>
      <app-center-logo (changed)="logo.set($event)" />
    </div>

    <div class="card form-card">
      <h2>{{ 'branding.identityTitle' | t }}</h2>
      <p class="muted">{{ 'branding.identityHint' | t }}</p>
      <app-center-identity-form [logoDataUrl]="logo()?.logoDataUrl" />
    </div>

    <div class="card form-card">
      <h2>{{ 'account.whatsapp' | t }}</h2>
      <p class="muted">{{ 'account.waHint' | t }}</p>

      @if (wa(); as w) {
        @if (!w.configured) {
          @if (w.nexusWaAvailable) {
            <fieldset class="wa-method" [disabled]="waBusy()">
              <legend>{{ 'account.waMethod' | t }}</legend>
              <label class="wa-method-option">
                <input type="radio" name="waMethod" value="NexusWa"
                       [checked]="w.provider === 'nexuswa'" (change)="waSetGateway('NexusWa')" />
                <span>
                  <strong>{{ 'account.waMethodQr' | t }}</strong>
                  <small class="muted">{{ 'account.waMethodQrHint' | t }}</small>
                </span>
              </label>
              <label class="wa-method-option">
                <input type="radio" name="waMethod" value="WaPilot"
                       [checked]="w.provider !== 'nexuswa'" (change)="waSetGateway('WaPilot')" />
                <span>
                  <strong>{{ 'account.waMethodWaPilot' | t }}</strong>
                  <small class="muted">{{ 'account.waMethodWaPilotHint' | t }}</small>
                </span>
              </label>
            </fieldset>
          }
          @if (w.provider === 'nexuswa') {
            <p class="muted">{{ 'account.waNexusSetup' | t }}</p>
            <p class="muted">{{ 'account.waSpareNumber' | t }}</p>
            <button class="btn" (click)="waConnect()" [disabled]="waBusy()">
              {{ 'account.waConnect' | t }}
            </button>
          } @else {
            <p class="muted">
              {{ 'account.waSetup' | t }}
              <a href="https://app.wapilot.net/whatsapp/instances" target="_blank" rel="noopener" dir="ltr">wapilot.net</a>
            </p>
            <div class="field">
              <label for="waId">{{ 'account.waIdInstance' | t }}</label>
              <input id="waId" [(ngModel)]="waId" dir="ltr" autocomplete="off" />
            </div>
            <div class="field">
              <label for="waToken">{{ 'account.waApiToken' | t }}</label>
              <input id="waToken" [(ngModel)]="waToken" dir="ltr" autocomplete="off" />
            </div>
            <button class="btn" (click)="waSave()" [disabled]="waBusy() || !waId.trim() || !waToken.trim()">
              {{ 'account.waSave' | t }}
            </button>
          }
        } @else if (w.state === 'authorized') {
          <div class="alert alert-ok">
            {{ 'account.waLinked' | t }}
            @if (w.phone) { <span dir="ltr">— +{{ w.phone }}</span> }
          </div>
          <button class="btn btn-outline-danger" (click)="waClear()" [disabled]="waBusy()">
            {{ 'account.waUnlink' | t }}
          </button>
        } @else if (w.state === 'notAuthorized') {
          <p>{{ 'account.waScan' | t }}</p>
          @if (w.qrBase64) {
            <img class="wa-qr" [src]="'data:image/png;base64,' + w.qrBase64" alt="WhatsApp QR" />
          } @else {
            <p class="muted">{{ 'common.loading' | t }}</p>
          }
          <button class="btn btn-outline-danger" (click)="waClear()" [disabled]="waBusy()">
            {{ 'account.waUnlink' | t }}
          </button>
        } @else {
          <div class="alert alert-warn">{{ 'account.waState' | t }} {{ w.state }}</div>
          <button class="btn btn-outline" (click)="waRefresh()" [disabled]="waBusy()">↻</button>
          <button class="btn btn-outline-danger" (click)="waClear()" [disabled]="waBusy()">
            {{ 'account.waUnlink' | t }}
          </button>
        }
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .form-card {  margin-bottom: 1rem; }
    h2 { font-size: 1.05rem; margin-bottom: 0.6rem; }
    form { display: flex; flex-direction: column; }
    .btn { align-self: flex-start; }
    small { display: block; margin-top: 0.3rem; }
    .code-hint { margin-top: 0.6rem; font-size: 0.85rem; }
    .btn-outline-danger { background: none; color: var(--danger, #c33); border: 1px solid currentColor; }
    .wa-qr {
      width: min(70vw, 260px); display: block; margin: 0.6rem 0;
      background: #fff; padding: 10px; border-radius: 12px; border: 1px solid var(--line);
      image-rendering: pixelated;
    }
    .wa-method { border: 0; padding: 0; margin: 0 0 0.9rem; display: grid; gap: 0.5rem; }
    .wa-method legend { font-weight: 600; margin-bottom: 0.4rem; padding: 0; }
    .wa-method-option {
      display: flex; gap: 0.6rem; align-items: flex-start; cursor: pointer;
      padding: 0.6rem 0.75rem; border: 1px solid var(--line); border-radius: 10px;
    }
    .wa-method-option:has(input:checked) { border-color: var(--accent, #d9773c); }
    .wa-method-option input { margin-top: 0.25rem; }
    .wa-method-option small { margin-top: 0.15rem; }
  `,
})
export class AccountSettingsPage implements OnDestroy {
  /** Fresh branding after a logo change, so the identity preview follows without a refetch. */
  protected readonly logo = signal<CenterBranding | null>(null);
  private readonly fb = inject(FormBuilder);
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly i18n = inject(I18n);
  protected readonly isStaff = inject(AuthService).hasRole('Teacher', 'CenterAdmin');

  protected readonly saving = signal(false);
  protected readonly busy = signal(false);
  protected readonly passwordMessage = signal<string | null>(null);
  protected readonly passwordError = signal(false);
  protected readonly savingEmail = signal(false);
  protected readonly emailMessage = signal<string | null>(null);
  protected readonly emailError = signal(false);
  protected readonly telegram = signal<TelegramStatus | null>(null);
  protected readonly linkCode = signal<TelegramLinkCode | null>(null);

  private statusPoll?: ReturnType<typeof setInterval>;

  private readonly waApi = inject(WhatsAppSettingsApi);
  protected readonly wa = signal<WhatsAppSettings | null>(null);
  protected readonly waBusy = signal(false);
  protected waId = '';
  protected waToken = '';
  private waTimer?: ReturnType<typeof setTimeout>;

  protected readonly form = this.fb.nonNullable.group({
    currentPassword: ['', Validators.required],
    newPassword: ['', [Validators.required, Validators.minLength(8)]],
  });

  protected readonly emailForm = this.fb.nonNullable.group({
    newEmail: ['', [Validators.required, Validators.email]],
    currentPassword: ['', Validators.required],
  });

  constructor() {
    this.refreshStatus();
    if (this.isStaff) this.waRefresh();
  }

  waRefresh(): void {
    this.waApi.status().subscribe({
      next: (status) => {
        this.wa.set(status);
        // While waiting for the scan, keep pulling fresh QR codes (they rotate ~20s).
        clearTimeout(this.waTimer);
        if (status.state === 'notAuthorized')
          this.waTimer = setTimeout(() => this.waRefresh(), 15000);
      },
      error: () => this.wa.set({
        configured: false, state: 'error', qrBase64: null, phone: null, idInstance: null,
        provider: this.wa()?.provider ?? 'wapilot',
        nexusWaAvailable: this.wa()?.nexusWaAvailable ?? false,
      }),
    });
  }

  /** The teacher's own choice of gateway. Only the choice moves: whatever was linked on
   *  the other gateway stays saved server-side, so switching back restores it. */
  waSetGateway(gateway: WhatsAppGateway): void {
    if ((this.wa()?.provider === 'nexuswa') === (gateway === 'NexusWa')) return;
    this.waBusy.set(true);
    clearTimeout(this.waTimer);
    this.waApi.setGateway(gateway).subscribe({
      next: (status) => {
        this.wa.set(status);
        this.waBusy.set(false);
        if (status.state === 'notAuthorized')
          this.waTimer = setTimeout(() => this.waRefresh(), 15000);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.passwordMessage.set(problem?.detail ?? this.i18n.t('common.error'));
        this.passwordError.set(true);
        this.waBusy.set(false);
        this.waRefresh(); // snap the radios back to what the server actually has
      },
    });
  }

  /** NexusWa: no credentials to paste — the server creates the instance, then the
   *  usual QR polling takes over. */
  waConnect(): void {
    this.waBusy.set(true);
    this.waApi.save('', '').subscribe({
      next: (status) => {
        this.wa.set(status);
        this.waBusy.set(false);
        clearTimeout(this.waTimer);
        if (status.state === 'notAuthorized')
          this.waTimer = setTimeout(() => this.waRefresh(), 15000);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.passwordMessage.set(problem?.detail ?? this.i18n.t('common.error'));
        this.passwordError.set(true);
        this.waBusy.set(false);
      },
    });
  }

  waSave(): void {
    this.waBusy.set(true);
    this.waApi.save(this.waId.trim(), this.waToken.trim()).subscribe({
      next: (status) => {
        this.wa.set(status);
        this.waBusy.set(false);
        this.waId = '';
        this.waToken = '';
        clearTimeout(this.waTimer);
        if (status.state === 'notAuthorized')
          this.waTimer = setTimeout(() => this.waRefresh(), 15000);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.passwordMessage.set(problem?.detail ?? this.i18n.t('common.error'));
        this.passwordError.set(true);
        this.waBusy.set(false);
      },
    });
  }

  waClear(): void {
    this.waBusy.set(true);
    clearTimeout(this.waTimer);
    this.waApi.clear().subscribe({
      next: () => {
        this.waBusy.set(false);
        this.waRefresh();
      },
      error: () => this.waBusy.set(false),
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.waTimer);
    clearInterval(this.statusPoll);
  }

  changePassword(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.passwordMessage.set(null);

    const wasForced = this.auth.mustChangePassword();
    const { currentPassword, newPassword } = this.form.getRawValue();
    this.auth.changePassword(currentPassword, newPassword).subscribe({
      next: () => {
        this.form.reset();
        this.passwordMessage.set(this.i18n.t('account.passwordChanged'));
        this.passwordError.set(false);
        this.saving.set(false);
        // The server has cleared the must-change flag; release the student to their home.
        if (wasForced) void this.router.navigateByUrl(this.auth.homeUrl());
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

  changeEmail(): void {
    if (this.emailForm.invalid) return;
    this.savingEmail.set(true);
    this.emailMessage.set(null);

    const { newEmail, currentPassword } = this.emailForm.getRawValue();
    this.auth.changeEmail(newEmail.trim(), currentPassword).subscribe({
      next: () => {
        this.emailForm.reset();
        this.emailMessage.set(this.i18n.t('account.emailChanged'));
        this.emailError.set(false);
        this.savingEmail.set(false);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        const validation = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
        this.emailMessage.set(validation ?? problem?.detail ?? this.i18n.t('common.error'));
        this.emailError.set(true);
        this.savingEmail.set(false);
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
