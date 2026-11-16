import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ArenaApi } from '../core/arena.api';
import { GroupLeaderboard } from '../core/arena.models';
import { I18n, TPipe } from '../core/i18n';

/** The student's group league: everyone's XP, with their own row highlighted. */
@Component({
  selector: 'app-portal-arena-league',
  imports: [RouterLink, TPipe],
  template: `
    <a routerLink="/portal/arena" class="muted">← {{ 'arena.title' | t }}</a>
    @if (board(); as b) {
      <h1>🏆 {{ b.groupName }} <span class="muted sub">· {{ b.courseTitle }}</span></h1>
      <div class="card">
        <ol class="board">
          @for (e of b.entries; track e.studentId) {
            <li [class.me]="e.isMe" [class.top]="e.rank <= 3">
              <span class="rank">{{ e.rank <= 3 ? ['🥇','🥈','🥉'][e.rank - 1] : '#' + e.rank }}</span>
              <span class="name">{{ i18n.name(e.name, e.nameAr) }}@if (e.isMe) { <span class="you">{{ 'arena.you' | t }}</span> }</span>
              <span class="lvl muted">{{ 'arena.level' | t }} {{ e.level }}</span>
              <span class="xp">{{ e.xp }} XP</span>
            </li>
          } @empty {
            <li class="muted">{{ 'arena.leagueEmpty' | t }}</li>
          }
        </ol>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .sub { font-size: 1rem; font-weight: 500; }
    .board { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.4rem; }
    .board li { display: grid; grid-template-columns: 2.8rem 1fr auto auto; gap: 0.7rem; align-items: center; padding: 0.55rem 0.8rem; border-radius: var(--radius-sm); background: var(--raised); border: 1px solid transparent; }
    .board li.top { background: var(--brand-soft); }
    .board li.me { border-color: var(--brand); }
    .rank { font-weight: 800; }
    .name { font-weight: 600; }
    .you { margin-inline-start: 0.4rem; font-size: 0.7rem; background: var(--brand); color: var(--on-brand); border-radius: 999px; padding: 0.05rem 0.45rem; }
    .lvl { font-size: 0.85rem; }
    .xp { font-weight: 800; color: var(--brand); }
  `,
})
export class PortalArenaLeaguePage {
  private readonly api = inject(ArenaApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly i18n = inject(I18n);
  protected readonly board = signal<GroupLeaderboard | null>(null);

  constructor() {
    const groupId = this.route.snapshot.paramMap.get('groupId')!;
    this.api.groupLeaderboard(groupId).subscribe({
      next: (b) => this.board.set(b),
      error: () => this.router.navigate(['/portal/arena']),
    });
  }
}
