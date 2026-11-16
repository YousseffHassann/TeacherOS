import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { I18n, TPipe } from '../../core/i18n';
import { GroupMastery, GroupTopicSummary, MasteryApi, MasteryLevel, StudentMastery } from '../../core/mastery';
import { RematchApi, RematchHistoryItem } from '../../core/rematch';
import { ParentReportsPanel } from './parent-reports-panel';
import { HeatRow, HeatSort, buildRows, levelOfAverage, reteachTopics, sortRows } from './mastery-view';

/**
 * The group's mastery map: every active student against every topic the course's exams,
 * assignments and Arena games have tested, weakest topic first. The "re-teach first" strip
 * picks the topics a good share of the group is struggling with; clicking a student opens
 * their own topic list with how each one moved over the last 30 days.
 */
@Component({
  selector: 'app-group-mastery',
  imports: [RouterLink, TPipe, DatePipe, DecimalPipe, ParentReportsPanel],
  template: `
    <div class="page-head">
      <div>
        <h1>{{ 'mastery.title' | t }}</h1>
        @if (map(); as m) { <p class="muted">{{ m.groupName }} · {{ m.courseTitle }}</p> }
      </div>
      <div class="head-actions">
        @if (map()?.topics?.length) {
          <button type="button" class="btn" (click)="reportsOpen.set(!reportsOpen())">📨 {{ 'preports.title' | t }}</button>
        }
        <a class="btn btn-outline" routerLink="/topics">{{ 'nav.topics' | t }}</a>
        <a class="btn btn-outline" [routerLink]="['/groups', id()]">{{ 'common.back' | t }}</a>
      </div>
    </div>

    @if (reportsOpen()) {
      <app-parent-reports-panel [groupId]="id()" (closed)="reportsOpen.set(false)" />
    }

    @if (error()) {
      <div class="alert alert-danger">{{ error() }}</div>
    } @else if (map(); as m) {
      @if (m.topics.length === 0) {
        <div class="card empty">
          <p class="big">🧭</p>
          <h3>{{ 'mastery.emptyTitle' | t }}</h3>
          <p class="muted">{{ 'mastery.emptyHint' | t }}</p>
          <div class="empty-actions">
            <a class="btn" routerLink="/exams">{{ 'nav.exams' | t }}</a>
            <a class="btn btn-outline" routerLink="/arena">{{ 'arena.title' | t }}</a>
          </div>
        </div>
      } @else {
        @if (reteach().length) {
          <section class="card reteach">
            <h3>🎯 {{ 'mastery.reteachTitle' | t }}</h3>
            <div class="reteach-list">
              @for (t of reteach(); track t.topicId) {
                <button class="reteach-item" type="button" (click)="sortBy('topic:' + t.topicId)">
                  <strong>{{ t.topicName }}</strong>
                  <span>{{ struggling(t) }}</span>
                  <span class="muted">{{ 'mastery.groupAverage' | t }} {{ t.averageScore | number: '1.0-0' }}%</span>
                </button>
              }
            </div>
          </section>
        } @else {
          <div class="alert alert-ok">{{ 'mastery.noReteach' | t }}</div>
        }

        <section class="card">
          <div class="toolbar">
            <div class="sorts" role="group" [attr.aria-label]="'mastery.sort' | t">
              <button type="button" class="chip" [class.on]="sort() === 'needs'" (click)="sortBy('needs')">{{ 'mastery.sortNeeds' | t }}</button>
              <button type="button" class="chip" [class.on]="sort() === 'name'" (click)="sortBy('name')">{{ 'mastery.sortName' | t }}</button>
            </div>
            <div class="legend">
              @for (level of levels; track level) {
                <span><i class="sw lvl-{{ level }}"></i>{{ 'mastery.level.' + level | t }}</span>
              }
              <span><i class="sw none"></i>{{ 'mastery.noResults' | t }}</span>
            </div>
          </div>

          <div class="heat-scroll">
            <table class="heat">
              <thead>
                <tr>
                  <th class="name-col" scope="col">{{ 'parents.student' | t }}</th>
                  @for (t of m.topics; track t.topicId) {
                    <th scope="col" class="topic-col" [class.sorted]="sort() === 'topic:' + t.topicId">
                      <button type="button" (click)="sortBy('topic:' + t.topicId)" [title]="'mastery.sortTopic' | t">
                        <span class="topic-name">{{ t.topicName }}</span>
                        <span class="topic-avg lvl-{{ levelOf(t.averageScore) }}">{{ t.averageScore | number: '1.0-0' }}%</span>
                      </button>
                    </th>
                  }
                  <th scope="col" class="avg-col">{{ 'mastery.average' | t }}</th>
                </tr>
              </thead>
              <tbody>
                @for (row of rows(); track row.student.studentId) {
                  <tr [class.picked]="picked() === row.student.studentId">
                    <th scope="row" class="name-col">
                      <button type="button" class="name" (click)="pick(row)">{{ nameOf(row) }}</button>
                    </th>
                    @for (cell of row.cells; track $index) {
                      @if (cell) {
                        <td class="cell lvl-{{ cell.level }}"
                            [attr.title]="m.topics[$index].topicName + ': ' + (cell.score | number: '1.0-0') + '% · ' + ('mastery.level.' + cell.level | t) + ' · ' + cell.evidenceCount + ' ' + ('mastery.results' | t)">
                          {{ cell.score | number: '1.0-0' }}
                        </td>
                      } @else {
                        <td class="cell none" [attr.title]="m.topics[$index].topicName + ': ' + ('mastery.noResults' | t)">–</td>
                      }
                    }
                    <td class="avg">{{ row.average === null ? '–' : (row.average | number: '1.0-0') + '%' }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </section>

        @if (detail(); as d) {
          <section class="card detail">
            <div class="detail-head">
              <h3>{{ i18n.name(d.studentName, d.studentNameAr) }}</h3>
              <button type="button" class="btn btn-outline btn-small" (click)="pick(null)">{{ 'mastery.close' | t }}</button>
            </div>
            @for (topic of d.topics; track topic.topicId) {
              <div class="topic-line">
                <span class="badge lvl-{{ topic.level }}">{{ 'mastery.level.' + topic.level | t }}</span>
                <strong class="tl-name">{{ topic.topicName }}</strong>
                <span class="bar" aria-hidden="true"><span class="lvl-{{ topic.level }}" [style.width.%]="topic.score"></span></span>
                <span class="tl-score">{{ topic.score | number: '1.0-0' }}%</span>
                <span class="tl-meta muted">
                  @if (topic.trend !== null && topic.trend >= 1) {
                    <span class="up">▲ {{ topic.trend | number: '1.0-0' }} {{ 'mastery.pts30' | t }}</span> ·
                  } @else if (topic.trend !== null && topic.trend <= -1) {
                    <span class="down">▼ {{ -topic.trend | number: '1.0-0' }} {{ 'mastery.pts30' | t }}</span> ·
                  }
                  {{ topic.evidenceCount }} {{ 'mastery.results' | t }} · {{ topic.lastEvidenceUtc | date: 'mediumDate' }}
                </span>
              </div>
            } @empty {
              <p class="muted">{{ 'mastery.studentEmpty' | t }}</p>
            }
            <h4 class="rm-head">🎯 {{ 'rematch.staffTitle' | t }}</h4>
            @for (r of rematchHistory(); track r.setId) {
              <p class="muted rm">{{ r.completedAtUtc | date: 'mediumDate' }} · {{ r.topics.join(', ') }} · <strong>{{ r.correctCount }}/{{ r.questionCount }}</strong></p>
            } @empty {
              <p class="muted rm">{{ 'rematch.staffNone' | t }}</p>
            }
          </section>
        }
      }
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .head-actions { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .empty { text-align: center; padding: 2rem 1.2rem; }
    .big { font-size: 2.4rem; margin: 0; }
    .empty-actions { display: flex; gap: 0.6rem; justify-content: center; }
    .card + .card, .alert + .card { margin-top: 1rem; }
    .reteach h3 { margin: 0 0 0.7rem; }
    .reteach-list { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 210px), 1fr)); gap: 0.6rem; }
    .reteach-item { display: grid; gap: 0.15rem; text-align: start; font: inherit; color: var(--ink); cursor: pointer;
      background: var(--danger-bg); border: none; border-radius: var(--radius-sm); padding: 0.7rem 0.85rem; }

    .toolbar { display: flex; justify-content: space-between; align-items: center; gap: 0.8rem; flex-wrap: wrap; margin-bottom: 0.8rem; }
    .sorts { display: flex; gap: 0.4rem; }
    .chip { font: inherit; font-size: 0.85rem; border: 1px solid var(--line-strong); background: var(--card); color: var(--ink);
      border-radius: 999px; padding: 0.3rem 0.8rem; cursor: pointer; }
    .chip.on { background: var(--brand-soft); border-color: var(--brand); color: var(--brand); font-weight: 600; }
    .legend { display: flex; gap: 0.8rem; flex-wrap: wrap; font-size: 0.8rem; color: var(--ink-soft); }
    .legend span { display: inline-flex; align-items: center; gap: 0.3rem; }
    .sw { width: 0.85rem; height: 0.85rem; border-radius: 3px; display: inline-block; border: 1px solid currentColor; }
    .heat-scroll { overflow-x: auto; border: 1px solid var(--line); border-radius: var(--radius-sm); }
    .heat { border-collapse: separate; border-spacing: 0; width: 100%; font-size: 0.88rem; }
    .heat th, .heat td { border-bottom: 1px solid var(--line); padding: 0; }
    .name-col { position: sticky; inset-inline-start: 0; z-index: 1; background: var(--card); text-align: start;
      min-width: 9rem; max-width: 13rem; border-inline-end: 1px solid var(--line); }
    thead th { background: var(--raised); vertical-align: bottom; }
    thead .name-col { background: var(--raised); padding: 0.5rem 0.7rem; font-weight: 600; }
    .topic-col button { display: grid; gap: 0.25rem; justify-items: center; width: 100%; min-width: 4.6rem; max-width: 8rem;
      padding: 0.5rem 0.4rem; font: inherit; color: var(--ink); background: none; border: none; cursor: pointer; }
    .topic-col.sorted { box-shadow: inset 0 -3px 0 var(--brand); }
    .topic-name { font-weight: 600; font-size: 0.8rem; line-height: 1.2; overflow-wrap: break-word; }
    .topic-avg { font-size: 0.75rem; border-radius: 999px; padding: 0 0.45rem; }
    .avg-col, .avg { text-align: center; padding: 0.5rem 0.6rem; font-weight: 600; white-space: nowrap; }
    .name { font: inherit; color: var(--brand); background: none; border: none; cursor: pointer; text-align: start;
      padding: 0.5rem 0.7rem; width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    tr.picked .name-col { box-shadow: inset 3px 0 0 var(--brand); }
    .cell { text-align: center; font-variant-numeric: tabular-nums; font-weight: 600; height: 2.4rem;
      border-inline-end: 2px solid var(--card); }
    .lvl-Weak { background: var(--danger-bg); color: var(--danger); }
    .lvl-Shaky { background: var(--warn-bg); color: var(--warn); }
    .lvl-Solid { background: var(--ok-bg); color: var(--ok); }
    .lvl-Mastered { background: color-mix(in srgb, var(--ok) 34%, var(--card)); color: var(--ink); }
    .none { background: var(--raised); color: var(--ink-faint); }

    .detail-head { display: flex; justify-content: space-between; align-items: center; gap: 0.6rem; margin-bottom: 0.5rem; }
    .detail-head h3 { margin: 0; }
    .topic-line { display: grid; grid-template-columns: 5.5rem minmax(6rem, 12rem) minmax(4rem, 1fr) 3rem; gap: 0.3rem 0.7rem;
      align-items: center; padding: 0.55rem 0; border-bottom: 1px solid var(--line); }
    .tl-meta { grid-column: 2 / -1; font-size: 0.8rem; }
    .tl-score { text-align: end; font-weight: 700; }
    .bar { height: 0.5rem; background: var(--raised); border-radius: 999px; overflow: hidden; }
    .bar span { display: block; height: 100%; }
    .bar .lvl-Weak { background: var(--danger); } .bar .lvl-Shaky { background: var(--warn); }
    .bar .lvl-Solid, .bar .lvl-Mastered { background: var(--ok); }
    .badge { justify-self: start; }
    .up { color: var(--ok); font-weight: 600; } .down { color: var(--danger); font-weight: 600; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .rm-head { margin: 1rem 0 0.3rem; } .rm { margin: 0.2rem 0; font-size: 0.85rem; }
    @media (max-width: 560px) {
      .topic-line { grid-template-columns: 1fr 3rem; }
      .topic-line .badge, .tl-name { grid-column: 1; } .bar { grid-column: 1 / -1; grid-row: 3; }
      .tl-meta { grid-column: 1 / -1; }
    }
  `,
})
export class GroupMasteryPage {
  readonly id = input.required<string>();

