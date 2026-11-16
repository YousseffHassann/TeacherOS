import { ResponsiveTable } from '../../core/responsive-table';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReportsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { GroupReport } from '../../core/models';

@Component({
  selector: 'app-reports-page',
  imports: [ResponsiveTable, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'reports.title' | t }}</h1>
    </div>

    <div class="card">
      @if (reports(); as list) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'reports.group' | t }}</th>
              <th>{{ 'reports.students' | t }}</th>
              <th>{{ 'reports.sessions' | t }}</th>
              <th>{{ 'reports.attendance' | t }}</th>
              <th>{{ 'reports.homework' | t }}</th>
              <th>{{ 'reports.examAvg' | t }}</th>
            </tr>
          </thead>
          <tbody>
            @for (report of list; track report.groupId) {
              <tr>
                <td>
                  <a [routerLink]="['/groups', report.groupId]">{{ report.courseTitle }} — {{ report.groupName }}</a>
                </td>
                <td>{{ report.activeStudents }}</td>
                <td>{{ report.sessionCount }}</td>
                <td>
                  <span class="rate" [class.good]="report.attendanceRate >= 80" [class.bad]="report.attendanceRate < 50">
                    {{ report.sessionCount > 0 ? report.attendanceRate + '%' : '—' }}
                  </span>
                </td>
                <td>
                  <span class="rate" [class.good]="report.homeworkCompletionRate >= 80" [class.bad]="report.homeworkCompletionRate < 50">
                    {{ report.homeworkCompletionRate }}%
                  </span>
                </td>
                <td>{{ report.examAveragePercent !== null ? report.examAveragePercent + '%' : '—' }}</td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted">{{ 'reports.empty' | t }}</td></tr>
            }
          </tbody>
        </table>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .rate { font-weight: 650; }
    .rate.good { color: var(--ok); }
    .rate.bad { color: var(--danger); }
  `,
})
export class ReportsPage {
  private readonly api = inject(ReportsApi);
  protected readonly reports = signal<GroupReport[] | null>(null);

  constructor() {
    this.api.groups().subscribe((list) => this.reports.set(list));
  }
}
