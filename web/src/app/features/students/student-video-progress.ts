import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { LessonsApi, StudentsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, StudentWatchReport } from '../../core/models';

/**
 * Staff view of one student's video watching, across every published lesson delivered
 * to them. The lesson page answers "who watched this lesson?"; this page answers "what
 * has this student watched?" — with the same reset-views / mark-watched controls.
 */
@Component({
  selector: 'app-student-video-progress',
  imports: [ResponsiveTable, RouterLink, DatePipe, TPipe],
  template: `
    <div class="page-head">
      <div>
        <h1>{{ 'students.videoProgress' | t }}</h1>
        @if (report(); as r) {
          <p class="muted">{{ i18n.name(r.studentName, r.studentNameAr) }}</p>
        }
      </div>
      <div class="head-actions">
        <a class="btn btn-outline" [routerLink]="['/students', id(), 'edit']">{{ 'common.edit' | t }}</a>
        <a class="btn btn-outline" routerLink="/students">{{ 'common.back' | t }}</a>
      </div>
    </div>

    @if (error()) {
      <div class="alert alert-danger">{{ error() }}</div>
    }

    @if (report(); as r) {
      <div class="card summary">
        <div class="summary-row">
          <div>
            <div class="summary-num">{{ r.completedCount }} / {{ r.videoCount }}</div>
            <div class="muted">{{ 'students.videosWatchedOfTotal' | t }}</div>
          </div>
          <div class="summary-bar-wrap">
            <span class="bar bar-wide"><span class="fill" [style.width.%]="overallPercent()"></span></span>
            <span class="muted">{{ overallPercent() }}%</span>
          </div>
        </div>
        <p class="muted hint">{{ 'students.videoProgressHint' | t }}</p>
      </div>

      @if (r.lessons.length === 0) {
        <div class="card"><p class="muted">{{ 'students.noVideos' | t }}</p></div>
      }

      @for (lesson of r.lessons; track lesson.lessonId) {
        <div class="card section">
          <div class="lesson-head">
            <div>
              <h3>
                <a [routerLink]="['/lessons', lesson.lessonId]">{{ lesson.lessonTitle }}</a>
              </h3>
              <p class="muted">
                {{ lesson.courseTitle }} · {{ lesson.groupName ?? ('lessons.wholeCourse' | t) }}
                @if (lesson.lessonDateUtc) { · {{ lesson.lessonDateUtc | date: 'mediumDate' }} }
              </p>
            </div>
            <span class="badge" [class.badge-ok]="lessonDone(lesson.videos)" [class.badge-off]="!lessonDone(lesson.videos)">
              {{ completedIn(lesson.videos) }} / {{ lesson.videos.length }} {{ 'lessons.watched' | t }}
            </span>
          </div>

          <table appResponsiveTable class="table">
            <thead>
              <tr>
                <th>{{ 'students.video' | t }}</th>
                <th>{{ 'lessons.progress' | t }}</th>
                <th>{{ 'students.watchedTime' | t }}</th>
                <th>{{ 'lessons.lastWatched' | t }}</th>
                <th>{{ 'lessons.views' | t }}</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              @for (v of lesson.videos; track v.resourceId) {
                <tr>
                  <td>🎬 {{ v.fileName }}</td>
                  <td>
                    @if (v.completedAtUtc) {
                      <span class="badge badge-ok">✓ {{ 'lessons.watched' | t }}</span>
                    } @else {
                      <span class="progress-cell">
                        <span class="bar"><span class="fill" [style.width.%]="v.watchedPercent"></span></span>
                        {{ v.watchedPercent }}%
                      </span>
                    }
                  </td>
                  <td class="muted" dir="ltr">
                    @if (v.durationSeconds > 0) {
                      {{ formatTime(v.watchedSeconds) }} / {{ formatTime(v.durationSeconds) }}
                    } @else {
                      —
                    }
                  </td>
                  <td class="muted">
                    @if (v.lastWatchedAtUtc) {
                      {{ v.lastWatchedAtUtc | date: 'short' }}
                    } @else {
                      {{ 'lessons.notStarted' | t }}
                    }
                  </td>
                  <td>{{ v.viewsUsed }}@if (v.maxViews) {&nbsp;/ {{ v.maxViews }}}</td>
                  <td class="row-actions">
                    @if (v.viewsUsed > 0) {
                      <button class="btn btn-outline btn-small" [disabled]="busy()" (click)="resetViews(v.resourceId)">
                        {{ 'lessons.resetViews' | t }}
                      </button>
                    }
                    @if (!v.completedAtUtc) {
                      <button class="btn btn-outline btn-small" [disabled]="busy()" (click)="markWatched(v.resourceId)">
                        {{ 'lessons.markWatched' | t }}
                      </button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    } @else if (!error()) {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .head-actions { display: flex; gap: 0.5rem; }
    .section { margin-bottom: 1rem; }
    .hint { font-size: 0.85rem; margin: 0.6rem 0 0; }
    .summary { margin-bottom: 1rem; }
    .summary-row { display: flex; align-items: center; gap: 1.5rem; flex-wrap: wrap; }
    .summary-num { font-size: 1.6rem; font-weight: 700; line-height: 1.1; }
    .summary-bar-wrap { display: flex; align-items: center; gap: 0.6rem; flex: 1; min-width: 200px; }
    .lesson-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 0.75rem; margin-bottom: 0.5rem; }
    .lesson-head h3 { margin: 0; }
    .lesson-head a { color: inherit; text-decoration: none; }
    .lesson-head a:hover { color: var(--brand); }
    .lesson-head p { margin: 0.15rem 0 0; }
    .row-actions { display: flex; gap: 0.4rem; justify-content: flex-end; flex-wrap: wrap; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .progress-cell { display: inline-flex; align-items: center; gap: 0.5rem; }
    .bar {
      display: inline-block; width: 110px; height: 8px; border-radius: 4px;
      background: var(--raised); overflow: hidden;
    }
    .bar-wide { flex: 1; width: auto; height: 10px; }
    .fill { display: block; height: 100%; border-radius: 4px; background: var(--brand); }
  `,
})
export class StudentVideoProgressPage {
  readonly id = input.required<string>();

