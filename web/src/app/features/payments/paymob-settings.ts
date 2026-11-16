import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { PaymobSettingsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, PaymobAccountStatus, PaymobEnvironment, PaymobSettings, SavePaymobSettings } from '../../core/models';
import { PasswordField } from '../../core/password-field';

/**
 * Center-admin onboarding for Paymob. A center connects its OWN merchant account here so parents
 * and students pay tuition directly into it — Muthabr never holds the money. Secrets are stored
 * encrypted and are never read back (only the last 4 digits are shown), so updating means re-entering
 * the keys. Backed by GET/PUT/DELETE /api/v1/settings/paymob (Teacher/CenterAdmin only).
 */
@Component({
  selector: 'app-paymob-settings',
  imports: [ReactiveFormsModule, TPipe, PasswordField],
  template: `
    <div class="page-head">
      <h1>{{ 'paymob.title' | t }}</h1>
    </div>
    <p class="muted lead">{{ 'paymob.subtitle' | t }}</p>

    @if (message(); as msg) {
      <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ msg }}</div>
    }

    <div class="card form-card">
      <p class="muted">
        {{ 'paymob.dashboardHint' | t }}
        <a href="https://accept.paymob.com" target="_blank" rel="noopener" dir="ltr">accept.paymob.com</a>
      </p>
    </div>

    <!-- Webhook URL: the center pastes this into its Paymob callbacks so payments confirm automatically. -->
    <div class="card form-card">
      <h2>{{ 'paymob.webhookTitle' | t }}</h2>
      <p class="muted">{{ 'paymob.webhookHint' | t }}</p>
      <div class="webhook-row">
        <code dir="ltr">{{ webhookUrl }}</code>
        <button class="btn btn-outline" type="button" (click)="copyWebhook()">
          {{ (copied() ? 'paymob.copied' : 'paymob.copy') | t }}
        </button>
      </div>
    </div>

    <!-- Current connection status per environment. -->
    <div class="card form-card">
      <h2>{{ 'paymob.statusTitle' | t }}</h2>
      @if (loading()) {
        <p class="muted">{{ 'common.loading' | t }}</p>
      } @else {
        @for (env of environments; track env) {
          <div class="status-row">
            <span class="env-name">{{ (env === 'Live' ? 'paymob.envLive' : 'paymob.envTest') | t }}</span>
            @if (accountFor(env); as acc) {
              @if (acc.configured && acc.isEnabled) {
                <span class="badge badge-ok">{{ 'paymob.connected' | t }}</span>
                <span class="muted small" dir="ltr">
                  sk •••• {{ acc.secretKeyLast4 }} · hmac •••• {{ acc.hmacSecretLast4 }}
                </span>
                <button class="btn btn-outline-danger btn-sm" type="button"
                        (click)="remove(env)" [disabled]="busy()">
                  {{ (removingEnv() === env ? 'paymob.removing' : 'paymob.remove') | t }}
                </button>
              } @else {
                <span class="badge">{{ 'paymob.notConnected' | t }}</span>
              }
            } @else {
              <span class="badge">{{ 'paymob.notConnected' | t }}</span>
            }
          </div>
        }
      }
    </div>

    <!-- Connect / replace credentials. -->
    <div class="card form-card">
      <h2>{{ 'paymob.connectTitle' | t }}</h2>

      <div class="field">
        <label>{{ 'paymob.environment' | t }}</label>
        <div class="seg">
          @for (env of environments; track env) {
            <button type="button" class="seg-btn" [class.active]="selectedEnv() === env"
                    (click)="selectEnv(env)">
              {{ (env === 'Live' ? 'paymob.envLive' : 'paymob.envTest') | t }}
            </button>
          }
        </div>
        @if (selectedEnv() === 'Live') {
          <small class="muted">{{ 'paymob.liveWarn' | t }}</small>
        }
      </div>

      <form [formGroup]="form" (ngSubmit)="save()">
        <div class="field">
          <label for="pk">{{ 'paymob.publicKey' | t }}</label>
          <input id="pk" formControlName="publicKey" dir="ltr" autocomplete="off"
                 placeholder="egy_pk_..." />
          <small class="muted">{{ 'paymob.pkHint' | t }}</small>
        </div>
        <div class="field">
          <label for="sk">{{ 'paymob.secretKey' | t }}</label>
          <app-password-field #skPw showLabel="paymob.showSecret" hideLabel="paymob.hideSecret">
            <input id="sk" [type]="skPw.type()" formControlName="secretKey" dir="ltr" autocomplete="off"
                   placeholder="egy_sk_..." />
          </app-password-field>
          <small class="muted">{{ 'paymob.skHint' | t }}</small>
        </div>
        <div class="field">
          <label for="hmac">{{ 'paymob.hmacSecret' | t }}</label>
          <app-password-field #hmacPw showLabel="paymob.showSecret" hideLabel="paymob.hideSecret">
            <input id="hmac" [type]="hmacPw.type()" formControlName="hmacSecret" dir="ltr" autocomplete="off" />
          </app-password-field>
        </div>

        <fieldset class="ids">
          <legend>{{ 'paymob.integrationIds' | t }}</legend>
          <small class="muted">{{ 'paymob.integrationHint' | t }}</small>
          <div class="id-grid">
            <div class="field">
              <label for="card">{{ 'paymob.card' | t }}</label>
              <input id="card" type="number" formControlName="cardIntegrationId" dir="ltr" inputmode="numeric" />
            </div>
            <div class="field">
              <label for="wallet">{{ 'paymob.wallet' | t }}</label>
              <input id="wallet" type="number" formControlName="walletIntegrationId" dir="ltr" inputmode="numeric" />
            </div>
            <div class="field">
              <label for="instapay">{{ 'paymob.instapay' | t }}</label>
              <input id="instapay" type="number" formControlName="instaPayIntegrationId" dir="ltr" inputmode="numeric" />
            </div>
            <div class="field">
              <label for="meeza">{{ 'paymob.meeza' | t }}</label>
              <input id="meeza" type="number" formControlName="meezaIntegrationId" dir="ltr" inputmode="numeric" />
            </div>
          </div>
        </fieldset>

        <p class="muted small">{{ 'paymob.secretsHidden' | t }}</p>
        <button class="btn" type="submit" [disabled]="form.invalid || busy()">
          {{ (busy() ? 'common.saving' : 'common.save') | t }}
        </button>
      </form>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .lead { max-width: 640px; margin-bottom: 1rem; }
    .form-card {  margin-bottom: 1rem; }
    h2 { font-size: 1.05rem; margin-bottom: 0.4rem; }
    form { display: flex; flex-direction: column; }
    .btn { align-self: flex-start; }
    small { display: block; margin-top: 0.3rem; }
    .webhook-row { display: flex; gap: 0.6rem; align-items: center; flex-wrap: wrap; }
    .webhook-row code {
      flex: 1; min-width: 240px; background: var(--surface-2, #f2f3f7); border: 1px solid var(--line);
      border-radius: var(--radius-sm); padding: 0.5rem 0.65rem; font-size: 0.85rem; overflow-x: auto;
    }
    .status-row {
      display: flex; align-items: center; gap: 0.6rem; flex-wrap: wrap;
      padding: 0.5rem 0; border-top: 1px solid var(--line);
    }
    .status-row:first-of-type { border-top: 0; }
    .env-name { font-weight: 650; min-width: 3.5rem; }
    .badge {
      font-size: 0.75rem; font-weight: 700; padding: 0.1rem 0.5rem; border-radius: 999px;
      background: var(--surface-2, #eceef3); color: var(--muted, #667);
    }
    .badge-ok { background: rgba(30, 160, 90, 0.15); color: var(--ok, #178a52); }
    .small { font-size: 0.8rem; }
    .btn-sm { padding: 0.25rem 0.6rem; font-size: 0.85rem; margin-inline-start: auto; }
    .btn-outline-danger { background: none; color: var(--danger, #c33); border: 1px solid currentColor; }
    .seg { display: inline-flex; border: 1px solid var(--line); border-radius: var(--radius-sm); overflow: hidden; }
    .seg-btn {
      background: none; border: 0; padding: 0.45rem 1.1rem; cursor: pointer; font-weight: 600;
      color: var(--ink, inherit);
    }
    .seg-btn.active { background: var(--brand); color: var(--on-brand); border-color: var(--brand); }
    .ids { border: 1px solid var(--line); border-radius: var(--radius-sm); padding: 0.75rem; margin: 0.25rem 0 0.75rem; }
    .ids legend { font-weight: 600; padding: 0 0.35rem; }
    .id-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.6rem 1rem; margin-top: 0.5rem; }
    @media (max-width: 560px) { .id-grid { grid-template-columns: 1fr; } }
  `,
})
export class PaymobSettingsPage {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(PaymobSettingsApi);
  private readonly i18n = inject(I18n);