  private readonly api = inject(MasteryApi);
  protected readonly i18n = inject(I18n);

  protected readonly levels: MasteryLevel[] = ['Weak', 'Shaky', 'Solid', 'Mastered'];
  protected readonly map = signal<GroupMastery | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly sort = signal<HeatSort>('needs');
  protected readonly picked = signal<string | null>(null);
  protected readonly detail = signal<StudentMastery | null>(null);
  private readonly rematchApi = inject(RematchApi);
  protected readonly rematchHistory = signal<RematchHistoryItem[]>([]);
  protected readonly reportsOpen = signal(false);

  protected readonly reteach = computed(() => reteachTopics(this.map()?.topics ?? []));
  protected readonly rows = computed(() => {
    const map = this.map();
    if (!map) return [];
    return sortRows(buildRows(map), this.sort(), map.topics, (row) => this.nameOf(row));
  });

  constructor() {
    effect(() => {
      const groupId = this.id();
      this.map.set(null);
      this.error.set(null);
      this.pick(null);
      this.api.group(groupId).subscribe({
        next: (map) => this.map.set(map),
        error: () => this.error.set(this.i18n.t('mastery.loadFailed')),
      });
    });
  }

  protected nameOf(row: HeatRow): string {
    return this.i18n.name(row.student.studentName, row.student.studentNameAr);
  }

