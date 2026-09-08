import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { StudentPortalApi } from '../core/api.services';
import { ArenaApi } from '../core/arena.api';
import { StudentXp } from '../core/arena.models';
import { I18n, TPipe } from '../core/i18n';
import { StudentDashboard } from '../core/models';

@Component({
  selector: 'app-portal-home',
  imports: [RouterLink, TPipe, DecimalPipe],
  template: `
    @if (data(); as d) {
      <h1>{{ 'sportal.welcome' | t }}, {{ i18n.name(d.studentName, d.studentNameAr) }} 👋</h1>

      @if (d.canPayOnline && d.outstandingBalance > 0) {
        <a class="card pay-cta" routerLink="/portal/pay">
          <div>
            <div class="cta-amount">{{ d.outstandingBalance | number: '1.0-2' }} {{ d.currencyCode }}</div>
            <div class="muted">{{ 'opay.feesDue' | t }}</div>
          </div>
          <span class="btn btn-primary">{{ 'opay.now' | t }}</span>
        </a>
      }

      <div class="stats">
        <a class="card stat" routerLink="/portal/assignments">
          <div class="stat-value" [class.warn]="d.pendingAssignments > 0">{{ d.pendingAssignments }}</div>
          <div class="muted">{{ 'sportal.pendingHW' | t }}</div>
        </a>
        <a class="card stat" routerLink="/portal/exams">
          <div class="stat-value">{{ d.upcomingExams }}</div>
          <div class="muted">{{ 'sportal.upcomingExams' | t }}</div>
        </a>
        <a class="card stat" routerLink="/portal/grades">
          <div class="stat-value">{{ d.averageGradePercent !== null ? d.averageGradePercent + '%' : '—' }}</div>
          <div class="muted">{{ 'sportal.avgGrade' | t }}</div>
        </a>
        <div class="card stat">
          <div class="stat-value">{{ d.attendance.totalSessions > 0 ? d.attendance.attendanceRate + '%' : '—' }}</div>
          <div class="muted">{{ 'sportal.attendanceRate' | t }}</div>
        </div>
        @if (xp(); as x) {
          <a class="card stat arena" routerLink="/portal/arena">
            <div class="stat-value">{{ x.totalXp }} <span class="xp-unit">XP</span></div>
            <div class="muted">🏟️ {{ 'arena.level' | t }} {{ x.level }}@if (x.groupRanks[0]; as r) { · #{{ r.rank }} }</div>
          </a>
        }
        <a class="card stat" routerLink="/portal/lessons">
          <div class="stat-value">{{ d.publishedLessons }}</div>
          <div class="muted">{{ 'sportal.myLessons' | t }}</div>
        </a>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 1rem; margin-top: 1.2rem; }
    a.stat { color: inherit; display: block; }
    a.stat:hover { border-color: var(--brand); }
    .stat-value { font-size: 2rem; font-weight: 750; }
    .stat-value.warn { color: var(--warn); }
    .pay-cta { display: flex; align-items: center; justify-content: space-between; gap: 1rem; margin-top: 1.2rem; color: inherit; border-color: var(--brand); }
    .pay-cta:hover { background: var(--raised); }
    .cta-amount { font-size: 1.6rem; font-weight: 800; }
    .stat.arena { border-color: var(--brand); background: var(--brand-soft); }
    .xp-unit { font-size: 0.9rem; font-weight: 700; color: var(--ink-soft); }
  `,
})
export class PortalHomePage {
  private readonly api = inject(StudentPortalApi);
  protected readonly i18n = inject(I18n);
  protected readonly data = signal<StudentDashboard | null>(null);
  private readonly arenaApi = inject(ArenaApi);
  protected readonly xp = signal<StudentXp | null>(null);

  constructor() {
    this.api.dashboard().subscribe((d) => this.data.set(d));
    this.arenaApi.myXp().subscribe({ next: (x) => this.xp.set(x), error: () => this.xp.set(null) });
  }
}
