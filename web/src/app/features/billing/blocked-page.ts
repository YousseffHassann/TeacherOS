import { Component, inject, ChangeDetectionStrategy } from '@angular/core';
import { AuthService } from '../../core/auth.service';
import { TPipe } from '../../core/i18n';

/**
 * Where students and parents land when their center's Muthabr subscription has expired
 * (the API answers 402 for everything). Teachers are sent to /billing instead — they can fix it.
 */
@Component({
  selector: 'app-blocked-page',
  imports: [TPipe],
  template: `
    <div class="blocked">
      <div class="card">
        <div class="icon">⏸️</div>
        <h1>{{ 'billing.blockedTitle' | t }}</h1>
        <p class="muted">{{ 'billing.blockedBody' | t }}</p>
        <button class="btn btn-outline" (click)="auth.logout()">{{ 'nav.signout' | t }}</button>
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .blocked { min-height: 100dvh; display: flex; align-items: center; justify-content: center; padding: 1rem; }
    .card { max-width: 460px; text-align: center; padding: 2rem; }
    .icon { font-size: 2.6rem; margin-bottom: 0.6rem; }
    h1 { font-size: 1.3rem; margin-bottom: 0.6rem; }
    p { margin-bottom: 1.2rem; }
  `,
})
export class BlockedPage {
  protected readonly auth = inject(AuthService);
}
