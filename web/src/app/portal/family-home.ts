import { ResponsiveTable } from '../core/responsive-table';
import { Component, ElementRef, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { RouterLink, RouterOutlet } from '@angular/router';
import { ParentPortalApi } from '../core/api.services';
import { AppBadge } from '../core/app-badge';
import { AuthService } from '../core/auth.service';
import { CenterIdentity } from '../core/center-identity';
import { ChatUnread } from '../core/chat-unread';
import { GradeLevelPipe } from '../core/grade-levels';
import { I18n, TPipe } from '../core/i18n';
import { ParentDashboard } from '../core/models';
import { NotificationUnread } from '../core/notification-unread';
import { ArenaChildCard } from './arena-child-card';
import { MasteryChildCard } from './mastery-child-card';
import { ThemeService } from '../core/theme';
import { MobileAccount } from '../layout/mobile-account';
import { MobileNav } from '../layout/mobile-nav';
import { CenterIdentityBadge } from './center-identity-badge';

/** Parent portal: single dashboard with an overview card per child. */
@Component({
  selector: 'app-family-shell',
  imports: [RouterLink, RouterOutlet, TPipe, CenterIdentityBadge, MobileNav, MobileAccount],
  template: `
    <div class="fshell">
      <header class="topbar no-print">
        <a class="logo" routerLink="/family" [attr.aria-label]="'fportal.title' | t"><app-center-identity /></a>
        <span class="title">{{ 'fportal.title' | t }}</span>
        <app-mobile-account />
        <div class="user-area">
          <button class="lang" (click)="i18n.toggle()">{{ i18n.lang() === 'en' ? 'العربية' : 'English' }}</button>
          <button class="lang" (click)="theme.toggle()" [attr.aria-label]="'theme.toggle' | t" [title]="'theme.toggle' | t">
            {{ theme.isDark() ? '☀️' : '🌙' }}
          </button>
          <span class="user-name">{{ auth.displayName() }}</span>
          <a class="lang bell" routerLink="/family/notifications" [attr.aria-label]="'notif.title' | t" [title]="'notif.title' | t">
            🔔
            @if (notifUnread.count() > 0) {
              <span class="bell-dot">{{ notifUnread.count() > 9 ? '9+' : notifUnread.count() }}</span>
            }
          </a>
          <a class="lang" routerLink="/family/messages">
            {{ 'nav.messages' | t }}
            @if (chatUnread.count() > 0) {
              <span class="nav-dot">{{ chatUnread.count() > 9 ? '9+' : chatUnread.count() }}</span>
            }
          </a>
          <a class="lang" routerLink="/family/settings">{{ 'nav.account' | t }}</a>
          <button class="btn btn-outline" (click)="auth.logout()">{{ 'nav.signout' | t }}</button>
        </div>
      </header>
      <main class="content"><router-outlet /></main>
      <app-mobile-nav [items]="[
        { path: '/family', label: 'fportal.title', icon: 'home', exact: true },
        { path: '/family/messages', label: 'nav.messages', icon: 'messages', count: chatUnread.count() },
        { path: '/family/notifications', label: 'notif.title', icon: 'bell', count: notifUnread.count() },
        { path: '/family/settings', label: 'nav.account', icon: 'settings' }
      ]" />
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .topbar {
      display: flex; align-items: center; gap: 1.2rem;
      background: linear-gradient(180deg, var(--side-bg), var(--side-bg-2));
      border-bottom: 1px solid var(--side-line);
      color: var(--side-ink); padding: 0.7rem 1.4rem; flex-wrap: wrap;
    }
    .logo { display: inline-flex; color: var(--side-ink-strong); }
    .title { flex: 1; font-weight: 600; }
    .user-area { display: flex; align-items: center; gap: 0.7rem; }
    .user-name { font-weight: 600; color: var(--side-ink-strong); font-size: 0.9rem; }
    .lang { background: var(--side-hover); border: 0; color: var(--side-ink); border-radius: var(--radius-sm); padding: 0.35rem 0.7rem; cursor: pointer; font-weight: 600; }
    .lang:hover { background: var(--side-line); }
    .nav-dot {
      background: var(--danger); color: var(--on-danger); border-radius: 999px;
      font-size: 0.66rem; font-weight: 700; padding: 0.05rem 0.38rem;
      margin-inline-start: 0.25rem; vertical-align: middle;
    }
    .bell { position: relative; display: inline-flex; align-items: center; }
    .bell-dot {
      position: absolute; top: -6px; inset-inline-end: -6px;
      background: var(--danger); color: var(--on-danger); border-radius: 999px;
      font-size: 0.62rem; font-weight: 700; line-height: 1.25; padding: 0.05rem 0.35rem;
    }
    .user-area .btn { color: var(--side-ink); border-color: var(--side-line); padding: 0.3rem 0.8rem; font-size: 0.85rem; }
    .content { padding: 1.5rem clamp(1rem, 4vw, 2.5rem); max-width: 1160px; min-width: 0; width: 100%; margin: 0 auto; }
    @media (max-width: 900px) {
      .topbar > .user-area { display: none; }
      .fshell { height: 100dvh; display: flex; flex-direction: column; }
      .content { flex: 1; min-height: 0; overflow-y: auto; padding: 1.25rem max(0.9rem, env(safe-area-inset-right)) 1.5rem max(0.9rem, env(safe-area-inset-left)); }
      .topbar { flex: none; padding: max(0.65rem, env(safe-area-inset-top)) max(0.8rem, env(safe-area-inset-right)) 0.65rem max(0.8rem, env(safe-area-inset-left)); gap: 0.6rem; }
      .logo { flex: 1; min-width: 0; }
      .user-area { gap: 0.35rem; }
      @media (max-width: 480px) { .user-area { flex-basis: 100%; justify-content: flex-end; } }
      .title, .user-name { display: none; }
      .user-area { margin-inline-start: auto; flex-wrap: wrap; }
    }
    @media print { .fshell { height: auto; display: block; } .content { overflow: visible; } }
  `,
})
export class FamilyShell {
  private readonly identity = inject(CenterIdentity);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);
  protected readonly theme = inject(ThemeService);
  protected readonly chatUnread = inject(ChatUnread);
  protected readonly notifUnread = inject(NotificationUnread);

  constructor() {
    this.identity.refresh();
    effect(() => this.identity.applyTo(this.host.nativeElement, this.identity.tokens()));
    this.chatUnread.init();
    this.notifUnread.init();
    inject(AppBadge).start();
  }
}

