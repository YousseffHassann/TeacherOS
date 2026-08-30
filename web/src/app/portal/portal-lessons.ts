import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router, RouterLink } from '@angular/router';
import { StudentPortalApi } from '../core/api.services';
import { DialogService } from '../core/dialog';
import { I18n, TPipe } from '../core/i18n';
import { ApiProblem, Lesson, LessonListItem, LessonResource, ResourceWatch } from '../core/models';
import { LessonComments } from '../features/lessons/lesson-comments';
import { LinkEmbed } from '../features/lessons/link-embed';
import { ProtectedPlayer } from '../features/lessons/protected-player';

@Component({
  selector: 'app-portal-lessons',
  imports: [RouterLink, DatePipe, TPipe],
  template: `
    <h1>{{ 'sportal.myLessons' | t }}</h1>
    @if (lessons(); as list) {
      <div class="lesson-grid">
        @for (lesson of list; track lesson.id) {
          @if (lesson.isLocked) {
            <div class="card lesson locked">
              <h3>🔒 {{ lesson.title }}</h3>
              <p class="muted">
                {{ lesson.courseTitle }}
                @if (lesson.topic) { · {{ lesson.topic }} }
              </p>
              @if (lesson.lockKind === 'Payment') {
                <p class="muted small">{{ 'sportal.lockedByPaymentHint' | t }}</p>
                <a class="btn btn-small" routerLink="/portal/pay">{{ 'sportal.payToUnlock' | t }}</a>
              } @else if (lesson.lockKind === 'Videos') {
                <p class="muted small">
                  {{ 'sportal.lockedByVideosHint' | t }} <strong>{{ lesson.lockedByLessonTitle }}</strong>
                </p>
                <a class="btn btn-outline btn-small" [routerLink]="['/portal/lessons', lesson.lockedByLessonId]">
                  {{ 'sportal.goToLesson' | t }}
                </a>
              } @else {
                <p class="muted small">
                  {{ 'sportal.lockedHint' | t }} <strong>{{ lesson.lockedByExamTitle }}</strong>
                </p>
                <a class="btn btn-outline btn-small" routerLink="/portal/exams">{{ 'sportal.goToQuiz' | t }}</a>
              }
            </div>
          } @else {
            <a class="card lesson" [routerLink]="['/portal/lessons', lesson.id]">
              <h3>{{ lesson.title }}</h3>
              <p class="muted">
                {{ lesson.courseTitle }}
                @if (lesson.topic) { · {{ lesson.topic }} }
              </p>
              <p class="muted small">
                @if (lesson.lessonDateUtc) { {{ lesson.lessonDateUtc | date: 'mediumDate' }} · }
                {{ lesson.resourceCount }} 📎
                @if (lesson.videoCount) {
                  · <span [class.all-watched]="lesson.watchedVideoCount === lesson.videoCount">
                    🎬 {{ lesson.watchedVideoCount }}/{{ lesson.videoCount }} {{ 'lessons.videosWatched' | t }}
                  </span>
                }
              </p>
            </a>
          }
        } @empty {
          <p class="muted">{{ 'lessons.empty' | t }}</p>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .lesson-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(240px, 1fr)); gap: 1rem; margin-top: 1rem; }
    .lesson { color: inherit; display: block; }
    .lesson:hover { border-color: var(--brand); }
    .lesson h3 { margin-bottom: 0.3rem; }
    .small { font-size: 0.82rem; }
    .locked { opacity: 0.8; border-style: dashed; }
    .locked:hover { border-color: var(--line); }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .all-watched { color: var(--ok, #1a7f37); font-weight: 600; }
  `,
})
export class PortalLessonsPage {
  private readonly api = inject(StudentPortalApi);
  protected readonly lessons = signal<LessonListItem[] | null>(null);

  constructor() {
    this.api.lessons().subscribe((list) => this.lessons.set(list));
  }
}

