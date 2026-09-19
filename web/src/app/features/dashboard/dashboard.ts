import { Component, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { DashboardApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { TeacherDashboard, TeacherStatistics } from '../../core/models';
import { CourseEnrollmentChart, DailyRevenueChart, MonthlyRevenueChart, StatTile } from './charts';

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, DatePipe, TPipe, StatTile, DailyRevenueChart, MonthlyRevenueChart, CourseEnrollmentChart],
  template: `
    <div class="page-head">
      <h1>{{ 'dash.title' | t }}</h1>
      <a class="btn" routerLink="/students/new">{{ 'dash.addStudent' | t }}</a>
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
  styles: `
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 1rem; margin-bottom: 1rem; }
    .charts { display: grid; grid-template-columns: 1fr 1fr; gap: 1rem; margin-bottom: 1rem; }
    .charts .span2 { grid-column: 1 / -1; }
    .charts .card { animation-delay: 0.12s; }
    .subscription-card h3 { margin-bottom: 0.6rem; }
    @media (max-width: 900px) {
      .charts { grid-template-columns: 1fr; }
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
