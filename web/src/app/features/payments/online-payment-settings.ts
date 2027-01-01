import { Component, signal, ChangeDetectionStrategy } from '@angular/core';
import { TPipe } from '../../core/i18n';
import { KashierSettingsPage } from './kashier-settings';
import { PaymobSettingsPage } from './paymob-settings';

/** Settings → Online payments: one tab per gateway. A center may connect either, or both. */
@Component({
  selector: 'app-online-payment-settings',
  imports: [TPipe, KashierSettingsPage, PaymobSettingsPage],
  template: `
    <div class="tabs" role="group" [attr.aria-label]="'nav.onlinePayments' | t">
      @for (p of providers; track p) {
        <button type="button" [class.active]="provider() === p" [attr.aria-pressed]="provider() === p"
                (click)="provider.set(p)">{{ p }}</button>
      }
    </div>
    @if (provider() === 'Paymob') { <app-paymob-settings /> } @else { <app-kashier-settings /> }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .tabs { display: inline-flex; border: 1px solid var(--line); border-radius: var(--radius-sm); overflow: hidden; margin-bottom: 1rem; }
    button { background: none; border: 0; padding: 0.5rem 1.3rem; cursor: pointer; font-weight: 650; color: var(--ink, inherit); }
    button.active { background: var(--brand); color: var(--on-brand); }
  `,
})
export class OnlinePaymentSettingsPage {
  protected readonly providers = ['Paymob', 'Kashier'] as const;
  protected readonly provider = signal<'Paymob' | 'Kashier'>('Paymob');
}
