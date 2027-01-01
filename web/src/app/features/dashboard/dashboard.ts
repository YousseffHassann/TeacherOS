import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { DashboardApi } from '../../core/api.services';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';
import { TeacherDashboard, TeacherStatistics } from '../../core/models';
import { CourseEnrollmentChart, DailyRevenueChart, MonthlyRevenueChart, StatTile } from './charts';
import { NavIcon } from '../../core/nav-icon';
import { CourseSky } from '../../gamification/course-sky';

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, DatePipe, TPipe, StatTile, DailyRevenueChart, MonthlyRevenueChart, CourseEnrollmentChart, NavIcon, CourseSky],
  template: `
    <app-course-sky [name]="auth.displayName()" [courses]="stats()?.studentsPerCourse ?? null" />

    <div class="work">
      <section class="card attention" aria-labelledby="attention-title">
        <h2 id="attention-title">{{ 'dash.attention' | t }}</h2>
        @if (data(); as d) {
          @if (d.overduePaymentsCount > 0) {
            <a routerLink="/payments"><strong>{{ count(d.overduePaymentsCount) }}</strong>{{ 'dash.overdueStudents' | t }}</a>
          }
          @if (d.missingHomeworkCount > 0) {
            <a routerLink="/assignments"><strong>{{ count(d.missingHomeworkCount) }}</strong>{{ 'dash.missingSubmissions' | t }}</a>
          }
          @if (d.overduePaymentsCount === 0 && d.missingHomeworkCount === 0) {
            <p class="all-clear">{{ 'dash.allClear' | t }}</p>
          }
        } @else {
          <p class="muted">{{ 'common.loading' | t }}</p>
        }
      </section>
      <nav class="quick-actions" [attr.aria-label]="'dash.quickActions' | t">
        @if (auth.hasRole('Teacher','CenterAdmin','PlatformAdmin')) {
          <a routerLink="/arena/challenges"><span class="quick-icon" aria-hidden="true">✦</span>{{i18n.lang()==='ar'?'مركز التحديات':'Challenge center'}}</a>
        }
        <a routerLink="/checkin"><span class="quick-icon"><app-nav-icon name="students" /></span>{{ 'nav.checkin' | t }}</a>
        <a routerLink="/lessons/new"><span class="quick-icon"><app-nav-icon name="book" /></span>{{ 'lessons.add' | t }}</a>
        <a routerLink="/messages"><span class="quick-icon"><app-nav-icon name="messages" /></span>{{ 'nav.messages' | t }}</a>
      </nav>
    </div>

    <div class="stats" [class.no-revenue]="stats()?.revenueVisible === false">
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
    .work { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 1rem; margin-bottom: 1rem; }
    .attention { display: flex; flex-direction: column; gap: 0.5rem; }
    .attention h2 { font-size: 1.02rem; margin: 0; }
    .attention a { display: flex; align-items: center; gap: 0.75rem; min-height: 48px; padding: 0.35rem 0.9rem; border-radius: var(--radius-sm); background: var(--warn-bg); color: var(--ink); font-weight: 600; }
    .attention a:hover { box-shadow: inset 0 0 0 1px var(--warn); }
    .attention a strong { min-width: 2ch; color: var(--warn); font-size: 1.35rem; line-height: 1.3; }
    .attention p { margin: 0; }
    .all-clear { padding: 0.75rem 0.9rem; border-radius: var(--radius-sm); background: var(--ok-bg); color: var(--ok); font-weight: 600; }
    .quick-actions { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 0.75rem; }
    .quick-actions:has(a:nth-child(4)) { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .quick-actions a { display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 0.6rem; min-width: 0; min-height: 92px; padding: 0.8rem 0.5rem; border: 1px solid var(--line); border-radius: var(--radius); background: var(--card); box-shadow: var(--shadow-1); color: var(--ink); font-size: 0.9rem; font-weight: 600; text-align: center; }
    .quick-actions a:hover { border-color: var(--brand); color: var(--brand); }
    .quick-icon { display: grid; place-items: center; padding: 0.55rem; border-radius: 50%; background: var(--brand-soft); color: var(--brand); }
    .stats { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 1rem; margin-bottom: 1rem; }
    .stats.no-revenue { grid-template-columns: repeat(4, minmax(0, 1fr)); }
    .charts { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 1rem; margin-bottom: 1rem; }
    .charts .span2 { grid-column: 1 / -1; }
    .charts .card { animation-delay: 0.12s; }
    .subscription-card { border-inline-start: 3px solid var(--brand); }
    .subscription-card { box-shadow: var(--surface-highlight), var(--shadow-1); }
    .subscription-card h3 { margin-bottom: 0.6rem; }
    .subscription-card p { display: flex; flex-wrap: wrap; align-items: baseline; gap: 0.25rem 0.5rem; margin: 0; }
    @media (max-width: 900px) {
      .charts { grid-template-columns: 1fr; }
      .work { grid-template-columns: 1fr; }
      .stats, .stats.no-revenue { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0.75rem; }
    }
    @media (min-width: 901px) and (max-width: 1200px) {
      .stats.no-revenue { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    }
    @media (max-width: 600px) {
      .quick-actions { gap: 0.5rem; }
      .quick-actions a { font-size: 0.8rem; }
    }
  `,
})
export class DashboardPage {
  private readonly api = inject(DashboardApi);
  protected readonly i18n = inject(I18n);
  protected readonly auth = inject(AuthService);
  protected readonly data = signal<TeacherDashboard | null>(null);
  protected readonly stats = signal<TeacherStatistics | null>(null);

  constructor() {
    this.api.teacher().subscribe((dashboard) => this.data.set(dashboard));
    this.api.teacherStatistics().subscribe((statistics) => this.stats.set(statistics));
  }

  protected count(n: number): string {
    return new Intl.NumberFormat(this.i18n.lang() === 'ar' ? 'ar-EG' : 'en-EG').format(n);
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
