import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnDestroy, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Router, RouterLink } from '@angular/router';
import { LessonStoreApi, StudentPortalApi } from '../core/api.services';
import { DialogService } from '../core/dialog';
import { I18n, TPipe } from '../core/i18n';
import { ApiProblem, Lesson, LessonListItem, LessonResource, ResourceWatch } from '../core/models';
import { LessonComments } from '../features/lessons/lesson-comments';
import { LessonCover } from '../features/lessons/lesson-cover';
import { LinkEmbed } from '../features/lessons/link-embed';
import { LivePlayer } from '../features/lessons/live-player';
import { ProtectedPlayer } from '../features/lessons/protected-player';
import { LiveApi } from '../core/live.api';
import { LiveSession } from '../core/live.models';
import { LiveNowStrip } from './live-now';

/**
 * The student's lessons as poster cards: the teacher's poster (or a generated cover) on top,
 * a "new" ribbon for the last week's lessons, a progress bar for videos, and — for locked
 * lessons — the same cover blurred behind a lock, so what comes next is a teaser, not a hole.
 */
@Component({
  selector: 'app-portal-lessons',
  imports: [RouterLink, DatePipe, DecimalPipe, TPipe, LessonCover, LiveNowStrip],
  template: `
    <div class="head">
      <h1>{{ 'sportal.myLessons' | t }}</h1>
      <a class="btn btn-outline btn-small" routerLink="/portal/store">🛒 {{ 'store.browse' | t }}</a>
    </div>
    <app-live-now />
    @if (lessons(); as list) {
      <div class="lesson-grid">
        @for (lesson of list; track lesson.id) {
          @if (lesson.isLocked) {
            <div class="card lesson locked">
              <app-lesson-cover
                [posterUrl]="lesson.posterUrl"
                [title]="lesson.title"
                [seed]="lesson.id"
                [kicker]="lesson.courseTitle"
                [locked]="true"
              >
                @if (lesson.isNew) {
                  <span class="ribbon">{{ 'lessons.newBadge' | t }}</span>
                }
              </app-lesson-cover>
              <div class="body">
                <h3>{{ lesson.title }}</h3>
                <p class="muted small">
                  <span class="course-chip">{{ lesson.courseTitle }}</span>
                  @if (lesson.topic) { {{ lesson.topic }} }
                </p>
                @if (lesson.lockKind === 'Purchase') {
                  <p class="muted small">{{ 'sportal.enrollHint' | t }}</p>
                  <a class="btn btn-small" [routerLink]="['/portal/store', lesson.id]">
                    {{ 'store.enroll' | t }}@if (lesson.price) { · {{ lesson.price | number: '1.0-2' }} EGP }
                  </a>
                } @else if (lesson.lockKind === 'Payment') {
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
            </div>
          } @else {
            <a class="card lesson" [routerLink]="['/portal/lessons', lesson.id]">
              <app-lesson-cover [posterUrl]="lesson.posterUrl" [title]="lesson.title" [seed]="lesson.id" [kicker]="lesson.courseTitle">
                @if (lesson.isNew) {
                  <span class="ribbon">{{ 'lessons.newBadge' | t }}</span>
                }
                @if (lesson.videoCount) {
                  <span class="bar" [class.done]="lesson.watchedVideoCount === lesson.videoCount">
                    <span class="fill" [style.width.%]="progress(lesson)"></span>
                  </span>
                }
              </app-lesson-cover>
              <div class="body">
                <h3>{{ lesson.title }}</h3>
                <p class="muted small">
                  <span class="course-chip">{{ lesson.courseTitle }}</span>
                  @if (lesson.topic) { {{ lesson.topic }} }
                </p>
                <p class="muted small meta">
                  @if (lesson.lessonDateUtc) { {{ lesson.lessonDateUtc | date: 'mediumDate' }} · }
                  {{ lesson.resourceCount }} 📎
                  @if (lesson.videoCount) {
                    · <span [class.all-watched]="lesson.watchedVideoCount === lesson.videoCount">
                      🎬 {{ lesson.watchedVideoCount }}/{{ lesson.videoCount }} {{ 'lessons.videosWatched' | t }}
                    </span>
                  }
                </p>
                @if (lesson.isOwned) {
                  <p class="small owned">
                    ✓ {{ 'store.owned' | t }}
                    @if (lesson.accessExpiresAtUtc) { · {{ 'store.accessUntil' | t }} {{ lesson.accessExpiresAtUtc | date: 'mediumDate' }} }
                  </p>
                }
              </div>
            </a>
          }
        } @empty {
          <p class="muted">{{ 'sportal.noLessonsYet' | t }}</p>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .head { display: flex; justify-content: space-between; align-items: center; gap: 0.8rem; flex-wrap: wrap; }
    .owned { color: var(--ok, #1a7f37); font-weight: 600; }
    .lesson-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 230px), 1fr)); gap: 1rem; margin-top: 1rem; }
    .lesson {
      color: inherit; display: flex; flex-direction: column; padding: 0; overflow: hidden;
      transition: transform 0.15s ease, box-shadow 0.15s ease, border-color 0.15s ease;
    }
    a.lesson:hover { border-color: var(--brand); transform: translateY(-2px); }
    .body { padding: 0.8rem 0.95rem 0.95rem; display: grid; gap: 0.3rem; align-content: start; }
    .body h3 { margin: 0; font-size: 1.02rem; }
    .body p { margin: 0; }
    .small { font-size: 0.82rem; }
    .meta { margin-top: 0.15rem; }
    .course-chip {
      display: inline-block; font-size: 0.72rem; font-weight: 700; color: var(--brand);
      background: var(--brand-soft); padding: 0.1rem 0.5rem; border-radius: 6px; margin-inline-end: 0.3rem;
    }
    .locked { border-style: dashed; }
    .locked .body h3 { color: var(--ink-soft); }
    .ribbon {
      position: absolute; top: 0.6rem; inset-inline-start: 0.6rem; background: var(--brand); color: var(--on-brand);
      font-size: 0.66rem; font-weight: 800; letter-spacing: 0.06em; text-transform: uppercase;
      padding: 0.18rem 0.5rem; border-radius: 6px; z-index: 1;
    }
    :host-context(html[lang='ar']) .ribbon { letter-spacing: 0; text-transform: none; }
    .bar { position: absolute; inset-inline: 0; bottom: 0; height: 5px; background: rgba(255, 255, 255, 0.35); }
    .fill { display: block; height: 100%; background: var(--brand); }
    .bar.done .fill { background: var(--ok, #1a7f37); }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; justify-self: start; }
    .all-watched { color: var(--ok, #1a7f37); font-weight: 600; }
  `,
})
export class PortalLessonsPage {
  private readonly api = inject(StudentPortalApi);
  protected readonly lessons = signal<LessonListItem[] | null>(null);

