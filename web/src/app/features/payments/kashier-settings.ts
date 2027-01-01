import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { KashierSettingsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { KashierAccountStatus, KashierSettings, PaymobEnvironment } from '../../core/models';
import { PasswordField } from '../../core/password-field';
import { problemText } from '../../core/problem-text';

/**
 * Center-admin onboarding for Kashier (card, mobile wallet, cash at a Basata kiosk). Keys are stored
 * encrypted and never read back; leaving them blank keeps the saved ones, so switching a method on or
 * off needs no re-entry. No webhook to paste: every payment carries its own callback address.
 */
@Component({
  selector: 'app-kashier-settings',
  imports: [ReactiveFormsModule, TPipe, PasswordField],
  template: `
    <div class="page-head"><h1>{{ 'kashier.title' | t }}</h1></div>
    <p class="muted lead">{{ 'kashier.subtitle' | t }}</p>

    @if (message(); as msg) {
      <div class="alert" role="status" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ msg }}</div>
    }

    @if (loading()) {
      <p class="muted">{{ 'common.loading' | t }}</p>
    } @else if (settings(); as s) {
      @if (!s.available) {
        <div class="alert alert-warn">{{ 'kashier.unavailable' | t }}</div>
      }

      <div class="card form-card">
        <h2>{{ 'kashier.setupTitle' | t }}</h2>
        <ol class="steps">
          <li>{{ 'kashier.step1' | t }} <a href="https://merchant.kashier.io" target="_blank" rel="noopener" dir="ltr">merchant.kashier.io</a></li>
          <li>{{ 'kashier.step2' | t }}</li>
          <li>
            {{ 'kashier.step3' | t }}
            @if (s.serverIpAddress) { <code dir="ltr">{{ s.serverIpAddress }}</code> } @else { {{ 'kashier.askIp' | t }} }
          </li>
          <li>{{ 'kashier.step4' | t }}</li>
        </ol>
      </div>

      <div class="card form-card">
        <h2>{{ 'paymob.statusTitle' | t }}</h2>
        @for (env of environments; track env) {
          <div class="status-row">
            <span class="env-name">{{ (env === 'Live' ? 'paymob.envLive' : 'paymob.envTest') | t }}</span>
            @if (connected(env); as acc) {
              <span class="badge badge-ok">{{ 'paymob.connected' | t }}</span>
              <span class="muted small" dir="ltr">{{ acc.merchantId }} · sk •••• {{ acc.secretKeyLast4 }} · api •••• {{ acc.apiKeyLast4 }}</span>
              <button class="btn btn-outline btn-sm" type="button" (click)="remove(env)" [disabled]="busy()">{{ 'paymob.remove' | t }}</button>
            } @else {
              <span class="badge badge-off">{{ 'paymob.notConnected' | t }}</span>
            }
          </div>
        }
      </div>

      <div class="card form-card">
        <h2>{{ 'paymob.connectTitle' | t }}</h2>
        <div class="field">
          <span class="field-label">{{ 'paymob.environment' | t }}</span>
          <div class="seg">
            @for (env of environments; track env) {
              <button type="button" class="seg-btn" [class.active]="selectedEnv() === env"
                      [attr.aria-pressed]="selectedEnv() === env" (click)="selectEnv(env)">
                {{ (env === 'Live' ? 'paymob.envLive' : 'paymob.envTest') | t }}
              </button>
            }
          </div>
          @if (selectedEnv() === 'Live') { <small class="muted">{{ 'paymob.liveWarn' | t }}</small> }
        </div>

        <form [formGroup]="form" (ngSubmit)="save()">
          <div class="field">
            <label for="k-mid">{{ 'kashier.merchantId' | t }}</label>
            <input id="k-mid" formControlName="merchantId" dir="ltr" autocomplete="off" placeholder="MID-..." />
          </div>
          <div class="field">
            <label for="k-sk">{{ 'kashier.secretKey' | t }}</label>
            <app-password-field #skPw showLabel="paymob.showSecret" hideLabel="paymob.hideSecret">
              <input id="k-sk" [type]="skPw.type()" formControlName="secretKey" dir="ltr" autocomplete="off" [placeholder]="keyPlaceholder()" />
            </app-password-field>
          </div>
          <div class="field">
            <label for="k-api">{{ 'kashier.apiKey' | t }}</label>
            <app-password-field #apiPw showLabel="paymob.showSecret" hideLabel="paymob.hideSecret">
              <input id="k-api" [type]="apiPw.type()" formControlName="apiKey" dir="ltr" autocomplete="off" [placeholder]="keyPlaceholder()" />
            </app-password-field>
            @if (connected(selectedEnv())) { <small class="muted">{{ 'kashier.keepKeys' | t }}</small> }
          </div>

          <fieldset class="methods">
            <legend>{{ 'kashier.methods' | t }}</legend>
            <label><input type="checkbox" formControlName="cardEnabled" /> {{ 'opay.method.Card' | t }}</label>
            <label><input type="checkbox" formControlName="walletEnabled" /> {{ 'opay.method.Wallet' | t }}</label>
            <label><input type="checkbox" formControlName="kioskEnabled" /> {{ 'opay.method.Kiosk' | t }}</label>
            <small class="muted">{{ 'kashier.methodsHint' | t }}</small>
          </fieldset>

          <button class="btn" type="submit" [disabled]="form.invalid || busy() || !s.available">
            {{ (busy() ? 'common.saving' : 'common.save') | t }}
          </button>
        </form>
      </div>
    } @else {
      <div class="alert alert-danger">{{ 'common.error' | t }}</div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .lead { max-width: 640px; margin-bottom: 1rem; }
    .form-card { margin-bottom: 1rem; }
    h2 { font-size: 1.05rem; margin-bottom: 0.4rem; }
    form { display: flex; flex-direction: column; }
    form .btn { align-self: flex-start; }
    small { display: block; margin-top: 0.3rem; }
    .steps { margin: 0; padding-inline-start: 1.2rem; display: grid; gap: 0.4rem; }
    code { background: var(--raised); border: 1px solid var(--line); border-radius: 6px; padding: 0.1rem 0.45rem; }
    .status-row { display: flex; align-items: center; gap: 0.6rem; flex-wrap: wrap; padding: 0.5rem 0; }
    .status-row + .status-row { border-top: 1px solid var(--line); }
    .env-name, .field-label { font-weight: 650; min-width: 3.5rem; }
    .field-label { display: block; margin-bottom: 0.3rem; }
    .small { font-size: 0.8rem; }
    .btn-sm { padding: 0.25rem 0.6rem; font-size: 0.85rem; margin-inline-start: auto; }
    .seg { display: inline-flex; border: 1px solid var(--line); border-radius: var(--radius-sm); overflow: hidden; }
    .seg-btn { background: none; border: 0; padding: 0.45rem 1.1rem; cursor: pointer; font-weight: 600; color: var(--ink, inherit); }
    .seg-btn.active { background: var(--brand); color: var(--on-brand); }
    .methods { border: 1px solid var(--line); border-radius: var(--radius-sm); padding: 0.75rem; margin: 0.25rem 0 0.9rem; display: grid; gap: 0.5rem; }
    .methods legend { font-weight: 600; padding: 0 0.35rem; }
    .methods label { display: flex; gap: 0.5rem; align-items: center; cursor: pointer; }
    .methods input { width: auto; }
  `,
})
export class KashierSettingsPage {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(KashierSettingsApi);
  private readonly i18n = inject(I18n);

  protected readonly environments: PaymobEnvironment[] = ['Test', 'Live'];
  protected readonly settings = signal<KashierSettings | null>(null);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly selectedEnv = signal<PaymobEnvironment>('Test');
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);
  protected readonly keyPlaceholder = computed(() => (this.connected(this.selectedEnv()) ? '••••••••' : ''));

  protected readonly form = this.fb.nonNullable.group({
    merchantId: ['', Validators.required],
    secretKey: '',
    apiKey: '',
    cardEnabled: true,
    walletEnabled: true,
    kioskEnabled: false,
  });

  constructor() {
    this.refresh();
  }

  protected connected(env: PaymobEnvironment): KashierAccountStatus | undefined {
    return this.settings()?.accounts.find((a) => a.environment === env && a.configured && a.isEnabled);
  }

  private refresh(): void {
    this.api.status().subscribe({
      next: (settings) => {
        this.settings.set(settings);
        this.loading.set(false);
        this.selectEnv(this.selectedEnv());
      },
      error: () => this.loading.set(false),
    });
  }

  protected selectEnv(env: PaymobEnvironment): void {
    this.selectedEnv.set(env);
    const acc = this.connected(env);
    this.form.reset({
      merchantId: acc?.merchantId ?? '',
      secretKey: '',
      apiKey: '',
      cardEnabled: acc?.cardEnabled ?? true,
      walletEnabled: acc?.walletEnabled ?? true,
      kioskEnabled: acc?.kioskEnabled ?? false,
    });
  }

  protected save(): void {
    if (this.form.invalid) return;
    this.busy.set(true);
    const v = this.form.getRawValue();
    this.api
      .save({
        ...v,
        environment: this.selectedEnv(),
        merchantId: v.merchantId.trim(),
        secretKey: v.secretKey.trim() || null,
        apiKey: v.apiKey.trim() || null,
      })
      .subscribe({
        next: (settings) => {
          this.settings.set(settings);
          this.busy.set(false);
          this.selectEnv(this.selectedEnv()); // also wipes the typed keys
          this.setMessage(this.i18n.t('kashier.saved'), false);
        },
        error: (response: HttpErrorResponse) => this.fail(response),
      });
  }

  protected remove(env: PaymobEnvironment): void {
    this.busy.set(true);
    this.api.clear(env).subscribe({
      next: () => {
        this.busy.set(false);
        this.setMessage(this.i18n.t('paymob.removed'), false);
        this.refresh();
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  private fail(response: HttpErrorResponse): void {
    this.busy.set(false);
    this.setMessage(problemText(response, this.i18n.t('common.error')), true);
  }

  private setMessage(text: string, error: boolean): void {
    this.message.set(text);
    this.isError.set(error);
  }
}
