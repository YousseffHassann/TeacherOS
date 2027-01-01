import { ResponsiveTable } from '../../core/responsive-table';
import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { CoursesApi, GroupsApi } from '../../core/api.services';
import { ArenaApi } from '../../core/arena.api';
import { ArenaListItem, GroupLeaderboard } from '../../core/arena.models';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import { Course, Group } from '../../core/models';

@Component({
  selector: 'app-arena-list',
  imports: [ResponsiveTable, RouterLink, DatePipe, FormsModule, TPipe],
  template: `
    <div class="page-head">
      <div>
        <h1>🏟️ {{ 'arena.title' | t }}</h1>
        <p class="muted lead">{{ 'arena.lead' | t }}</p>
        <a routerLink="/arena/challenges">✦ {{i18n.lang()==='ar'?'مركز التحديات':'Challenge center'}}</a>
      </div>
      <button class="btn" (click)="creating.set(!creating())">{{ 'arena.new' | t }}</button>
    </div>

    @if (creating()) {
      <form class="card create" (ngSubmit)="create()">
        <div class="grid">
          <div class="field">
            <label>{{ 'arena.gameTitle' | t }}</label>
            <input name="title" [(ngModel)]="form.title" required maxlength="150" [placeholder]="'arena.titlePlaceholder' | t" />
          </div>
          <div class="field">
            <label>{{ 'nav.courses' | t }}</label>
            <select name="courseId" [(ngModel)]="form.courseId" (ngModelChange)="courseChanged($event)" required>
              <option value="" disabled>{{ 'arena.pickCourse' | t }}</option>
              @for (c of courses(); track c.id) {
                <option [value]="c.id">{{ c.title }}</option>
              }
            </select>
          </div>
          <div class="field">
            <label>{{ 'nav.groups' | t }}</label>
            <select name="groupId" [(ngModel)]="form.groupId">
              <option value="">{{ 'arena.allGroups' | t }}</option>
              @for (g of courseGroups(); track g.id) {
                <option [value]="g.id">{{ g.name }}</option>
              }
            </select>
          </div>
          <div class="field">
            <label>{{ 'arena.secondsPerQuestion' | t }}</label>
            <input name="seconds" type="number" min="5" max="180" [(ngModel)]="form.defaultTimeLimitSeconds" />
          </div>
        </div>
        @if (error()) { <div class="alert alert-danger">{{ error() }}</div> }
        <div class="actions">
          <button class="btn" type="submit" [disabled]="busy() || !form.title.trim() || !form.courseId">{{ 'arena.createAndBuild' | t }}</button>
          <button class="btn btn-outline" type="button" (click)="creating.set(false)">{{ 'common.cancel' | t }}</button>
        </div>
      </form>
    }

    <div class="card">
      @if (arenas(); as list) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'arena.gameTitle' | t }}</th>
              <th>{{ 'nav.courses' | t }}</th>
              <th>{{ 'arena.code' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th>{{ 'exams.questions' | t }}</th>
              <th>{{ 'arena.players' | t }}</th>
              <th>{{ 'arena.date' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (a of list; track a.id) {
              <tr>
                <td><a [routerLink]="['/arena', a.id]">{{ a.title }}</a></td>
                <td>{{ a.courseTitle }}{{ a.groupName ? ' — ' + a.groupName : '' }}</td>
                <td><code class="code">{{ a.joinCode }}</code></td>
                <td>
                  <span class="badge" [class.badge-ok]="a.status === 'Lobby' || a.status === 'Question' || a.status === 'Reveal'"
                        [class.badge-off]="a.status === 'Draft' || a.status === 'Finished'">
                    {{ 'arena.status.' + a.status | t }}
                  </span>
                </td>
                <td>{{ a.questionCount }}</td>
                <td>{{ a.playerCount }}</td>
                <td>{{ (a.finishedAtUtc ?? a.createdAtUtc) | date: 'medium' }}</td>
                <td class="row-actions">
                  @if (a.status === 'Finished') {
                    <a [routerLink]="['/arena', a.id, 'results']">{{ 'arena.results' | t }}</a>
                  } @else if (a.status === 'Draft') {
                    <a [routerLink]="['/arena', a.id]">{{ 'common.edit' | t }}</a>
                  } @else {
                    <a class="live" [routerLink]="['/arena', a.id, 'host']">● {{ 'arena.resume' | t }}</a>
                  }
                  <button class="link danger" (click)="remove(a)">{{ 'common.delete' | t }}</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="muted">{{ 'arena.empty' | t }}</td></tr>
            }
          </tbody>
        </table>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>

    <section class="card league">
      <div class="page-head">
        <div>
          <h2>🏆 {{ 'arena.league' | t }}</h2>
          <p class="muted">{{ 'arena.leagueHint' | t }}</p>
        </div>
        <select class="group-pick" [ngModel]="leagueGroupId()" (ngModelChange)="loadLeague($event)">
          <option value="">{{ 'arena.pickGroup' | t }}</option>
          @for (g of groups(); track g.id) {
            <option [value]="g.id">{{ g.courseTitle }} — {{ g.name }}</option>
          }
        </select>
      </div>
      @if (league(); as board) {
        <ol class="board">
          @for (e of board.entries; track e.studentId) {
            <li [class.top]="e.rank <= 3">
              <span class="rank">{{ e.rank <= 3 ? ['🥇','🥈','🥉'][e.rank - 1] : '#' + e.rank }}</span>
              <span class="name">{{ i18n.name(e.name, e.nameAr) }}</span>
              <span class="lvl">{{ 'arena.level' | t }} {{ e.level }}</span>
              <span class="xp">{{ e.xp }} XP</span>
            </li>
          } @empty {
            <li class="muted">{{ 'arena.leagueEmpty' | t }}</li>
          }
        </ol>
      } @else if (leagueGroupId()) {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </section>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .lead { margin: 0; max-width: 60ch; }
    .create { margin-bottom: 1rem; }
    .grid { display: grid; grid-template-columns: 2fr 1.4fr 1.4fr 0.8fr; gap: 0.8rem; }
    @media (max-width: 800px) { .grid { grid-template-columns: 1fr 1fr; } }
    .actions { display: flex; gap: 0.6rem; }
    .code { font-size: 1.05rem; font-weight: 700; letter-spacing: 0.15em; color: var(--brand); }
    .row-actions { display: flex; gap: 0.8rem; align-items: center; white-space: nowrap; }
    .live { color: var(--ok); font-weight: 600; }
    .link { background: none; border: none; cursor: pointer; padding: 0; font: inherit; color: var(--brand); }
    .link.danger { color: var(--danger); }
    .league { margin-top: 1rem; }
    .group-pick { border: 1px solid var(--line-strong); border-radius: var(--radius-sm); padding: 0.5rem 0.7rem; background: var(--card); color: var(--ink); font-family: inherit; }
    .board { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.35rem; }
    .board li { display: grid; grid-template-columns: 3rem 1fr auto auto; gap: 0.8rem; align-items: center; padding: 0.55rem 0.8rem; border-radius: var(--radius-sm); background: var(--raised); }
    .board li.top { background: var(--brand-soft); }
    .rank { font-weight: 800; }
    .name { font-weight: 600; }
    .lvl { color: var(--ink-soft); font-size: 0.85rem; }
    .xp { font-weight: 700; color: var(--brand); }
  `,
})
export class ArenaListPage {
  private readonly api = inject(ArenaApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly dialog = inject(DialogService);
  private readonly router = inject(Router);
  protected readonly i18n = inject(I18n);

  protected readonly arenas = signal<ArenaListItem[] | null>(null);
  protected readonly courses = signal<Course[]>([]);
  protected readonly groups = signal<Group[]>([]);
  protected readonly creating = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly league = signal<GroupLeaderboard | null>(null);
  protected readonly leagueGroupId = signal('');
  protected readonly selectedCourseId = signal('');
  protected readonly courseGroups = computed(() => this.groups().filter((g) => g.courseId === this.selectedCourseId()));

  protected form = { title: '', courseId: '', groupId: '', defaultTimeLimitSeconds: 20 };

  constructor() {
    this.load();
    this.coursesApi.list(1, 200).subscribe((r) => this.courses.set(r.items.filter((c) => c.isActive)));
    this.groupsApi.list(1, 500).subscribe((r) => this.groups.set(r.items.filter((g) => g.isActive)));
  }

  load(): void {
    this.api.list().subscribe((list) => this.arenas.set(list));
  }

  courseChanged(courseId: string): void {
    this.selectedCourseId.set(courseId);
    this.form.groupId = '';
  }

  create(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api
      .create({
        title: this.form.title.trim(),
        courseId: this.form.courseId,
        groupId: this.form.groupId || null,
        defaultTimeLimitSeconds: Number(this.form.defaultTimeLimitSeconds) || 20,
      })
      .subscribe({
        next: (arena) => this.router.navigate(['/arena', arena.id]),
        error: (e) => {
          this.busy.set(false);
          this.error.set(e?.error?.detail ?? e?.error?.title ?? this.i18n.t('common.error'));
        },
      });
  }

  async remove(a: ArenaListItem): Promise<void> {
    const ok = await this.dialog.confirm({
      title: this.i18n.t('common.delete'),
      message: `${this.i18n.t('arena.deleteConfirm')} "${a.title}"`,
      danger: true,
    });
    if (!ok) return;
    this.api.delete(a.id).subscribe({
      next: () => this.load(),
      error: (e) => this.dialog.alert({ message: e?.error?.detail ?? this.i18n.t('common.error') }),
    });
  }

  loadLeague(groupId: string): void {
    this.leagueGroupId.set(groupId);
    this.league.set(null);
    if (!groupId) return;
    this.api.groupLeaderboard(groupId).subscribe((b) => this.league.set(b));
  }
}
