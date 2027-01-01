import { StarMap } from '../gamification/star-map';
import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { StudentPortalApi } from '../core/api.services';
import { ArenaApi } from '../core/arena.api';
import { StudentXp } from '../core/arena.models';
import { CenterIdentity } from '../core/center-identity';
import { I18n, TPipe } from '../core/i18n';
import { LessonListItem, StudentDashboard } from '../core/models';
import { LessonCover } from '../features/lessons/lesson-cover';
import { CenterIdentityBadge } from './center-identity-badge';
import { LiveNowStrip } from './live-now';
import { MyRematch, RematchApi } from '../core/rematch';

/**
 * Student home. Opens with the center's own hero — logo, name, tagline, a welcome — and the
 * one thing to do next: the newest lesson with unwatched videos (or the newest open lesson)
 * as a poster card, so a student lands on "continue" rather than on a wall of numbers.
 */
@Component({
  selector: 'app-portal-home',
  imports: [StarMap, RouterLink, TPipe, DecimalPipe, LessonCover, CenterIdentityBadge, LiveNowStrip],
  template: `
    <app-live-now />
    @if (data(); as d) {
      <section class="hero card" [class.with-lesson]="!!d.continueLesson">
        <div class="hero-brand">
          <app-center-identity size="lg" />
          @if (tagline(); as line) {
            <p class="tagline">{{ line }}</p>
          }
          <h1 class="welcome">{{ 'sportal.welcome' | t }}, {{ i18n.name(d.studentName, d.studentNameAr) }} <span class="welcome-wave" aria-hidden="true">👋</span></h1>
        </div>
        @if (d.continueLesson; as c) {
          <a class="continue" [routerLink]="['/portal/lessons', c.id]">
            <app-lesson-cover [posterUrl]="c.posterUrl" [title]="c.title" [seed]="c.id" [kicker]="c.courseTitle">
              @if (c.isNew) {
                <span class="ribbon">{{ 'lessons.newBadge' | t }}</span>
              }
              @if (c.videoCount) {
                <span class="bar"><span class="fill" [style.width.%]="progress(c)"></span></span>
              }
            </app-lesson-cover>
            <div class="continue-body">
              <div class="eyebrow">{{ (c.watchedVideoCount ? 'sportal.continueLearning' : 'sportal.startLearning') | t }}</div>
              <div class="c-title">{{ c.title }}</div>
              <div class="muted small">
                {{ c.courseTitle }}
                @if (c.videoCount) { · 🎬 {{ c.watchedVideoCount }}/{{ c.videoCount }} }
              </div>
              <span class="btn c-btn">{{ (c.watchedVideoCount ? 'sportal.continue' : 'sportal.open') | t }}</span>
            </div>
          </a>
        }
      </section>

      @if (xp(); as player) { <app-star-map [xp]="player" [compact]="true" /> }

      @if (rematchCta(); as r) {
        <a class="card rematch-cta" routerLink="/portal/rematch">
          <span class="r-icon" aria-hidden="true">🎯</span>
          <span class="r-body">
            <strong>{{ (r.open ? 'rematch.homeContinue' : 'rematch.homeTitle') | t }}</strong>
            <span class="muted">{{ r.topics }}</span>
          </span>
          <span class="btn">{{ (r.open ? 'rematch.continue' : 'rematch.start') | t }}</span>
        </a>
      }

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
            <div class="muted">🏟️ {{ 'arena.level' | t }} {{ x.level }}@if (x.groupRanks[0]; as r) { · <bdi dir="ltr">#{{ r.rank }}</bdi> }</div>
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
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .hero {
      display: grid; grid-template-columns: minmax(0, 1fr); gap: 1.4rem; align-items: center;
      background: linear-gradient(135deg, var(--brand-soft), transparent 55%), var(--card);
      border-color: var(--brand-ring); padding: 1.4rem;
    }
    .hero.with-lesson { grid-template-columns: minmax(0, 1fr) minmax(250px, 340px); }
    .hero-brand { display: grid; gap: 0.45rem; min-width: 0; }
    .tagline { margin: 0; color: var(--ink-soft); font-size: 1rem; }
    .welcome { margin: 0.5rem 0 0; font-size: 1.3rem; }
    .continue {
      display: block; color: inherit; border-radius: 12px; overflow: hidden; background: var(--card);
      border: 1px solid var(--line); box-shadow: var(--shadow-1);
      transition: transform 0.15s ease, box-shadow 0.15s ease, border-color 0.15s ease;
    }
    .continue:hover { transform: translateY(-2px); box-shadow: var(--shadow-2); border-color: var(--brand); }
    .continue-body { padding: 0.8rem 0.95rem 0.95rem; display: grid; gap: 0.2rem; }
    .eyebrow { font-size: 0.7rem; font-weight: 800; letter-spacing: 0.08em; text-transform: uppercase; color: var(--brand); }
    :host-context(html[lang='ar']) .eyebrow { letter-spacing: 0; text-transform: none; }
    .c-title { font-weight: 750; font-size: 1.05rem; }
    .small { font-size: 0.82rem; }
    .c-btn { margin-top: 0.45rem; justify-self: start; padding: 0.4rem 0.95rem; font-size: 0.85rem; }
    .ribbon {
      position: absolute; top: 0.6rem; inset-inline-start: 0.6rem; background: var(--brand); color: var(--on-brand);
      font-size: 0.66rem; font-weight: 800; letter-spacing: 0.06em; text-transform: uppercase;
      padding: 0.18rem 0.5rem; border-radius: 6px;
    }
    :host-context(html[lang='ar']) .ribbon { letter-spacing: 0; text-transform: none; }
    .bar { position: absolute; inset-inline: 0; bottom: 0; height: 5px; background: rgba(255, 255, 255, 0.35); }
    .fill { display: block; height: 100%; background: var(--brand); }
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 160px), 1fr)); gap: 1rem; margin-top: 1.2rem; }
    a.stat { color: inherit; display: block; }
    a.stat:hover { border-color: var(--brand); }
    .stat-value { font-size: 2rem; font-weight: 750; }
    .stat-value.warn { color: var(--warn); }
    .pay-cta { display: flex; align-items: center; justify-content: space-between; gap: 1rem; margin-top: 1.2rem; color: inherit; border-color: var(--brand); }
    .pay-cta:hover { background: var(--raised); }
    .cta-amount { font-size: 1.6rem; font-weight: 800; }
    .stat.arena { border-color: var(--brand); background: var(--brand-soft); }
    .rematch-cta { display: flex; align-items: center; gap: 0.9rem; margin-top: 1.2rem; color: inherit; border-color: var(--warn); }
    .rematch-cta:hover { background: var(--raised); }
    .r-icon { font-size: 1.8rem; }
    .r-body { display: grid; flex: 1; min-width: 0; }
    .xp-unit { font-size: 0.9rem; font-weight: 700; color: var(--ink-soft); }
    @media (max-width: 720px) { .hero.with-lesson { grid-template-columns: 1fr; } }
  `,
})
export class PortalHomePage {
  private readonly api = inject(StudentPortalApi);
  private readonly identity = inject(CenterIdentity);
  protected readonly i18n = inject(I18n);
  protected readonly data = signal<StudentDashboard | null>(null);
  private readonly arenaApi = inject(ArenaApi);
  protected readonly xp = signal<StudentXp | null>(null);
  private readonly rematchApi = inject(RematchApi);
  private readonly rematch = signal<MyRematch | null>(null);

  /** A nudge toward Rematch when a round is open or there is something to practise. */
  protected readonly rematchCta = computed(() => {
    const courses = this.rematch()?.courses ?? [];
    const open = courses.find((c) => c.openSetId);
    const target = open ?? courses.find((c) => c.focusTopics.length > 0);
    return target ? { open: !!open, topics: target.focusTopics.join(' · ') || target.courseTitle } : null;
  });

  /** The tagline in the current language, falling back to the other one. */
  protected readonly tagline = computed(() => {
    const b = this.identity.branding();
    if (!b) return null;
    return this.i18n.lang() === 'ar' ? b.taglineAr || b.tagline : b.tagline || b.taglineAr;
  });

  constructor() {
    this.api.dashboard().subscribe((d) => this.data.set(d));
    this.arenaApi.myXp().subscribe({ next: (x) => this.xp.set(x), error: () => this.xp.set(null) });
    this.rematchApi.mine().subscribe({ next: (r) => this.rematch.set(r), error: () => this.rematch.set(null) });
  }

  protected progress(lesson: LessonListItem): number {
    const total = lesson.videoCount ?? 0;
    return total > 0 ? Math.round((100 * (lesson.watchedVideoCount ?? 0)) / total) : 0;
  }
}