  protected readonly environments: PaymobEnvironment[] = ['Test', 'Live'];
  protected readonly webhookUrl = `${window.location.origin}/api/v1/payments/paymob/webhook`;

  protected readonly settings = signal<PaymobSettings | null>(null);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly removingEnv = signal<PaymobEnvironment | null>(null);
  protected readonly selectedEnv = signal<PaymobEnvironment>('Test');
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);
  protected readonly copied = signal(false);

  protected readonly accountFor = (env: PaymobEnvironment): PaymobAccountStatus | undefined =>
    this.settings()?.accounts.find((a) => a.environment === env);

  protected readonly form = this.fb.group({
    publicKey: this.fb.nonNullable.control('', Validators.required),
    secretKey: this.fb.nonNullable.control('', Validators.required),
    hmacSecret: this.fb.nonNullable.control('', Validators.required),
    cardIntegrationId: this.fb.control<number | null>(null),
    walletIntegrationId: this.fb.control<number | null>(null),
    instaPayIntegrationId: this.fb.control<number | null>(null),
    meezaIntegrationId: this.fb.control<number | null>(null),
  });

  constructor() {
    this.refresh();
  }

  private refresh(): void {
    this.loading.set(true);
    this.api.status().subscribe({
      next: (settings) => {
        this.settings.set(settings);
        this.loading.set(false);
        // Prefill the non-secret fields for the selected env, but never clobber typed input.
        if (this.form.pristine) this.selectEnv(this.selectedEnv());
      },
      error: () => this.loading.set(false),
    });
  }

  selectEnv(env: PaymobEnvironment): void {
    this.selectedEnv.set(env);
    // Prefill the non-secret fields from the stored account so editing integration ids is easy;
    // secrets are never returned, so they always start blank.
    const acc = this.accountFor(env);
    this.form.reset({
      publicKey: acc?.publicKey ?? '',
      secretKey: '',
      hmacSecret: '',
      cardIntegrationId: acc?.cardIntegrationId ?? null,
      walletIntegrationId: acc?.walletIntegrationId ?? null,
      instaPayIntegrationId: acc?.instaPayIntegrationId ?? null,
      meezaIntegrationId: acc?.meezaIntegrationId ?? null,
    });
  }

  save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const v = this.form.getRawValue();
    if (!v.cardIntegrationId && !v.walletIntegrationId && !v.instaPayIntegrationId && !v.meezaIntegrationId) {
      this.setMessage(this.i18n.t('paymob.needOneIntegration'), true);
      return;
    }

    const request: SavePaymobSettings = {
      environment: this.selectedEnv(),
      publicKey: v.publicKey.trim(),
      secretKey: v.secretKey.trim(),
      hmacSecret: v.hmacSecret.trim(),
      cardIntegrationId: v.cardIntegrationId,
      walletIntegrationId: v.walletIntegrationId,
      instaPayIntegrationId: v.instaPayIntegrationId,
      meezaIntegrationId: v.meezaIntegrationId,
    };

    this.busy.set(true);
    this.api.save(request).subscribe({
      next: (settings) => {
        this.settings.set(settings);
        this.busy.set(false);
        // Wipe the entered secrets from the form after a successful save.
        this.form.patchValue({ secretKey: '', hmacSecret: '' });
        this.setMessage(this.i18n.t('paymob.saved'), false);
      },
      error: (response: HttpErrorResponse) => {
        this.busy.set(false);
        this.setMessage(this.problemDetail(response), true);
      },
    });
  }

  remove(env: PaymobEnvironment): void {
    this.busy.set(true);
    this.removingEnv.set(env);
    this.api.clear(env).subscribe({
      next: () => {
        this.busy.set(false);
        this.removingEnv.set(null);
        this.setMessage(this.i18n.t('paymob.removed'), false);
        this.refresh();
      },
      error: (response: HttpErrorResponse) => {
        this.busy.set(false);
        this.removingEnv.set(null);
        this.setMessage(this.problemDetail(response), true);
      },
    });
  }

  copyWebhook(): void {
    void navigator.clipboard?.writeText(this.webhookUrl);
    this.copied.set(true);
    setTimeout(() => this.copied.set(false), 2000);
  }

  private setMessage(text: string, error: boolean): void {
    this.message.set(text);
    this.isError.set(error);
  }

  private problemDetail(response: HttpErrorResponse): string {
    const problem = response.error as ApiProblem | null;
    const validation = problem?.errors ? Object.values(problem.errors).flat()[0] : null;
    return validation ?? problem?.detail ?? this.i18n.t('common.error');
  }
}
