import { Component, ElementRef, inject, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { I18n, TPipe } from '../core/i18n';
import { NavIcon } from '../core/nav-icon';
import { ThemeService } from '../core/theme';

/** Compact portal controls: keep the learning screen visible on small phones. */
@Component({
  selector: 'app-mobile-account',
  imports: [RouterLink, TPipe, NavIcon],
  host: { '(document:pointerdown)': 'outside($event)', '(document:keydown.escape)': 'close(true)' },
  template: `
    <details #menu>
      <summary [attr.aria-label]="'nav.account' | t"><app-nav-icon name="settings" /></summary>
      <div class="account-panel">
        <strong>{{ auth.displayName() }}</strong>
        <div class="preferences">
          <button type="button" (click)="i18n.toggle()">{{ i18n.lang() === 'en' ? 'العربية' : 'English' }}</button>
          <button type="button" (click)="theme.toggle()" [attr.aria-label]="'theme.toggle' | t">{{ theme.isDark() ? '☀️' : '🌙' }}</button>
        </div>
        <a [routerLink]="auth.settingsUrl()" (click)="close()">{{ 'nav.account' | t }}</a>
        <button type="button" (click)="auth.logout(); close()">{{ 'nav.signout' | t }}</button>
      </div>
    </details>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: none; }
    @media (max-width: 900px) { :host { display: block; position: relative; flex: none; } }
    summary { list-style: none; display: grid; place-items: center; width: 44px; height: 44px; cursor: pointer; border: 1px solid var(--line); border-radius: var(--radius-sm); color: var(--ink-soft); }
    summary::-webkit-details-marker { display: none; }
    details[open] summary { color: var(--brand); background: var(--brand-soft); }
    .account-panel { position: absolute; top: calc(100% + 0.5rem); inset-inline-end: 0; z-index: 45; width: min(260px, calc(100vw - 2rem)); padding: 0.75rem; display: grid; gap: 0.4rem; background: var(--card); color: var(--ink); border: 1px solid var(--line); border-radius: var(--radius); box-shadow: var(--shadow-2); }
    strong { padding: 0.4rem; overflow-wrap: anywhere; }
    .preferences { display: flex; gap: 0.4rem; }
    .preferences button:first-child { flex: 1; }
    button, a { display: flex; align-items: center; min-height: 44px; padding: 0.5rem 0.75rem; background: var(--raised); color: var(--ink); border: 0; border-radius: var(--radius-sm); font: inherit; text-align: start; cursor: pointer; }
    button:hover, a:hover { background: var(--brand-soft); color: var(--brand); }
  `,
})
export class MobileAccount {
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);
  protected readonly theme = inject(ThemeService);
  private readonly menu = viewChild<ElementRef<HTMLDetailsElement>>('menu');
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected outside(event: Event): void {
    if (event.target instanceof Node && !this.host.nativeElement.contains(event.target)) this.close();
  }

  protected close(focus = false): void {
    const menu = this.menu()?.nativeElement;
    if (!menu?.open) return;
    menu.open = false;
    if (focus) menu.querySelector('summary')?.focus();
  }
}
