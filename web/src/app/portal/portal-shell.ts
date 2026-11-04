import { Component, ElementRef, effect, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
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
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TPipe, CenterIdentityBadge, MobileNav, MobileAccount],
  template: `
    <div class="pshell">
      <header class="topbar no-print">
        <a class="logo" routerLink="/portal" [attr.aria-label]="'sportal.home' | t"><app-center-identity /></a>
        <nav>
          <a routerLink="/portal" [routerLinkActiveOptions]="{ exact: true }" routerLinkActive="active">{{ 'sportal.home' | t }}</a>
          <a routerLink="/portal/lessons" routerLinkActive="active">{{ 'sportal.myLessons' | t }}</a>
          <a routerLink="/portal/assignments" routerLinkActive="active">{{ 'sportal.myAssignments' | t }}</a>
          <a routerLink="/portal/exams" routerLinkActive="active">{{ 'sportal.myExams' | t }}</a>
          <a routerLink="/portal/grades" routerLinkActive="active">{{ 'sportal.myGrades' | t }}</a>
          <a routerLink="/portal/payments" routerLinkActive="active">{{ 'sportal.payments' | t }}</a>
        <a routerLink="/portal/ask" routerLinkActive="active">{{ 'sportal.askAi' | t }} ✨</a>
          <a routerLink="/portal/arena" routerLinkActive="active">{{ 'nav.arena' | t }} 🏟️</a>
          <a routerLink="/portal/messages" routerLinkActive="active">
            {{ 'nav.messages' | t }}
            @if (chatUnread.count() > 0) {
              <span class="nav-dot">{{ chatUnread.count() > 9 ? '9+' : chatUnread.count() }}</span>
            }
          </a>
          <a routerLink="/portal/notifications" routerLinkActive="active">
            {{ 'notif.title' | t }}
            @if (notifUnread.count() > 0) {
              <span class="nav-dot">{{ notifUnread.count() > 9 ? '9+' : notifUnread.count() }}</span>
            }
          </a>
          <!-- Online-only students carry no QR entry pass. -->
          @if (!onlineOnly()) {
            <a routerLink="/portal/my-pass" routerLinkActive="active">{{ 'sportal.myPass' | t }}</a>
          }
          <a routerLink="/portal/settings" routerLinkActive="active">{{ 'nav.account' | t }}</a>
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
      <main class="content">
        <router-outlet />
      </main>
      <app-mobile-nav [items]="[
        { path: '/portal', label: 'sportal.home', icon: 'home', exact: true },
        { path: '/portal/lessons', label: 'sportal.myLessons', icon: 'book' },
        { path: '/portal/messages', label: 'nav.messages', icon: 'messages', count: chatUnread.count() },
        { path: '/portal/settings', label: 'nav.account', icon: 'settings' }
      ]" />
    </div>
  `,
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
    nav { display: flex; gap: 0.3rem; flex: 1; flex-wrap: wrap; }
    nav a { color: var(--side-ink); padding: 0.4rem 0.8rem; border-radius: var(--radius-sm); font-weight: 550; font-size: 0.93rem; }
    nav a:hover { background: var(--side-hover); }
    nav a.active { background: var(--brand-soft); color: var(--brand); font-weight: 650; }
    .nav-dot {
      background: var(--danger); color: var(--on-danger); border-radius: 999px;
      font-size: 0.66rem; font-weight: 700; padding: 0.05rem 0.38rem;
      margin-inline-start: 0.3rem; vertical-align: middle;
    }
    .user-area { display: flex; align-items: center; gap: 0.7rem; }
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
      .user-area { gap: 0.35rem; flex-wrap: wrap; justify-content: flex-end; }
      .user-area { flex-shrink: 0; }
      @media (max-width: 480px) { .user-area { flex-basis: 100%; } }
      /* One swipeable row of links instead of a tall wrapped block. */
      nav {
        flex-wrap: nowrap; overflow-x: auto; -webkit-overflow-scrolling: touch;
        order: 3; flex-basis: 100%; padding-bottom: 0.2rem;
      }
      nav a { white-space: nowrap; padding: 0.55rem 0.85rem; }
      .user-area { margin-inline-start: auto; }
      .user-name { display: none; }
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

  /** True for online-only students, who have no QR pass to show. */
  protected readonly onlineOnly = signal(false);

  constructor() {
    this.chatUnread.init();
    this.notifUnread.init();
    inject(AppBadge).start();
    this.api.me().subscribe((profile) => this.onlineOnly.set(profile.isOnlineOnly));
    this.identity.refresh();
    effect(() => this.identity.applyTo(this.host.nativeElement, this.identity.tokens()));
  }
}
