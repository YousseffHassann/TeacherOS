import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { DashboardApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { TeacherDashboard } from '../../core/models';

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, DatePipe, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'dash.title' | t }}</h1>
      <a class="btn" routerLink="/students/new">{{ 'dash.addStudent' | t }}</a>
    </div>

    @if (data(); as d) {
      <div class="stats">
        <div class="card stat">
          <div class="stat-value">{{ d.totalStudents }}</div>
          <div class="muted">{{ 'dash.totalStudents' | t }}</div>
        </div>
        <div class="card stat">
          <div class="stat-value">{{ d.activeStudents }}</div>
          <div class="muted">{{ 'dash.activeStudents' | t }}</div>
        </div>
        <div class="card stat">
          <div class="stat-value">{{ d.overduePaymentsCount }}</div>
          <div class="muted">{{ 'dash.overduePayments' | t }}</div>
        </div>
        <div class="card stat">
          <div class="stat-value">{{ d.missingHomeworkCount }}</div>
          <div class="muted">{{ 'dash.missingHomework' | t }}</div>
        </div>
      </div>

      <div class="card license-card">
        <h3>{{ 'dash.license' | t }}</h3>
        @if (d.license.isValid) {
          <p>
            <span class="badge badge-ok">{{ 'dash.licenseActive' | t }}</span>
            {{ 'dash.licensedTo' | t }} <strong>{{ d.license.customer }}</strong>
            {{ 'dash.until' | t }} {{ d.license.expiresAtUtc | date: 'mediumDate' }}
            <span class="muted">({{ d.license.daysRemaining }} {{ 'dash.daysRemaining' | t }})</span>
          </p>
        } @else {
          <p><span class="badge badge-danger">{{ 'dash.licenseInvalid' | t }}</span> {{ d.license.failureReason }}</p>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 1rem; margin-bottom: 1rem; }
    .stat-value { font-size: 2rem; font-weight: 750; }
    .license-card h3 { margin-bottom: 0.6rem; }
  `,
})
export class DashboardPage {
  private readonly api = inject(DashboardApi);
  protected readonly data = signal<TeacherDashboard | null>(null);

  constructor() {
    this.api.teacher().subscribe((dashboard) => this.data.set(dashboard));
  }
}