@Component({
  selector: 'app-family-home',
  imports: [ResponsiveTable, DatePipe, DecimalPipe, RouterLink, TPipe, GradeLevelPipe, ArenaChildCard, MasteryChildCard],
  template: `
    @if (data(); as d) {
      <h1>{{ 'fportal.welcome' | t }}, {{ d.parentName }} 👋</h1>

      @if (d.children.length === 0) {
        <div class="card"><p class="muted">{{ 'fportal.noChildren' | t }}</p></div>
      }

      @for (child of d.children; track child.studentId) {
        <div class="card child">
          <div class="child-head">
            <h2>{{ i18n.name(child.fullName, child.fullNameAr) }}</h2>
            @if (child.gradeLevel) { <span class="muted">{{ child.gradeLevel | gradeLevel }}</span> }
          </div>

          <div class="metrics">
            <div class="metric">
              <div class="metric-value">
                {{ child.attendance.totalSessions > 0 ? child.attendance.attendanceRate + '%' : '—' }}
              </div>
              <div class="muted small">
                {{ 'fportal.attendance' | t }}
                ({{ child.attendance.totalSessions }} {{ 'fportal.sessions' | t }})
              </div>
            </div>
            <div class="metric">
              <div class="metric-value" [class.warn]="child.missingAssignments > 0">{{ child.missingAssignments }}</div>
              <div class="muted small">{{ 'fportal.missingHW' | t }}</div>
            </div>
            <div class="metric">
              <div class="metric-value">
                {{ child.averageGradePercent !== null ? child.averageGradePercent + '%' : '—' }}
              </div>
              <div class="muted small">{{ 'fportal.avgGrade' | t }}</div>
            </div>
            <div class="metric">
              <div class="metric-value">{{ child.overduePayments }}</div>
              <div class="muted small">{{ 'fportal.overduePayments' | t }}</div>
            </div>
          </div>

          <app-mastery-child-card [studentId]="child.studentId" />
          <app-arena-child-card [studentId]="child.studentId" />

          <div class="pay-links">
            @if (child.canPayOnline && child.outstandingBalance > 0) {
              <a class="btn btn-primary" [routerLink]="['/family/pay', child.studentId]">
                {{ 'opay.now' | t }} · {{ child.outstandingBalance | number: '1.0-2' }} EGP
              </a>
            }
            <a class="btn btn-outline" [routerLink]="['/family/payments', child.studentId]">
              {{ 'opay.paymentsTitle' | t }}
            </a>
          </div>

          @if (child.latestGrades.length > 0) {
            <h3 class="grades-title">{{ 'fportal.latestGrades' | t }}</h3>
            <table appResponsiveTable class="table">
              <tbody>
                @for (grade of child.latestGrades; track grade.sourceId) {
                  <tr>
                    <td>{{ grade.title }}</td>
                    <td>{{ grade.dateUtc ? (grade.dateUtc | date: 'mediumDate') : '—' }}</td>
                    <td><strong>{{ grade.score }}</strong> / {{ grade.maxScore }}</td>
                  </tr>
                }
              </tbody>
            </table>
          }
        </div>
      }
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .child { margin-top: 1rem; }
    .child-head { display: flex; align-items: baseline; gap: 0.7rem; }
    .child-head h2 { margin: 0; }
    .metrics { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 140px), 1fr)); gap: 0.8rem; margin-top: 0.9rem; }
    .metric { background: var(--raised); border: 1px solid var(--line); border-radius: var(--radius-sm); padding: 0.7rem 0.9rem; }
    .metric-value { font-size: 1.5rem; font-weight: 750; }
    .metric-value.warn { color: var(--warn); }
    .small { font-size: 0.8rem; }
    .grades-title { margin-top: 1rem; font-size: 0.95rem; }
    .pay-links { display: flex; gap: 0.6rem; flex-wrap: wrap; margin-top: 1rem; }
  `,
})
export class FamilyHomePage {
  private readonly api = inject(ParentPortalApi);
  protected readonly i18n = inject(I18n);
  protected readonly data = signal<ParentDashboard | null>(null);

  constructor() {
    this.api.dashboard().subscribe((d) => this.data.set(d));
  }
}
