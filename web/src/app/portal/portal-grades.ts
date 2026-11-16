import { ResponsiveTable } from '../core/responsive-table';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { StudentPortalApi } from '../core/api.services';
import { TPipe } from '../core/i18n';
import { StudentGradeSummary } from '../core/models';

@Component({
  selector: 'app-portal-grades',
  imports: [ResponsiveTable, DatePipe, TPipe],
  template: `
    <h1>{{ 'sportal.myGrades' | t }}</h1>

    @if (summary(); as s) {
      <div class="card avg-card">
        <div class="avg">{{ s.averagePercent !== null ? s.averagePercent + '%' : '—' }}</div>
        <div class="muted">{{ 'sportal.avgGrade' | t }}</div>
      </div>

      <div class="card">
        @if (s.entries.length === 0) {
          <p class="muted">{{ 'sportal.noGrades' | t }}</p>
        } @else {
          <table appResponsiveTable class="table">
            <thead>
              <tr>
                <th>{{ 'courses.titleField' | t }}</th>
                <th>{{ 'sportal.date' | t }}</th>
                <th>{{ 'sportal.viewScore' | t }}</th>
              </tr>
            </thead>
            <tbody>
              @for (entry of s.entries; track entry.sourceId) {
                <tr>
                  <td>
                    <span class="type-badge">{{ entry.sourceType === 'Exam' ? ('nav.exams' | t) : ('nav.assignments' | t) }}</span>
                    {{ entry.title }}
                  </td>
                  <td>{{ entry.dateUtc ? (entry.dateUtc | date: 'mediumDate') : '—' }}</td>
                  <td><strong>{{ entry.score }}</strong> / {{ entry.maxScore }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .avg-card { max-width: 220px; text-align: center; margin: 1rem 0; }
    .avg { font-size: 2.4rem; font-weight: 800; color: var(--brand); }
    .type-badge {
      display: inline-block; background: var(--brand-soft); color: var(--brand);
      border-radius: 6px; padding: 0.05rem 0.5rem; font-size: 0.75rem; font-weight: 700;
      margin-inline-end: 0.4rem;
    }
  `,
})
export class PortalGradesPage {
  private readonly api = inject(StudentPortalApi);
  protected readonly summary = signal<StudentGradeSummary | null>(null);

  constructor() {
    this.api.grades().subscribe((s) => this.summary.set(s));
  }
}
