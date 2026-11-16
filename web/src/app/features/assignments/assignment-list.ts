import { ResponsiveTable } from '../../core/responsive-table';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { AssignmentsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { AssignmentListItem, PagedResult } from '../../core/models';

@Component({
  selector: 'app-assignment-list',
  imports: [ResponsiveTable, RouterLink, DatePipe, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'assign.title' | t }}</h1>
      <a class="btn" routerLink="/assignments/new">{{ 'assign.add' | t }}</a>
    </div>

    <div class="card">
      @if (result(); as r) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'courses.titleField' | t }}</th>
              <th>{{ 'nav.courses' | t }}</th>
              <th>{{ 'assign.due' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th>{{ 'assign.submitted' | t }}</th>
              <th>{{ 'assign.gradedCount' | t }}</th>
            </tr>
          </thead>
          <tbody>
            @for (a of r.items; track a.id) {
              <tr>
                <td><a [routerLink]="['/assignments', a.id]">{{ a.title }}</a></td>
                <td>{{ a.courseTitle }}{{ a.groupName ? ' — ' + a.groupName : '' }}</td>
                <td>{{ a.dueDateUtc ? (a.dueDateUtc | date: 'medium') : '—' }}</td>
                <td>
                  <span class="badge" [class.badge-ok]="a.status === 'Published'"
                        [class.badge-off]="a.status !== 'Published'">
                    {{ 'assess.' + a.status | t }}
                  </span>
                </td>
                <td>{{ a.submittedCount }}</td>
                <td>{{ a.gradedCount }}</td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted">{{ 'assign.empty' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="pager">
          <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="load(r.page - 1)">{{ 'common.previous' | t }}</button>
          <span class="muted">{{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages || 1 }} · {{ r.totalCount }} {{ 'assign.count' | t }}</span>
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
export class AssignmentListPage {
  private readonly api = inject(AssignmentsApi);
  protected readonly result = signal<PagedResult<AssignmentListItem> | null>(null);

  constructor() {
    this.load(1);
  }

  load(page: number): void {
    this.api.list(page, 20).subscribe((r) => this.result.set(r));
  }
}