  constructor() {
    this.api.lessons().subscribe((list) => this.lessons.set(list));
  }

  protected progress(lesson: LessonListItem): number {
    const total = lesson.videoCount ?? 0;
    return total > 0 ? Math.round((100 * (lesson.watchedVideoCount ?? 0)) / total) : 0;
  }
}

@Component({
  selector: 'app-portal-lesson-view',
  imports: [RouterLink, TPipe, ProtectedPlayer, LinkEmbed, LessonComments, LessonCover, LivePlayer],
  template: `
    @if (lesson(); as l) {
      <div class="hero card">
        <app-lesson-cover [posterUrl]="l.posterUrl" [title]="l.title" [seed]="l.id" [kicker]="l.courseTitle" ratio="3 / 1" />
        <div class="hero-scrim">
          <div class="hero-text">
            <span class="hero-chip">{{ l.courseTitle }}@if (l.topic) { · {{ l.topic }} }</span>
            <h1>{{ l.title }}</h1>
          </div>
          <a class="btn btn-outline back" routerLink="/portal/lessons">{{ 'common.back' | t }}</a>
        </div>
      </div>

      @if (live(); as session) {
        <div class="card section live-card">
          <h3><span class="live-badge">● {{ 'live.nowBadge' | t }}</span> {{ 'live.title' | t }}</h3>
          <app-live-player [sessionId]="session.id" [track]="true" (ended)="onLiveEnded()" />
        </div>
      } @else if (liveEnded()) {
        <div class="card section muted">{{ 'live.ended' | t }}</div>
      }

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
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .hero { position: relative; padding: 0; overflow: hidden; margin-bottom: 1rem; }
    .hero-scrim {
      position: absolute; inset: 0; display: flex; align-items: flex-end; justify-content: space-between; gap: 1rem;
      padding: 1rem 1.2rem; color: #fff;
      background: linear-gradient(180deg, rgba(8, 12, 24, 0) 25%, rgba(8, 12, 24, 0.8) 100%);
    }
    .hero-text { min-width: 0; }
    .hero h1 { color: #fff; margin: 0.25rem 0 0; font-size: clamp(1.15rem, 3.5vw, 1.7rem); text-shadow: 0 1px 8px rgba(0, 0, 0, 0.45); }
    .hero-chip {
      display: inline-block; font-size: 0.72rem; font-weight: 700; color: #fff;
      background: rgba(255, 255, 255, 0.2); padding: 0.12rem 0.55rem; border-radius: 6px; backdrop-filter: blur(4px);
    }
    .back { color: #fff; border-color: rgba(255, 255, 255, 0.65); flex-shrink: 0; }
    .back:hover { background: rgba(255, 255, 255, 0.15); }
    .section { margin-bottom: 1rem; white-space: pre-wrap; }
    .live-card { white-space: normal; border-color: var(--danger, #c33); }
    .live-card h3 { margin-top: 0; }
    .live-badge {
      display: inline-block; background: var(--danger, #c33); color: #fff; border-radius: 6px;
      padding: 0.05rem 0.5rem; font-size: 0.75rem; font-weight: 700; margin-inline-end: 0.4rem;
    }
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
export class PortalLessonViewPage implements OnDestroy {
  readonly id = input.required<string>();

  private static readonly LIVE_CHECK_MS = 30_000;

  private readonly api = inject(StudentPortalApi);
  private readonly storeApi = inject(LessonStoreApi);
  private readonly liveApi = inject(LiveApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);
  private readonly dialog = inject(DialogService);
  protected readonly lesson = signal<Lesson | null>(null);
  protected readonly active = signal<LessonResource | null>(null);
  /** The lesson's broadcast, while one is running. */
  protected readonly live = signal<LiveSession | null>(null);
  /** A broadcast the student was watching just ended (its recording is on the way). */
  protected readonly liveEnded = signal(false);

  private readonly liveTimer: ReturnType<typeof setInterval>;

  constructor() {
    effect(() =>
      this.api.lesson(this.id()).subscribe({
        next: (l) => this.lesson.set(l),
        // Locked (quiz gate / payment) or unavailable: explain, then back to the list.
        error: (response: HttpErrorResponse) => {
          const problem = response.error as ApiProblem | null;
          const explain = () =>
            void this.dialog
              .alert({ message: problem?.detail ?? this.i18n.t('common.error') })
              .then(() => this.router.navigateByUrl('/portal/lessons'));
          // A lesson sold on its own (e.g. a shared link) opens its enroll page instead.
          this.storeApi.offer(this.id()).subscribe({
            next: (offer) => (offer.isOwned ? explain() : void this.router.navigate(['/portal/store', offer.lessonId])),
            error: explain,
          });
        },
      }),
    );

    effect(() => {
      this.live.set(null);
      this.liveEnded.set(false);
      this.checkLive(this.id());
    });
    // A lesson that goes live while its page is already open should not need a reload.
    this.liveTimer = setInterval(() => {
      if (!this.live() && document.visibilityState === 'visible') this.checkLive(this.id());
    }, PortalLessonViewPage.LIVE_CHECK_MS);
  }

  ngOnDestroy(): void {
    clearInterval(this.liveTimer);
  }

  /** The teacher ended the broadcast: drop the player and pick up the saved recording. */
  onLiveEnded(): void {
    this.live.set(null);
    this.liveEnded.set(true);
    this.api.lesson(this.id()).subscribe({ next: (l) => this.lesson.set(l), error: () => {} });
  }

  private checkLive(lessonId: string): void {
    // Additive to the page: a failed check just means no live card.
    this.liveApi.forLesson(lessonId).subscribe({
      next: (session) => {
        if (lessonId !== this.id()) return;
        if (session) this.liveEnded.set(false);
        this.live.set(session?.status === 'Live' ? session : null);
      },
      error: () => {},
    });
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