@Component({
  selector: 'app-portal-lesson-view',
  imports: [RouterLink, TPipe, ProtectedPlayer, LinkEmbed, LessonComments],
  template: `
    @if (lesson(); as l) {
      <div class="page-head">
        <div>
          <h1>{{ l.title }}</h1>
          <p class="muted">{{ l.courseTitle }} @if (l.topic) { · {{ l.topic }} }</p>
        </div>
        <a class="btn btn-outline" routerLink="/portal/lessons">{{ 'common.back' | t }}</a>
      </div>

      @if (l.summary) {
        <div class="card section">{{ l.summary }}</div>
      }
      @if (l.description) {
        <div class="card section">{{ l.description }}</div>
      }

      <div class="card section">
        <h3>{{ 'lessons.resources' | t }}</h3>
        @for (resource of l.resources; track resource.id) {
          <div class="resource-row">
            <span>
              <span class="type-badge">{{ resource.resourceType }}</span>
              {{ resource.fileName }}
              @if (resource.watch; as w) {
                @if (w.completed) {
                  <span class="watch-badge done">✓ {{ 'lessons.watched' | t }}</span>
                } @else if (w.durationSeconds > 0 && w.watchedSeconds > 0) {
                  <span class="watch-badge">{{ percent(w) }}%</span>
                }
              }
              @if (resource.maxViews; as max) {
                <span class="watch-badge" [class.spent]="(resource.watch?.viewsUsed ?? 0) >= max"
                      [title]="'lessons.views' | t">
                  👁 {{ resource.watch?.viewsUsed ?? 0 }}/{{ max }}
                </span>
              }
            </span>
            <span class="row-actions">
              @if (resource.resourceType === 'Link') {
                <a class="btn btn-outline btn-small" [href]="resource.externalUrl" target="_blank"
                   rel="noopener" [title]="'lessons.openExternal' | t">↗</a>
              }
              <button class="btn btn-outline btn-small" (click)="toggle(resource)">
                {{ (active()?.id === resource.id ? 'common.cancel' : (resource.resourceType === 'Video' ? 'lessons.play' : 'lessons.view')) | t }}
              </button>
            </span>
          </div>
        } @empty {
          <p class="muted">{{ 'lessons.noResources' | t }}</p>
        }

        @if (active(); as resource) {
          <div class="player-section">
            @if (resource.resourceType === 'Link') {
              <app-link-embed [url]="resource.externalUrl ?? ''" [title]="resource.fileName" />
            } @else {
              <app-protected-player
                [resourceId]="resource.id"
                [resourceType]="resource.resourceType"
                [pdfPreview]="resource.pdfPreview"
                [fileName]="resource.fileName"
                [trackWatch]="true"
                (watchChange)="onWatch($event)"
              />
            }
          </div>
        }
      </div>

      <app-lesson-comments [lessonId]="l.id" />
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .section { margin-bottom: 1rem; white-space: pre-wrap; }
    .resource-row { display: flex; justify-content: space-between; align-items: center; padding: 0.5rem 0; border-bottom: 1px solid var(--line); }
    .resource-row:last-of-type { border-bottom: 0; }
    .row-actions { display: inline-flex; gap: 0.4rem; align-items: center; }
    .type-badge {
      display: inline-block; background: var(--brand-soft); color: var(--brand);
      border-radius: 6px; padding: 0.05rem 0.5rem; font-size: 0.75rem; font-weight: 700;
      margin-inline-end: 0.4rem;
    }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .player-section { margin-top: 1rem; }
    .watch-badge {
      display: inline-block; border-radius: 6px; padding: 0.05rem 0.5rem;
      font-size: 0.75rem; font-weight: 700; margin-inline-start: 0.4rem;
      background: var(--raised); color: var(--muted, inherit);
    }
    .watch-badge.done { background: rgba(26, 127, 55, 0.12); color: var(--ok, #1a7f37); }
    .watch-badge.spent { background: rgba(180, 35, 24, 0.12); color: var(--danger, #b42318); }
  `,
})
export class PortalLessonViewPage {
  readonly id = input.required<string>();

  private readonly api = inject(StudentPortalApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);
  private readonly dialog = inject(DialogService);
  protected readonly lesson = signal<Lesson | null>(null);
  protected readonly active = signal<LessonResource | null>(null);

  constructor() {
    effect(() =>
      this.api.lesson(this.id()).subscribe({
        next: (l) => this.lesson.set(l),
        // Locked (quiz gate / payment) or unavailable: explain, then back to the list.
        error: (response: HttpErrorResponse) => {
          const problem = response.error as ApiProblem | null;
          void this.dialog
            .alert({ message: problem?.detail ?? this.i18n.t('common.error') })
            .then(() => this.router.navigateByUrl('/portal/lessons'));
        },
      }),
    );
  }

  toggle(resource: LessonResource): void {
    this.active.set(this.active()?.id === resource.id ? null : resource);
  }

  percent(watch: ResourceWatch): number {
    return Math.min(100, Math.round((100 * watch.watchedSeconds) / watch.durationSeconds));
  }

  /** Keeps the resource badges live while the player reports progress. */
  onWatch(watch: ResourceWatch): void {
    const lesson = this.lesson();
    if (!lesson) return;
    this.lesson.set({
      ...lesson,
      resources: lesson.resources.map((r) => (r.id === watch.resourceId ? { ...r, watch } : r)),
    });
  }
}
