import { ResponsiveTable } from '../../core/responsive-table';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { LessonsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { LessonListItem, PagedResult } from '../../core/models';
import { LessonCover } from './lesson-cover';

@Component({
  selector: 'app-lesson-list',
  imports: [ResponsiveTable, RouterLink, DatePipe, TPipe, LessonCover],
  template: `
    <div class="page-head">
      <h1>{{ 'lessons.title' | t }}</h1>
      <a class="btn" routerLink="/lessons/new">{{ 'lessons.add' | t }}</a>
    </div>

    <div class="card">
      @if (result(); as r) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th class="thumb-col"></th>
              <th>{{ 'lessons.titleField' | t }}</th>
              <th>{{ 'nav.courses' | t }}</th>
              <th>{{ 'groups.group' | t }}</th>
              <th>{{ 'lessons.date' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th>{{ 'lessons.resources' | t }}</th>
            </tr>
          </thead>
          <tbody>
            @for (lesson of r.items; track lesson.id) {
              <tr>
                <td class="thumb-col">
                  <a [routerLink]="['/lessons', lesson.id]" tabindex="-1" aria-hidden="true">
                    <app-lesson-cover class="thumb" [posterUrl]="lesson.posterUrl" [title]="lesson.title" [seed]="lesson.id" />
                  </a>
                </td>
                <td><a [routerLink]="['/lessons', lesson.id]">{{ lesson.title }}</a></td>
                <td>{{ lesson.courseTitle }}</td>
                <td>
                  @if (lesson.sessions?.length) {
                    @for (session of lesson.sessions; track session.id) {
                      <div>{{ session.groupName }}</div>
                    }
                  } @else {
                    {{ lesson.groupName ?? ('lessons.wholeCourse' | t) }}
                  }
                </td>
                <td>
                  @if (lesson.sessions?.length) {
                    @for (session of lesson.sessions; track session.id) {
                      <div>{{ session.sessionDateUtc ? (session.sessionDateUtc | date: 'mediumDate') : '—' }}</div>
                    }
                  } @else {
                    {{ lesson.lessonDateUtc ? (lesson.lessonDateUtc | date: 'mediumDate') : '—' }}
                  }
                </td>
                <td>
                  <span class="badge" [class.badge-ok]="lesson.isPublished" [class.badge-off]="!lesson.isPublished">
                    {{ (lesson.isPublished ? 'lessons.published' : 'lessons.draft') | t }}
                  </span>
                </td>
                <td>{{ lesson.resourceCount }}</td>
              </tr>
            } @empty {
              <tr><td colspan="7" class="muted">{{ 'lessons.empty' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="pager">
          <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="load(r.page - 1)">
            {{ 'common.previous' | t }}
          </button>
          <span class="muted">
            {{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages || 1 }} ·
            {{ r.totalCount }} {{ 'lessons.count' | t }}
          </span>
          <button class="btn btn-outline" [disabled]="r.page >= r.totalPages" (click)="load(r.page + 1)">
            {{ 'common.next' | t }}
          </button>
        </div>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .pager { display: flex; align-items: center; justify-content: space-between; margin-top: 1rem; }
    .thumb-col { width: 84px; }
    .thumb { display: block; width: 72px; border-radius: 8px; }
  `,
})
export class LessonListPage {
  private readonly api = inject(LessonsApi);
  protected readonly result = signal<PagedResult<LessonListItem> | null>(null);

  constructor() {
    this.load(1);
  }

  load(page: number): void {
    this.api.list(page, 20).subscribe((r) => this.result.set(r));
  }
}
