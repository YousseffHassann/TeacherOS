import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { BillingApi } from '../core/api.services';
import { AppBadge } from '../core/app-badge';
import { AuthService } from '../core/auth.service';
import { ChatUnread } from '../core/chat-unread';
import { I18n, TPipe } from '../core/i18n';
import { ThemeService } from '../core/theme';
import { SubscriptionState } from '../core/models';
import { NotificationUnread } from '../core/notification-unread';
import { Brand } from '../core/brand';
import { A11yModule } from '@angular/cdk/a11y';
import { NavIcon } from '../core/nav-icon';
import { MobileNav } from './mobile-nav';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, DatePipe, TPipe, Brand, NavIcon, MobileNav, A11yModule],
  host: { '(document:keydown.escape)': 'closeMenu()', '(window:resize)': 'onResize()' },
  template: `
    <div class="shell">
      <header class="mobile-bar no-print">
        <button class="icon-btn menu-btn" (click)="openMenu()" [attr.aria-label]="'nav.menu' | t" [attr.aria-expanded]="menuOpen()" aria-controls="workspace-menu"><app-nav-icon name="menu" /></button>
        <a class="logo" routerLink="/dashboard" aria-label="Muthabr"><app-brand size="sm" /></a>
        <div class="mobile-actions">
          <!-- One-tap inbox access while the drawer (and its badged link) is closed. -->
          <a class="icon-btn bell" routerLink="/notifications" [attr.aria-label]="'notif.title' | t">
            <app-nav-icon name="bell" />
            @if (notifUnread.count() > 0) {
              <span class="bell-dot">{{ notifUnread.count() > 9 ? '9+' : notifUnread.count() }}</span>
            }
          </a>
          <button class="icon-btn" (click)="theme.toggle()" [attr.aria-label]="'theme.toggle' | t">
            {{ theme.isDark() ? '☀️' : '🌙' }}
          </button>
        </div>
      </header>

      @if (menuOpen()) {
        <div class="backdrop no-print" (click)="closeMenu()"></div>
      }

      <aside id="workspace-menu" class="sidebar no-print" [class.open]="menuOpen()" [cdkTrapFocus]="menuOpen()" [cdkTrapFocusAutoCapture]="menuOpen()" [attr.role]="menuOpen() ? 'dialog' : null" [attr.aria-modal]="menuOpen() ? true : null" [attr.aria-label]="'nav.menu' | t">
        <button cdkFocusInitial class="icon-btn drawer-close" (click)="closeMenu()" [attr.aria-label]="'nav.closeMenu' | t"><app-nav-icon name="close" /></button>
        <a class="logo" routerLink="/dashboard" aria-label="Muthabr"><app-brand size="md" /></a>
        <nav (click)="closeMenu()">
          <span class="nav-section">{{ 'nav.workspace' | t }}</span>
          <a routerLink="/dashboard" routerLinkActive="active"><app-nav-icon name="home" />{{ 'nav.dashboard' | t }}</a>
          <a routerLink="/students" routerLinkActive="active"><app-nav-icon name="students" />{{ 'nav.students' | t }}</a>
          <a routerLink="/registration" routerLinkActive="active">{{ 'reg.navTitle' | t }}</a>
          <a routerLink="/parents" routerLinkActive="active">{{ 'nav.parents' | t }}</a>
          <span class="nav-section">{{ 'nav.teaching' | t }}</span>
          <a routerLink="/courses" routerLinkActive="active"><app-nav-icon name="book" />{{ 'nav.courses' | t }}</a>
          <a routerLink="/groups" routerLinkActive="active">{{ 'nav.groups' | t }}</a>
          <a routerLink="/lessons" routerLinkActive="active">{{ 'nav.lessons' | t }}</a>
          <a routerLink="/assignments" routerLinkActive="active">{{ 'nav.assignments' | t }}</a>
          <a routerLink="/exams" routerLinkActive="active">{{ 'nav.exams' | t }}</a>
          <a routerLink="/arena" routerLinkActive="active">{{ 'nav.arena' | t }} 🏟️</a>
          <a routerLink="/attendance" routerLinkActive="active">{{ 'nav.attendance' | t }}</a>
          <a routerLink="/checkin" routerLinkActive="active">{{ 'nav.checkin' | t }}</a>
          <span class="nav-section">{{ 'nav.management' | t }}</span>
          <a routerLink="/payments" routerLinkActive="active">{{ 'nav.payments' | t }}</a>
          @if (auth.hasRole('Teacher', 'CenterAdmin')) {
            <a routerLink="/settings/payments" routerLinkActive="active">{{ 'nav.onlinePayments' | t }}</a>
            <a routerLink="/billing" routerLinkActive="active">{{ 'nav.billing' | t }}</a>
          }
          <a routerLink="/reports" routerLinkActive="active">{{ 'nav.reports' | t }}</a>
          <a routerLink="/announce" routerLinkActive="active">{{ 'notif.announce' | t }}</a>
          <span class="nav-section">{{ 'nav.connect' | t }}</span>
          <a routerLink="/messages" routerLinkActive="active">
            <app-nav-icon name="messages" />
            {{ 'nav.messages' | t }}
            @if (chatUnread.count() > 0) {
              <span class="nav-dot">{{ chatUnread.count() > 9 ? '9+' : chatUnread.count() }}</span>
            }
          </a>
          <a routerLink="/notifications" routerLinkActive="active">
            {{ 'notif.title' | t }}
            @if (notifUnread.count() > 0) {
              <span class="nav-dot">{{ notifUnread.count() > 9 ? '9+' : notifUnread.count() }}</span>
            }
          </a>
          <a routerLink="/assistant" routerLinkActive="active">{{ 'nav.assistant' | t }} ✨</a>
          <a routerLink="/ai-tools" routerLinkActive="active">{{ 'nav.ai' | t }}</a>
          <a routerLink="/knowledge" routerLinkActive="active">{{ 'nav.knowledge' | t }}</a>
          <a routerLink="/question-bank" routerLinkActive="active">{{ 'nav.questionBank' | t }}</a>
          <a routerLink="/topics" routerLinkActive="active">{{ 'nav.topics' | t }}</a>
          <a routerLink="/settings" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }"><app-nav-icon name="settings" />{{ 'nav.account' | t }}</a>
          @if (auth.hasRole('Teacher', 'CenterAdmin') && !auth.hasRole('Assistant')) {
            <a routerLink="/settings/assistants" routerLinkActive="active">{{ 'nav.assistants' | t }}</a>
          }
          @if (auth.hasRole('PlatformAdmin')) {
            <a routerLink="/admin/centers" routerLinkActive="active">{{ 'adminCenters.title' | t }}</a>
          }
        </nav>
        <div class="sidebar-footer">
          <div class="footer-row">
            <button class="lang-toggle" (click)="i18n.toggle()">
              {{ i18n.lang() === 'en' ? 'العربية' : 'English' }}
            </button>
            <button class="theme-toggle" (click)="theme.toggle()" [attr.aria-label]="'theme.toggle' | t" [title]="'theme.toggle' | t">
              {{ theme.isDark() ? '☀️' : '🌙' }}
            </button>
          </div>
          <div class="user-name">{{ auth.displayName() }}</div>
          <div class="user-roles muted">{{ auth.user()?.roles?.join(', ') }}</div>
          <button class="btn btn-outline" (click)="auth.logout()">{{ 'nav.signout' | t }}</button>
        </div>
      </aside>

      <main class="content">
        @if (subscription(); as sub) {
          @if (sub.state !== 'Active') {
            <div class="alert alert-danger no-print">
              {{ 'billing.expiredBanner' | t }}
              <a routerLink="/billing">{{ 'billing.renewNow' | t }}</a>
            </div>
          } @else if (sub.daysRemaining <= 14) {
            <div class="alert alert-warn no-print">
              {{ 'billing.expiresBanner' | t }} {{ sub.paidUntilUtc | date: 'mediumDate' }}
              ({{ sub.daysRemaining }} {{ 'billing.daysLeft' | t }})
              <a routerLink="/billing">{{ 'billing.renewNow' | t }}</a>
            </div>
          }
        }
        <router-outlet />
      </main>
      <app-mobile-nav [items]="[
        { path: '/dashboard', label: 'nav.dashboard', icon: 'home' },
        { path: '/students', label: 'nav.students', icon: 'students' },
        { path: '/messages', label: 'nav.messages', icon: 'messages', count: chatUnread.count() }
      ]" [hasMenu]="true" [menuOpen]="menuOpen()" (openMenu)="openMenu()" />
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    /* Two independent columns: the sidebar and the content each scroll on their
       own, so each scrollbar sits on its own column's edge and follows the writing
       direction (sidebar's inner edge, content's outer edge) with no doubled bar. */
    .shell { display: flex; height: 100dvh; }
    .sidebar {
      width: 252px;
      background: linear-gradient(180deg, var(--side-bg), var(--side-bg-2));
      border-inline-end: 1px solid var(--side-line);
      color: var(--side-ink);
      display: flex;
      flex-direction: column;
      padding: 1.25rem 1rem;
      gap: 1.25rem;
      flex-shrink: 0;
      height: 100dvh;
      overflow-y: auto;
      overscroll-behavior: contain;
      scrollbar-width: thin;
      scrollbar-color: var(--side-line) transparent;
      transition: scrollbar-color 0.2s ease;
    }
    .sidebar:hover { scrollbar-color: var(--line-strong) transparent; }
    .logo { display: inline-flex; color: var(--side-ink-strong); padding: 0.1rem 0.25rem; }
    nav { display: flex; flex-direction: column; gap: 0.25rem; flex: 1; }
    .nav-section { padding: 1rem 0.75rem 0.25rem; color: var(--ink-soft); font-size: 0.7rem; font-weight: 600; }
    .nav-section:first-child { padding-top: 0; }
    nav a {
      display: flex; align-items: center; gap: 0.65rem;
      color: var(--side-ink);
      padding: 0.55rem 0.75rem;
      border-radius: var(--radius-sm);
      font-weight: 550;
      transition: background-color 0.12s ease;
    }
    nav a:hover { background: var(--side-hover); }
    nav a:not(:has(app-nav-icon)) { padding-inline-start: 2.75rem; }
    nav a.active {
      background: var(--brand-soft);
      color: var(--brand);
      font-weight: 650;
      box-shadow: inset 3px 0 var(--brand);
    }
    .nav-dot {
      background: var(--danger); color: var(--on-danger); border-radius: 999px;
      font-size: 0.68rem; font-weight: 700; padding: 0.05rem 0.4rem;
      margin-inline-start: 0.35rem; vertical-align: middle;
    }
    .sidebar-footer { border-top: 1px solid var(--side-line); padding-top: 1rem; display: grid; gap: 0.35rem; }
    .footer-row { display: flex; gap: 0.5rem; align-items: center; margin-bottom: 0.4rem; }
    .lang-toggle, .theme-toggle {
      background: var(--side-hover);
      border: 0; color: var(--side-ink); border-radius: var(--radius-sm);
      padding: 0.4rem; cursor: pointer; font-weight: 600; font-size: 0.9rem;
    }
    .lang-toggle { flex: 1; }
    .theme-toggle { width: 2.2rem; }
    .lang-toggle:hover, .theme-toggle:hover { background: var(--side-line); }
    .user-name { font-weight: 650; color: var(--side-ink-strong); }
    .user-roles { font-size: 0.8rem; color: var(--side-ink-faint); }
    .sidebar-footer .btn { margin-top: 0.4rem; color: var(--side-ink); border-color: var(--side-line); }
    .content { flex: 1; min-width: 0; padding: clamp(1.25rem, 3vw, 2.5rem); overflow-y: auto; overscroll-behavior: contain; scrollbar-gutter: stable; }
    .drawer-close { display: none; }

    /* Mobile: the sidebar becomes an off-canvas drawer behind a hamburger. */
    .mobile-bar { display: none; }
    .backdrop {
      position: fixed; inset: 0; z-index: 50;
      background: rgba(10, 14, 26, 0.5);
    }
    @media (max-width: 900px) {
      .shell { flex-direction: column; }
      .mobile-bar {
        display: flex; align-items: center; gap: 0.7rem;
        position: sticky; top: 0; z-index: 40;
        padding: max(0.65rem, env(safe-area-inset-top)) max(0.9rem, env(safe-area-inset-right)) 0.65rem max(0.9rem, env(safe-area-inset-left));
        flex: none;
        background: linear-gradient(180deg, var(--side-bg), var(--side-bg-2));
        border-bottom: 1px solid var(--side-line);
        color: var(--side-ink-strong);
      }
      .mobile-bar .logo { flex: 1; padding: 0; }
      .mobile-bar .icon-btn { color: var(--side-ink-strong); border-color: var(--side-line); }
      .mobile-actions { display: flex; gap: 0.5rem; align-items: center; }
      .menu-btn { font-size: 1.25rem; }
      .bell { position: relative; }
      .bell-dot {
        position: absolute; top: -6px; inset-inline-end: -6px;
        background: var(--danger); color: var(--on-danger); border-radius: 999px;
        font-size: 0.62rem; font-weight: 700; line-height: 1.25; padding: 0.05rem 0.35rem;
      }
      .sidebar {
        position: fixed; top: 0; bottom: 0; inset-inline-start: 0; z-index: 60;
        width: min(80vw, 300px);
        padding-top: max(1.25rem, env(safe-area-inset-top));
        padding-bottom: max(1.25rem, env(safe-area-inset-bottom));
        visibility: hidden;
        transform: translateX(-105%);
        transition: transform 0.22s ease;
        overflow-y: auto;
        box-shadow: var(--shadow-2);
      }
      :host-context(html[dir='rtl']) .sidebar { transform: translateX(105%); }
      .sidebar.open { transform: translateX(0) !important; visibility: visible; }
      .drawer-close { display: inline-flex; position: absolute; top: max(1rem, env(safe-area-inset-top)); inset-inline-end: 0.75rem; }
      nav a { padding: 0.7rem 0.85rem; } /* comfortable tap targets */
      .content { min-height: 0; padding: 1.25rem max(0.9rem, env(safe-area-inset-right)) 1.5rem max(0.9rem, env(safe-area-inset-left)); scrollbar-gutter: auto; }
    }

    /* Print sheets need the document to flow, not a clipped 100dvh scroller. */
    @media print {
      .shell { display: block; height: auto; }
      .content { overflow: visible; }
    }
  `,
})
export class ShellLayout {
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);
  protected readonly theme = inject(ThemeService);
  protected readonly chatUnread = inject(ChatUnread);
  protected readonly notifUnread = inject(NotificationUnread);
  private readonly billingApi = inject(BillingApi);

  protected readonly subscription = signal<SubscriptionState | null>(null);
  protected readonly menuOpen = signal(false);
  private menuTrigger: HTMLElement | null = null;

  protected openMenu(): void {
    this.menuTrigger = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    this.menuOpen.set(true);
  }

  protected closeMenu(): void {
    if (!this.menuOpen()) return;
    this.menuOpen.set(false);
    this.menuTrigger?.focus();
  }

  protected onResize(): void {
    if (window.innerWidth > 900) this.closeMenu();
  }

  constructor() {
    // The banner concerns the center's subscription; platform admins have no center.
    if (this.auth.hasRole('Teacher', 'CenterAdmin')) {
      this.billingApi
        .subscription()
        .subscribe((status) => this.subscription.set(status.subscription));
    }
    this.chatUnread.init();
    this.notifUnread.init();
    inject(AppBadge).start();
  }
}
