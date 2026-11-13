import { ResponsiveTable } from '../../core/responsive-table';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CoursesApi } from '../../core/api.services';
import { Course, PagedResult } from '../../core/models';
import { TPipe } from '../../core/i18n';

@Component({
  selector: 'app-course-list',
  imports: [ResponsiveTable, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'courses.title' | t }}</h1>
      <a class="btn" routerLink="/courses/new">{{ 'courses.add' | t }}</a>
    </div>

    <div class="card">
      @if (result(); as r) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'courses.titleField' | t }}</th>
              <th>{{ 'courses.subject' | t }}</th>
              <th>{{ 'common.grade' | t }}</th>
              <th>{{ 'courses.groups' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (course of r.items; track course.id) {
              <tr>
                <td>{{ course.title }}</td>
                <td>{{ course.subjectName }}</td>
                <td>{{ course.gradeLevel ?? '—' }}</td>
                <td><a [routerLink]="['/groups']" [queryParams]="{ courseId: course.id }">{{ course.groupCount }}</a></td>
                <td>
                  <span class="badge" [class.badge-ok]="course.isActive" [class.badge-off]="!course.isActive">
                    {{ (course.isActive ? 'common.active' : 'common.archived') | t }}
                  </span>
                </td>
                <td><a [routerLink]="['/courses', course.id, 'edit']">{{ 'common.edit' | t }}</a></td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted">{{ 'courses.empty' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="pager">
          <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="load(r.page - 1)">{{ 'common.previous' | t }}</button>
          <span class="muted">{{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages || 1 }} · {{ r.totalCount }} {{ 'courses.count' | t }}</span>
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
export class CourseListPage {
  private readonly api = inject(CoursesApi);
  protected readonly result = signal<PagedResult<Course> | null>(null);

  constructor() {
    this.load(1);
  }

  load(page: number): void {
    this.api.list(page, 20).subscribe((r) => this.result.set(r));
  }
}
