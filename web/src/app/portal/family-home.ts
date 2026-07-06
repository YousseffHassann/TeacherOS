import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterOutlet } from '@angular/router';
import { ParentPortalApi } from '../core/api.services';
import { AuthService } from '../core/auth.service';
import { I18n, TPipe } from '../core/i18n';
import { ParentDashboard } from '../core/models';
import { NotificationBell } from '../core/notification-bell';

/** Parent portal: single dashboard with an overview card per child. */
@Component({
  selector: 'app-family-shell',
  imports: [RouterOutlet, TPipe, NotificationBell],
  template: `
    <div class="fshell">
      <header class="topbar no-print">
        <div class="logo">Teacher<span>OS</span></div>
        <span class="title">{{ 'fportal.title' | t }}</span>
        <div class="user-area">
          <app-notification-bell />
          <button class="lang" (click)="i18n.toggle()">{{ i18n.lang() === 'en' ? 'العربية' : 'English' }}</button>
          <span class="user-name">{{ auth.user()?.fullName }}</span>
          <button class="btn btn-outline" (click)="auth.logout()">{{ 'nav.signout' | t }}</button>
        </div>
      </header>
      <main class="content"><router-outlet /></main>
    </div>
  `,
  styles: `
    .topbar {
      display: flex; align-items: center; gap: 1.2rem;
      background: #101a30; color: #cbd5e8; padding: 0.7rem 1.4rem; flex-wrap: wrap;
    }
    .logo { font-size: 1.15rem; font-weight: 800; color: #fff; }
    .logo span { color: #7ea4f5; }
    .title { flex: 1; font-weight: 600; }
    .user-area { display: flex; align-items: center; gap: 0.7rem; }
    .user-name { font-weight: 600; color: #fff; font-size: 0.9rem; }
    .lang { background: rgba(255,255,255,0.08); border: 0; color: #cbd5e8; border-radius: 8px; padding: 0.35rem 0.7rem; cursor: pointer; font-weight: 600; }
    .user-area .btn { color: #cbd5e8; border-color: #44526f; padding: 0.3rem 0.8rem; font-size: 0.85rem; }
    .content { padding: 1.5rem clamp(1rem, 4vw, 2.5rem); max-width: 950px; margin: 0 auto; }
  `,
})
export class FamilyShell {
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);
}

@Component({
  selector: 'app-family-home',
  imports: [DatePipe, TPipe],
  template: `
    @if (data(); as d) {
      <h1>{{ 'fportal.welcome' | t }}, {{ d.parentName }} 👋</h1>

      @if (d.children.length === 0) {
        <div class="card"><p class="muted">{{ 'fportal.noChildren' | t }}</p></div>
      }

      @for (child of d.children; track child.studentId) {
        <div class="card child">
          <div class="child-head">
            <h2>{{ child.fullName }}</h2>
            @if (child.gradeLevel) { <span class="muted">{{ child.gradeLevel }}</span> }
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

          @if (child.latestGrades.length > 0) {
            <h3 class="grades-title">{{ 'fportal.latestGrades' | t }}</h3>
            <table class="table">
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
  styles: `
    .child { margin-top: 1rem; }
    .child-head { display: flex; align-items: baseline; gap: 0.7rem; }
    .child-head h2 { margin: 0; }
    .metrics { display: grid; grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); gap: 0.8rem; margin-top: 0.9rem; }
    .metric { background: var(--bg); border-radius: 8px; padding: 0.7rem 0.9rem; }
    .metric-value { font-size: 1.5rem; font-weight: 750; }
    .metric-value.warn { color: var(--warn); }
    .small { font-size: 0.8rem; }
    .grades-title { margin-top: 1rem; font-size: 0.95rem; }
  `,
})
export class FamilyHomePage {
  private readonly api = inject(ParentPortalApi);
  protected readonly data = signal<ParentDashboard | null>(null);

  constructor() {
    this.api.dashboard().subscribe((d) => this.data.set(d));
  }
}
