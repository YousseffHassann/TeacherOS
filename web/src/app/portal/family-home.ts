import { Component, ElementRef, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { RouterLink, RouterOutlet } from '@angular/router';
import { ParentPortalApi } from '../core/api.services';
import { ArenaApi } from '../core/arena.api';
import { StudentXp } from '../core/arena.models';
import { AppBadge } from '../core/app-badge';
import { AuthService } from '../core/auth.service';
import { CenterIdentity } from '../core/center-identity';
import { ChatUnread } from '../core/chat-unread';
import { GradeLevelPipe } from '../core/grade-levels';
import { I18n, TPipe } from '../core/i18n';
import { GradeEntry, ParentDashboard, StudentAttendanceSummary } from '../core/models';
import { NavIcon } from '../core/nav-icon';
import { NotificationUnread } from '../core/notification-unread';
import { ArenaChildCard } from './arena-child-card';
import { MasteryChildCard } from './mastery-child-card';
import { ChildVoyage } from '../gamification/child-voyage';
import { MobileAccount } from '../layout/mobile-account';
import { MobileNav } from '../layout/mobile-nav';
import { ThemeSwitch } from '../layout/theme-switch';
import { CenterIdentityBadge } from './center-identity-badge';

/** Parent portal: single dashboard with an overview card per child. */
@Component({
  selector: 'app-family-shell',
  imports: [RouterLink, RouterOutlet, TPipe, CenterIdentityBadge, MobileNav, MobileAccount, NavIcon, ThemeSwitch],
  template: `
    <div class="fshell">
      <header class="topbar no-print">
        <a class="logo" routerLink="/family" [attr.aria-label]="'fportal.title' | t"><app-center-identity /></a>
        <span class="title">{{ 'fportal.title' | t }}</span>
        <app-mobile-account />
        <div class="user-area">
          <button class="lang" (click)="i18n.toggle()">{{ i18n.lang() === 'en' ? 'العربية' : 'English' }}</button>
          <app-theme-switch size="sm" [ariaLabel]="'theme.toggle' | t" />
          <span class="user-name">{{ auth.displayName() }}</span>
          <a class="lang bell" routerLink="/family/notifications" [attr.aria-label]="'notif.title' | t" [title]="'notif.title' | t">
            <app-nav-icon name="bell" />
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
  imports: [DatePipe, DecimalPipe, RouterLink, TPipe, GradeLevelPipe, ArenaChildCard, MasteryChildCard, ChildVoyage],
  template: `
    @if (data(); as d) {
      <h1>{{ 'fportal.welcome' | t }}, {{ auth.displayName() || d.parentName }} 👋</h1>

      @if (d.children.length === 0) {
        <div class="card"><p class="muted">{{ 'fportal.noChildren' | t }}</p></div>
      }

      @for (child of d.children; track child.studentId) {
        <article class="card child">
          <app-child-voyage [name]="i18n.name(child.fullName, child.fullNameAr)" [grade]="child.gradeLevel ? (child.gradeLevel | gradeLevel) : null" [xp]="xp()[child.studentId]" />

          <div class="body">
            <!-- What the parent has to act on comes before any figure. -->
            <div class="needs">
              @if (child.outstandingBalance > 0) {
                <div class="need">
                  <span>{{ 'opay.feesDue' | t }} <strong><bdi dir="ltr">{{ child.outstandingBalance | number: '1.0-2' }} EGP</bdi></strong></span>
                  @if (child.canPayOnline) {
                    <a class="btn" [routerLink]="['/family/pay', child.studentId]">{{ 'opay.now' | t }}</a>
                  }
                </div>
              } @else if (child.overduePayments > 0) {
                <div class="need"><span>{{ 'fportal.overduePayments' | t }} <strong>{{ child.overduePayments }}</strong></span></div>
              }
              @if (child.missingAssignments > 0) {
                <div class="need"><span>{{ 'fportal.missingHW' | t }} <strong>{{ child.missingAssignments }}</strong></span></div>
              }
              @if (child.outstandingBalance <= 0 && child.overduePayments === 0 && child.missingAssignments === 0) {
                <p class="all-clear">{{ 'fportal.allClear' | t }}</p>
              }
            </div>

            <div class="columns">
              <div class="col">
                <div class="metrics">
                  <div class="metric">
                    <div class="muted">{{ 'fportal.attendance' | t }}</div>
                    <div class="metric-value">{{ child.attendance.totalSessions > 0 ? child.attendance.attendanceRate + '%' : '—' }}</div>
                    @if (child.attendance.totalSessions > 0) {
                      <div class="muted small">{{ attended(child.attendance) }}</div>
                    }
                  </div>
                  <div class="metric">
                    <div class="muted">{{ 'fportal.avgGrade' | t }}</div>
                    <div class="metric-value">{{ child.averageGradePercent !== null ? child.averageGradePercent + '%' : '—' }}</div>
                  </div>
                </div>

                @if (child.latestGrades.length > 0) {
                  <section>
                    <h3>{{ 'fportal.latestGrades' | t }}</h3>
                    <ul class="grades">
                      @for (grade of child.latestGrades; track grade.sourceId) {
                        <li>
                          <span class="g-title">{{ grade.title }}</span>
                          <strong><bdi dir="ltr">{{ grade.score ?? '—' }} / {{ grade.maxScore }}</bdi></strong>
                          <!-- No bar until it is graded: an empty one would read as zero. -->
                          @if (grade.score !== null) { <span class="g-bar" aria-hidden="true"><span [style.width.%]="percent(grade)"></span></span> }
                          @if (grade.dateUtc) { <span class="muted small">{{ grade.dateUtc | date: 'mediumDate' }}</span> }
                        </li>
                      }
                    </ul>
                  </section>
                }
              </div>

              <div class="col">
                <app-mastery-child-card [studentId]="child.studentId" />
                <app-arena-child-card [xp]="xp()[child.studentId] ?? null" />
              </div>
            </div>

            <a class="btn btn-outline history" [routerLink]="['/family/payments', child.studentId]">{{ 'opay.paymentsTitle' | t }}</a>
          </div>
        </article>
      }
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .child { margin-top: 1rem; padding: 0; overflow: hidden; }
    .body { display: grid; gap: 1.25rem; padding: 1.25rem; }
    .needs { display: grid; gap: 0.5rem; }
    .need { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 0.5rem 1rem; min-height: 52px; padding: 0.4rem 0.9rem; border-radius: var(--radius-sm); background: var(--warn-bg); font-weight: 600; }
    .need strong { margin-inline-start: 0.4rem; color: var(--warn); font-size: 1.2rem; }
    .all-clear { margin: 0; padding: 0.75rem 0.9rem; border-radius: var(--radius-sm); background: var(--ok-bg); color: var(--ok); font-weight: 600; }
    .columns { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 1.25rem; align-items: start; }
    .col { display: grid; gap: 1.25rem; min-width: 0; }
    .metrics { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 1.25rem; }
    .metric-value { font-size: 1.9rem; font-weight: 750; line-height: 1.35; font-variant-numeric: tabular-nums; }
    .small { font-size: 0.82rem; }
    h3 { font-size: 1.02rem; }
    .grades { display: grid; gap: 0.9rem; margin: 0; padding: 0; list-style: none; }
    .grades li { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: 0.25rem 1rem; }
    .g-title { overflow-wrap: anywhere; }
    .g-bar { grid-column: 1 / -1; height: 6px; overflow: hidden; border-radius: 999px; background: var(--raised); }
    .g-bar span { display: block; height: 100%; border-radius: inherit; background: var(--brand); }
    .history { justify-self: start; }
    @media (max-width: 800px) { .columns { grid-template-columns: minmax(0, 1fr); } }
    @media (max-width: 480px) { .body { padding: 1rem; } }
  `,
})
export class FamilyHomePage {
  private readonly api = inject(ParentPortalApi);
  protected readonly i18n = inject(I18n);
  private readonly arena = inject(ArenaApi);
  protected readonly auth = inject(AuthService);
  protected readonly data = signal<ParentDashboard | null>(null);
  /** Arena figures by student: missing while loading, null when they could not be loaded. */
  protected readonly xp = signal<Record<string, StudentXp | null>>({});

  constructor() {
    this.api.dashboard().subscribe((d) => {
      this.data.set(d);
      for (const { studentId } of d.children) {
        const keep = (x: StudentXp | null) => this.xp.update((all) => ({ ...all, [studentId]: x }));
        this.arena.studentXp(studentId).subscribe({ next: keep, error: () => keep(null) });
      }
    });
  }

  /** "Attended 8 of 10 sessions": arriving late still counts, as it does in the rate. */
  protected attended(a: StudentAttendanceSummary): string {
    return this.i18n
      .t('fportal.attended')
      .replace('{n}', String(a.present + a.late))
      .replace('{m}', String(a.totalSessions));
  }

  protected percent(g: GradeEntry): number {
    return g.score === null || g.maxScore <= 0 ? 0 : Math.min(100, (100 * g.score) / g.maxScore);
  }
}
