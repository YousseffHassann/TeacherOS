import { DatePipe } from '@angular/common';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { ArenaApi } from '../core/arena.api';
import { BADGE_ICONS, StudentXp } from '../core/arena.models';
import { TPipe } from '../core/i18n';

/**
 * A parent's view of one child's Arena league: level, XP, the latest game's placement and
 * earned badges. Positive news next to the attendance and payment numbers.
 */
@Component({
  selector: 'app-arena-child-card',
  imports: [DatePipe, TPipe],
  template: `
    @if (xp(); as x) {
      <div class="arena-card">
        <div class="lvl">{{ x.level }}</div>
        <div class="body">
          <div class="head">
            <strong>🏟️ {{ 'arena.title' | t }}</strong>
            <span class="muted small">{{ 'arena.level' | t }} {{ x.level }} · {{ x.totalXp }} XP · {{ x.arenasPlayed }} {{ 'arena.gamesPlayed' | t }}</span>
          </div>
          @if (x.history[0]; as last) {
            <div class="last">
              {{ last.rank <= 3 ? ['🥇','🥈','🥉'][last.rank - 1] : '🎮' }}
              {{ 'arena.lastGame' | t }} <strong>{{ last.title }}</strong>: <span dir="ltr">#{{ last.rank }} / {{ last.players }} · {{ last.correctCount }}/{{ last.questionCount }}</span> · <span class="xp" dir="ltr">+{{ last.xpAwarded }} XP</span>
              <span class="muted small">({{ last.finishedAtUtc | date: 'mediumDate' }})</span>
            </div>
          } @else {
            <div class="muted small">{{ 'arena.noHistoryChild' | t }}</div>
          }
          @if (x.badges.length > 0) {
            <div class="badges">
              @for (b of x.badges; track b.code) {
                <span class="b" [title]="'arena.badge.' + b.code + '.hint' | t">{{ icons[b.code] }} {{ 'arena.badge.' + b.code | t }}</span>
              }
            </div>
          }
          @for (r of x.groupRanks; track r.groupId) {
            <div class="small muted">🏆 {{ r.groupName }}: #{{ r.rank }} {{ 'common.of' | t }} {{ r.members }}</div>
          }
        </div>
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .arena-card { display: flex; gap: 0.9rem; margin-top: 1rem; padding: 0.8rem 1rem; border-radius: var(--radius-sm); background: var(--brand-soft); border: 1px solid transparent; }
    .lvl { width: 3rem; height: 3rem; border-radius: 50%; background: linear-gradient(135deg, var(--brand), var(--brand-2)); color: var(--on-brand); font-weight: 900; font-size: 1.4rem; display: flex; align-items: center; justify-content: center; flex: none; }
    .body { flex: 1; display: grid; gap: 0.3rem; }
    .head { display: flex; flex-wrap: wrap; gap: 0.6rem; align-items: baseline; }
    .small { font-size: 0.8rem; }
    .xp { color: var(--ok); font-weight: 700; }
    .badges { display: flex; flex-wrap: wrap; gap: 0.35rem; }
    .b { background: var(--card); border: 1px solid var(--line); border-radius: 999px; padding: 0.15rem 0.6rem; font-size: 0.78rem; font-weight: 600; }
  `,
})
export class ArenaChildCard {
  readonly studentId = input.required<string>();
  private readonly api = inject(ArenaApi);
  protected readonly icons = BADGE_ICONS;
  protected readonly xp = signal<StudentXp | null>(null);

  constructor() {
    effect(() => {
      const id = this.studentId();
      this.api.studentXp(id).subscribe({ next: (x) => this.xp.set(x), error: () => this.xp.set(null) });
    });
  }
}
