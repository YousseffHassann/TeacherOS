import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { toSignal, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter, map } from 'rxjs';
import { A11yModule } from '@angular/cdk/a11y';
import { NavIcon } from '../core/nav-icon';
import { StudentPortalApi } from '../core/api.services';
import { AppBadge } from '../core/app-badge';
import { AuthService } from '../core/auth.service';
import { CenterIdentity } from '../core/center-identity';
import { ChatUnread } from '../core/chat-unread';
import { I18n, TPipe } from '../core/i18n';
import { NotificationUnread } from '../core/notification-unread';
import { ThemeService } from '../core/theme';
import { MobileAccount } from '../layout/mobile-account';
import { MobileNav } from '../layout/mobile-nav';
import { CenterIdentityBadge } from './center-identity-badge';

/**
 * Student portal layout: lighter chrome than the teacher app, same i18n/RTL — and it wears the
 * center's identity: the teacher's logo and name in the top bar, and the accent colour painted
 * as `--brand*` tokens on this element so every page inside follows it.
 */
@Component({
  selector: 'app-portal-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TPipe, CenterIdentityBadge, MobileNav, MobileAccount, NavIcon, A11yModule],
  host: { '(document:keydown.escape)': 'closeMenu()', '(window:resize)': 'onResize()' },
  template: `
    <div class="pshell">
      <header class="topbar no-print">
        <a class="logo" routerLink="/portal" [attr.aria-label]="'sportal.home' | t"><app-center-identity /></a>
        <button class="icon-btn portal-menu-toggle" (click)="openMenu()" [attr.aria-label]="'nav.menu' | t" [attr.aria-expanded]="menuOpen()" aria-controls="student-menu"><app-nav-icon name="menu" /></button>
        @if (menuOpen()) { <div class="portal-backdrop" (click)="closeMenu()"></div> }
        <nav #menuPanel id="student-menu" class="portal-nav" [class.open]="menuOpen()" [cdkTrapFocus]="menuOpen()" [attr.role]="menuOpen() ? 'dialog' : 'navigation'" [attr.aria-modal]="menuOpen() ? true : null" [attr.aria-label]="'nav.primary' | t" (click)="onNavClick($event)">
          <div class="menu-heading"><h2>{{ 'nav.menu' | t }}</h2><button #menuClose class="icon-btn" (click)="closeMenu()" [attr.aria-label]="'nav.closeMenu' | t"><app-nav-icon name="close" /></button></div>
          <a routerLink="/portal" [routerLinkActiveOptions]="{ exact: true }" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'sportal.home' | t }}</a>
          <a routerLink="/portal/lessons" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'sportal.myLessons' | t }}</a>
          <a routerLink="/portal/store" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'store.title' | t }} 🛒</a>
          <a routerLink="/portal/assignments" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'sportal.myAssignments' | t }}</a>
          <a routerLink="/portal/exams" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'sportal.myExams' | t }}</a>
          <a routerLink="/portal/grades" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'sportal.myGrades' | t }}</a>
          <a routerLink="/portal/payments" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'sportal.payments' | t }}</a>
        <a routerLink="/portal/ask" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'sportal.askAi' | t }} ✨</a>
          <a routerLink="/portal/rematch" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'rematch.title' | t }} 🎯</a>
          <a routerLink="/portal/arena" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'nav.arena' | t }} 🏟️</a>
          <a routerLink="/portal/messages" routerLinkActive="active" ariaCurrentWhenActive="page">
            {{ 'nav.messages' | t }}
            @if (chatUnread.count() > 0) {
              <span class="nav-dot">{{ chatUnread.count() > 9 ? '9+' : chatUnread.count() }}</span>
            }
          </a>
          <a routerLink="/portal/notifications" routerLinkActive="active" ariaCurrentWhenActive="page">
            {{ 'notif.title' | t }}
            @if (notifUnread.count() > 0) {
              <span class="nav-dot">{{ notifUnread.count() > 9 ? '9+' : notifUnread.count() }}</span>
            }
          </a>
          <!-- Online-only students carry no QR entry pass. -->
          @if (!onlineOnly()) {
            <a routerLink="/portal/my-pass" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'sportal.myPass' | t }}</a>
          }
          <a routerLink="/portal/settings" routerLinkActive="active" ariaCurrentWhenActive="page">{{ 'nav.account' | t }}</a>
        </nav>
        <app-mobile-account />
        <div class="user-area">
          <button class="lang" (click)="i18n.toggle()">{{ i18n.lang() === 'en' ? 'العربية' : 'English' }}</button>
          <button class="lang theme" (click)="theme.toggle()" [attr.aria-label]="'theme.toggle' | t" [title]="'theme.toggle' | t">
            {{ theme.isDark() ? '☀️' : '🌙' }}
          </button>
          <span class="user-name">{{ auth.displayName() }}</span>
          <button class="btn btn-outline" (click)="auth.logout()">{{ 'nav.signout' | t }}</button>
        </div>
      </header>
      <main #content class="content">
        <router-outlet (activate)="resetScroll()" />
      </main>
      <app-mobile-nav [items]="[
        { path: '/portal', label: 'sportal.home', icon: 'home', exact: true },
        { path: '/portal/lessons', label: 'sportal.myLessons', icon: 'book' },
        { path: '/portal/messages', label: 'nav.messages', icon: 'messages', count: chatUnread.count() }
      ]" [hasMenu]="true" [menuOpen]="menuOpen()" [moreActive]="moreActive()" menuControls="student-menu" (openMenu)="openMenu()" />
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .pshell { min-height: 100dvh; }
    .topbar {
      display: flex; align-items: center; gap: 1.2rem;
      background: linear-gradient(180deg, var(--side-bg), var(--side-bg-2));
      border-bottom: 1px solid var(--side-line);
      color: var(--side-ink); padding: 0.7rem 1.4rem;
      flex-wrap: wrap;
    }
    .logo { display: inline-flex; color: var(--side-ink-strong); }
    nav { display: flex; gap: 0.3rem; flex: 1 1 100%; flex-wrap: wrap; order: 3; padding-top: 0.6rem; border-top: 1px solid var(--side-line); }
    .portal-menu-toggle, .menu-heading { display: none; }
    .portal-backdrop { position: fixed; inset: 0; z-index: 70; background: rgb(10 20 35 / 0.45); backdrop-filter: blur(3px); animation: fade-in 180ms ease; }
    nav a { color: var(--side-ink); padding: 0.4rem 0.8rem; border-radius: var(--radius-sm); font-weight: 550; font-size: 0.93rem; }
    nav a:hover { background: var(--side-hover); }
    nav a.active { background: var(--brand-soft); color: var(--brand); font-weight: 650; }
    .nav-dot {
      background: var(--danger); color: var(--on-danger); border-radius: 999px;
      font-size: 0.66rem; font-weight: 700; padding: 0.05rem 0.38rem;
      margin-inline-start: 0.3rem; vertical-align: middle;
    }
    .user-area { display: flex; align-items: center; gap: 0.7rem; margin-inline-start: auto; }
    .user-name { font-weight: 600; color: var(--side-ink-strong); font-size: 0.9rem; }
    .lang { background: var(--side-hover); border: 0; color: var(--side-ink); border-radius: var(--radius-sm); padding: 0.35rem 0.7rem; cursor: pointer; font-weight: 600; }
    .lang:hover { background: var(--side-line); }
    .user-area .btn { color: var(--side-ink); border-color: var(--side-line); padding: 0.3rem 0.8rem; font-size: 0.85rem; }
    .content { padding: 1.5rem clamp(1rem, 4vw, 2.5rem); max-width: 1160px; min-width: 0; width: 100%; margin: 0 auto; }
    @media (max-width: 900px) {
      .topbar > .user-area { display: none; }
      .pshell { height: 100dvh; min-height: 0; display: flex; flex-direction: column; }
      .content { flex: 1; min-height: 0; overflow-y: auto; padding: 1.25rem max(0.9rem, env(safe-area-inset-right)) 1.5rem max(0.9rem, env(safe-area-inset-left)); }
      .topbar { flex: none; padding: max(0.65rem, env(safe-area-inset-top)) max(0.8rem, env(safe-area-inset-right)) 0.5rem max(0.8rem, env(safe-area-inset-left)); gap: 0.6rem; }
      .logo { min-width: 0; flex: 1; }
      .portal-menu-toggle { display: inline-flex; }
      .portal-nav {
        position: fixed; inset-inline: 0; bottom: 0; z-index: 80;
        display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.5rem;
        max-height: calc(100dvh - 1.5rem); overflow-y: auto; overscroll-behavior: contain;
        margin: 0; padding: 1rem max(1rem, env(safe-area-inset-right)) max(1.25rem, env(safe-area-inset-bottom)) max(1rem, env(safe-area-inset-left));
        border: 1px solid var(--line); border-radius: 24px 24px 0 0; background: var(--card); box-shadow: var(--shadow-2);
        visibility: hidden; transform: translateY(105%); pointer-events: none;
        transition: transform 240ms cubic-bezier(0.2, 0.8, 0.2, 1);
      }
      .portal-nav.open { visibility: visible; transform: translateY(0); pointer-events: auto; }
      .menu-heading { display: flex; grid-column: 1 / -1; align-items: center; justify-content: space-between; gap: 1rem; margin-bottom: 0.5rem; }
      .menu-heading h2 { margin: 0; font-size: 1.1rem; }
      .portal-nav a { display: flex; align-items: center; flex-wrap: wrap; gap: 0.25rem; min-height: 56px; padding: 0.75rem; font-size: 0.88rem; background: var(--raised); white-space: normal; overflow-wrap: anywhere; }
      .portal-nav a.active { background: var(--brand-soft); box-shadow: inset 0 0 0 1px var(--brand-ring); }
      .portal-nav .nav-dot { margin-inline-start: auto; }
    }
    @media print { .pshell { height: auto; display: block; } .content { overflow: visible; } }
  `,
})
export class PortalShell {
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);
  protected readonly theme = inject(ThemeService);
  protected readonly chatUnread = inject(ChatUnread);
  protected readonly notifUnread = inject(NotificationUnread);
  private readonly api = inject(StudentPortalApi);
  private readonly identity = inject(CenterIdentity);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly menuClose = viewChild<ElementRef<HTMLButtonElement>>('menuClose');
  private readonly menuPanel = viewChild<ElementRef<HTMLElement>>('menuPanel');
  private readonly content = viewChild<ElementRef<HTMLElement>>('content');
  private readonly currentUrl = toSignal(this.router.events.pipe(filter((event) => event instanceof NavigationEnd), map((event) => event.urlAfterRedirects)), { initialValue: this.router.url });
  protected readonly menuOpen = signal(false);
  protected readonly moreActive = computed(() => !/^\/portal(?:\/(?:lessons|messages)(?:\/.*)?)?$/.test(this.currentUrl().split(/[?#]/)[0]));
  private menuTrigger: HTMLElement | null = null;

  protected openMenu(): void {
    this.menuTrigger = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    this.menuOpen.set(true);
    afterNextRender(() => {
      if (this.menuOpen()) {
        const panel = this.menuPanel()?.nativeElement;
        if (panel) panel.scrollTop = 0;
        this.menuClose()?.nativeElement.focus({ preventScroll: true });
      }
    }, { injector: this.injector });
  }

  protected closeMenu(): void {
    if (!this.menuOpen()) return;
    this.menuOpen.set(false);
    this.menuTrigger?.focus();
  }

  protected onNavClick(event: Event): void {
    if (event.target instanceof Element && event.target.closest('a')) this.closeMenu();
  }

  protected onResize(): void {
    if (window.innerWidth > 900) this.closeMenu();
  }

  protected resetScroll(): void {
    const content = this.content()?.nativeElement;
    if (content) content.scrollTop = 0;
  }

  /** True for online-only students, who have no QR pass to show. */
  protected readonly onlineOnly = signal(false);

  constructor() {
    this.router.events.pipe(filter((event) => event instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => this.closeMenu());
    this.chatUnread.init();
    this.notifUnread.init();
    inject(AppBadge).start();
    this.api.me().subscribe((profile) => this.onlineOnly.set(profile.isOnlineOnly));
    this.identity.refresh();
    effect(() => this.identity.applyTo(this.host.nativeElement, this.identity.tokens()));
  }
}