  protected levelOf(score: number): MasteryLevel {
    return levelOfAverage(score);
  }

  /** "5 of 12 students are weak or shaky". */
  protected struggling(topic: GroupTopicSummary): string {
    return this.i18n.t('mastery.struggling')
      .replace('{n}', String(topic.weakCount + topic.shakyCount))
      .replace('{total}', String(topic.assessedCount));
  }

  protected sortBy(sort: HeatSort): void {
    this.sort.set(sort);
  }

  /** Opens (or, with null or the same student, closes) a student's own topic list. */
  protected pick(row: HeatRow | null): void {
    const studentId = row?.student.studentId ?? null;
    if (studentId === null || studentId === this.picked()) {
      this.picked.set(null);
      this.detail.set(null);
      return;
    }
    this.picked.set(studentId);
    this.detail.set(null);
    this.rematchHistory.set([]);
    this.rematchApi.studentHistory(studentId, this.map()?.courseId).subscribe({
      next: (rounds) => {
        if (this.picked() === studentId) this.rematchHistory.set(rounds.slice(0, 5));
      },
    });
    this.api.student(studentId, this.map()?.courseId).subscribe({
      next: (detail) => {
        if (this.picked() === studentId) this.detail.set(detail);
      },
      // A failed drill-down only closes the panel; the heatmap stays.
      error: () => {
        if (this.picked() === studentId) this.picked.set(null);
      },
    });
  }
}
