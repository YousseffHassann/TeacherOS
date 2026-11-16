import { ResponsiveTable } from '../../core/responsive-table';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ExamsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { ExamListItem, PagedResult } from '../../core/models';

@Component({
  selector: 'app-exam-list',
  imports: [ResponsiveTable, RouterLink, DatePipe, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'exams.title' | t }}</h1>
      <a class="btn" routerLink="/exams/new">{{ 'exams.add' | t }}</a>
    </div>

    <div class="card">
      @if (result(); as r) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'courses.titleField' | t }}</th>
              <th>{{ 'nav.courses' | t }}</th>
              <th>{{ 'exams.availableFrom' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th>{{ 'exams.questions' | t }}</th>
              <th>{{ 'exams.attempts' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (exam of r.items; track exam.id) {
              <tr>
                <td><a [routerLink]="['/exams', exam.id, 'results']">{{ exam.title }}</a></td>
                <td>{{ exam.courseTitle }}{{ exam.groupName ? ' — ' + exam.groupName : '' }}</td>
                <td>{{ exam.availableFromUtc ? (exam.availableFromUtc | date: 'medium') : '—' }}</td>
                <td>
                  <span class="badge" [class.badge-ok]="exam.status === 'Published'"
                        [class.badge-off]="exam.status !== 'Published'">
                    {{ 'assess.' + exam.status | t }}
                  </span>
                </td>
                <td>{{ exam.questionCount }} ({{ exam.maxScore }})</td>
                <td>{{ exam.attemptCount }}</td>
                <td><a [routerLink]="['/exams', exam.id, 'edit']">{{ 'common.edit' | t }}</a></td>
              </tr>
            } @empty {
              <tr><td colspan="7" class="muted">{{ 'exams.empty' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="pager">
          <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="load(r.page - 1)">{{ 'common.previous' | t }}</button>
          <span class="muted">{{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages || 1 }} · {{ r.totalCount }} {{ 'exams.count' | t }}</span>
          <button class="btn btn-outline" [disabled]="r.page >= r.totalPages" (click)="load(r.page + 1)">{{ 'common.next' | t }}</button>
        </div>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .pager { display: flex; align-items: center; justify-content: space-between; margin-top: 1rem; }
  `,
})
export class ExamListPage {
  private readonly api = inject(ExamsApi);
  protected readonly result = signal<PagedResult<ExamListItem> | null>(null);

  constructor() {
    this.load(1);
  }

  load(page: number): void {
    this.api.list(page, 20).subscribe((r) => this.result.set(r));
  }
}