  private readonly students = inject(StudentsApi);
  private readonly lessons = inject(LessonsApi);
  protected readonly i18n = inject(I18n);

  protected readonly report = signal<StudentWatchReport | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly overallPercent = computed(() => {
    const r = this.report();
    return r && r.videoCount > 0 ? Math.round((100 * r.completedCount) / r.videoCount) : 0;
  });

  constructor() {
    effect(() => this.load(this.id()));
  }

  protected completedIn(videos: { completedAtUtc: string | null }[]): number {
    return videos.filter((v) => v.completedAtUtc).length;
  }

  protected lessonDone(videos: { completedAtUtc: string | null }[]): boolean {
    return videos.length > 0 && this.completedIn(videos) === videos.length;
  }

  /** Gives the student their viewing budget back for one video; watch progress is kept. */
  resetViews(resourceId: string): void {
    this.run(this.lessons.resetViews(resourceId, this.id()));
  }

  /** Credits the student with having watched the video (watched before tracking, or in class). */
  markWatched(resourceId: string): void {
    this.run(this.lessons.markWatched(resourceId, this.id()));
  }

  protected formatTime(seconds: number): string {
    const total = Math.max(0, Math.round(seconds));
    const h = Math.floor(total / 3600);
    const m = Math.floor((total % 3600) / 60);
    const s = total % 60;
    const mm = h > 0 ? m.toString().padStart(2, '0') : m.toString();
    return `${h > 0 ? `${h}:` : ''}${mm}:${s.toString().padStart(2, '0')}`;
  }

  /** Runs a staff action, then reloads the report so the row reflects the new state. */
  private run(action: Observable<void>): void {
    this.busy.set(true);
    this.error.set(null);
    action.subscribe({
      next: () => this.load(this.id()),
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  private load(studentId: string): void {
    this.students.watchReport(studentId).subscribe({
      next: (r) => {
        this.report.set(r);
        this.busy.set(false);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  private fail(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    this.error.set(problem?.detail ?? this.i18n.t('common.error'));
    this.busy.set(false);
  }
}
