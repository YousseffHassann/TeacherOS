import { Component, input, output, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { TPipe } from '../core/i18n';
import { NavIcon, NavIconName } from '../core/nav-icon';

@Component({
  selector: 'app-mobile-nav',
  imports: [RouterLink, RouterLinkActive, TPipe, NavIcon],
  template: `
    <nav class="mobile-dock no-print" [attr.aria-label]="'nav.primary' | t">
      @for (item of items(); track item.path) {
        <a [routerLink]="item.path" routerLinkActive="active" ariaCurrentWhenActive="page"
          [routerLinkActiveOptions]="{ exact: item.exact ?? false }">
          <app-nav-icon [name]="item.icon" /><span>{{ item.label | t }}</span>
          @if (item.count) { <b class="dock-count">{{ item.count > 9 ? '9+' : item.count }}</b> }
        </a>
      }
      @if (hasMenu()) {
        <button type="button" (click)="openMenu.emit()" [class.active]="menuOpen() || moreActive()" [attr.aria-expanded]="menuOpen()" [attr.aria-controls]="menuControls()">
          <app-nav-icon name="menu" /><span>{{ 'nav.more' | t }}</span>
        </button>
      }
    </nav>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: none; }
    @media (max-width: 900px) {
      :host { display: block; flex: none; }
      .mobile-dock {
        display: flex; align-items: stretch; gap: 0.25rem;
        padding: 0.4rem max(0.5rem, env(safe-area-inset-right)) max(0.4rem, env(safe-area-inset-bottom)) max(0.5rem, env(safe-area-inset-left));
        background: var(--card); border-top: 1px solid var(--line);
        box-shadow: 0 -4px 24px rgb(15 23 42 / 0.04);
      }
      a, button {
        position: relative; flex: 1; min-width: 0; min-height: 54px; border: 0;
        display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 0.25rem;
        padding: 0.35rem 0.1rem; border-radius: 12px; background: transparent;
        color: var(--ink-soft); font: inherit; font-size: 0.68rem; font-weight: 600; cursor: pointer;
      }
      a.active, button.active { background: var(--brand-soft); color: var(--brand); }
      a, button { transition: color 160ms ease, background-color 160ms ease, transform 160ms ease; }
      a:active, button:active { transform: scale(0.95); }
      span { max-width: 100%; overflow-wrap: anywhere; text-align: center; line-height: 1.4; }
      .dock-count { position: absolute; top: 0; inset-inline-end: 15%; background: var(--danger); color: var(--on-danger); border-radius: 1rem; padding: 0.05rem 0.35rem; font-size: 0.6rem; }
    }
    @media print { :host { display: none; } }
  `,
})
export class MobileNav {
  readonly items = input.required<MobileNavItem[]>();
  readonly hasMenu = input(false);
  readonly menuOpen = input(false);
  readonly moreActive = input(false);
  readonly menuControls = input('workspace-menu');
  readonly openMenu = output<void>();
}

export interface MobileNavItem {
  path: string;
  label: string;
  icon: NavIconName;
  exact?: boolean;
  count?: number;
}
