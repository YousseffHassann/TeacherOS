import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { DashboardApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { TeacherDashboard, TeacherStatistics } from '../../core/models';
import { CourseEnrollmentChart, DailyRevenueChart, MonthlyRevenueChart, StatTile } from './charts';
import { NavIcon } from '../../core/nav-icon';

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, DatePipe, TPipe, StatTile, DailyRevenueChart, MonthlyRevenueChart, CourseEnrollmentChart, NavIcon],
  template: `
    <div class="page-head dashboard-head">
      <div><h1>{{ 'dash.title' | t }}</h1><p class="page-intro">{{ 'dash.intro' | t }}</p></div>
      <a class="btn" routerLink="/students/new">{{ 'dash.addStudent' | t }}</a>
    </div>

    <div class="quick-actions">
      <a routerLink="/checkin"><span class="quick-icon"><app-nav-icon name="students" /></span>{{ 'nav.checkin' | t }}<span class="quick-arrow" aria-hidden="true">↗</span></a>
      <a routerLink="/lessons/new"><span class="quick-icon"><app-nav-icon name="book" /></span>{{ 'lessons.add' | t }}<span class="quick-arrow" aria-hidden="true">↗</span></a>
      <a routerLink="/messages"><span class="quick-icon"><app-nav-icon name="messages" /></span>{{ 'nav.messages' | t }}<span class="quick-arrow" aria-hidden="true">↗</span></a>
    </div>

    <div class="stats">
      @if (stats(); as s) {
        <!-- Assistant accounts get no revenue: the server sends the flag with zeroed figures,
             so the tiles and both revenue charts simply do not render for them. -->
        @if (s.revenueVisible) {
          <app-stat-tile label="dash.revenueToday" [value]="s.revenueToday" format="money"
                         [delta]="todayDelta()" deltaLabel="dash.vsYesterday" [index]="0" />
          <app-stat-tile label="dash.revenueMonth" [value]="s.revenueThisMonth" format="money"
                         [delta]="monthDelta()" deltaLabel="dash.vsLastMonth"
                         [spark]="monthlyTotals()" [index]="1" />
        }
        <app-stat-tile label="dash.newStudents30d" [value]="s.newStudents30d" [index]="2" />
        <app-stat-tile label="dash.attendanceRate" [value]="s.attendanceRate30d" format="percent"
                       [meter]="s.attendanceRate30d" [index]="3" />
      }
      @if (data(); as d) {
        <app-stat-tile label="dash.totalStudents" [value]="d.totalStudents" [index]="4" />
        <app-stat-tile label="dash.activeStudents" [value]="d.activeStudents" [index]="5" />
        <app-stat-tile label="dash.overduePayments" [value]="d.overduePaymentsCount" [index]="6" />
        <app-stat-tile label="dash.missingHomework" [value]="d.missingHomeworkCount" [index]="7" />
      }
    </div>

    @if (stats(); as s) {
      <div class="charts">
        @if (s.revenueVisible) {
          <div class="card span2">
            <app-daily-revenue-chart [data]="s.dailyRevenue" />
          </div>
          <div class="card">
            <app-monthly-revenue-chart [data]="s.monthlyRevenue" />
          </div>
        }
        <div class="card" [class.span2]="!s.revenueVisible">
          <app-course-enrollment-chart [data]="s.studentsPerCourse" />
        </div>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }

    @if (data()?.subscription; as sub) {
      <div class="card subscription-card">
        <h3>{{ 'dash.subscription' | t }}</h3>
        @if (sub.state === 'Active') {
          <p>
            <span class="badge badge-ok">{{ 'billing.stateActive' | t }}</span>
            {{ 'billing.paidUntil' | t }} <strong>{{ sub.paidUntilUtc | date: 'mediumDate' }}</strong>
            <span class="muted">({{ sub.daysRemaining }} {{ 'dash.daysRemaining' | t }})</span>
            <a routerLink="/billing">{{ 'billing.manage' | t }}</a>
          </p>
        } @else {
          <p>
            <span class="badge badge-danger">{{ 'billing.state' + sub.state | t }}</span>
            {{ 'billing.expiredBanner' | t }}
            <a routerLink="/billing">{{ 'billing.renewNow' | t }}</a>
          </p>
        }
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .dashboard-head { padding: clamp(1rem, 3vw, 2rem); border: 1px solid var(--line); border-radius: var(--radius); background: radial-gradient(ellipse at top right, var(--brand-soft), transparent 70%), var(--card); margin-bottom: 1rem; }
    .dashboard-head h1 { color: var(--ink); }
    .dashboard-head { box-shadow: var(--surface-highlight), var(--shadow-1); }
    .dashboard-head .btn { box-shadow: inset 0 1px 0 rgb(255 255 255 / 0.2), 0 4px 10px var(--brand-soft); }
    .quick-actions { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 0.75rem; margin-bottom: 1.5rem; }
    .quick-actions a { display: flex; align-items: center; gap: 0.65rem; min-width: 0; padding: 0.8rem 1rem; border: 1px solid var(--line); border-radius: var(--radius-sm); background: var(--card); color: var(--ink); font-size: 0.9rem; font-weight: 600; }
    .quick-actions a:hover { border-color: var(--brand); color: var(--brand); }
    .quick-actions a { background: linear-gradient(155deg, var(--card), var(--raised)); box-shadow: var(--surface-highlight), var(--shadow-1); transition: transform 160ms ease, box-shadow 160ms ease, border-color 160ms ease; }
    .quick-actions a:active { box-shadow: inset 0 2px 5px color-mix(in srgb, var(--surface-shade) 25%, transparent); }
    @media (hover: hover) and (prefers-reduced-motion: no-preference) {
      .quick-actions a:hover { transform: translateY(-2px); box-shadow: var(--surface-highlight), var(--shadow-2); }
    }
    .quick-icon { display: grid; place-items: center; padding: 0.45rem; border-radius: 10px; background: var(--brand-soft); color: var(--brand); }
    .quick-arrow { margin-inline-start: auto; color: var(--ink-soft); }
    .stats { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 1rem; margin-bottom: 1.5rem; }
    .charts { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 1rem; margin-bottom: 1rem; }
    .charts .span2 { grid-column: 1 / -1; }
    .charts .card { animation-delay: 0.12s; }
    .page-intro { margin: 0; color: var(--ink-soft); }
    .subscription-card { border-inline-start: 3px solid var(--brand); }
    .subscription-card { box-shadow: var(--surface-highlight), var(--shadow-1); }
    .subscription-card h3 { margin-bottom: 0.6rem; }
    @media (max-width: 900px) {
      .charts { grid-template-columns: 1fr; }
      .stats { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.75rem; }
    }
    @media (min-width: 901px) and (max-width: 1200px) {
      .stats { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    }
    @media (max-width: 600px) {
      .quick-actions { gap: 0.5rem; }
      .quick-actions a { flex-direction: column; padding: 0.75rem 0.3rem; gap: 0.4rem; text-align: center; font-size: 0.75rem; }
      .quick-arrow { display: none; }
    }
  `,
})
export class DashboardPage {
  private readonly api = inject(DashboardApi);
  protected readonly data = signal<TeacherDashboard | null>(null);
  protected readonly stats = signal<TeacherStatistics | null>(null);

  constructor() {
    this.api.teacher().subscribe((dashboard) => this.data.set(dashboard));
    this.api.teacherStatistics().subscribe((statistics) => this.stats.set(statistics));
  }

  /** Percent change vs the previous period; null when the base is zero (no honest comparison). */
  private static delta(current: number, base: number): number | null {
    return base > 0 ? ((current - base) / base) * 100 : null;
  }

  protected readonly todayDelta = computed(() => {
    const s = this.stats();
    return s ? DashboardPage.delta(s.revenueToday, s.revenueYesterday) : null;
  });

  protected readonly monthDelta = computed(() => {
    const s = this.stats();
    return s ? DashboardPage.delta(s.revenueThisMonth, s.revenueLastMonth) : null;
  });

  protected readonly monthlyTotals = computed(() => {
    const s = this.stats();
    return s ? s.monthlyRevenue.map((m) => m.cash + m.online) : null;
  });
}
