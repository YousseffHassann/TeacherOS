import { ResponsiveTable } from '../../core/responsive-table';
import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ArenaApi } from '../../core/arena.api';
import { ArenaResults, OPTION_STYLES } from '../../core/arena.models';
import { I18n, TPipe } from '../../core/i18n';
import { MathText } from '../science/math-text';

/** What the class did and did not get: per-question accuracy, the hardest question, and the final board. */
@Component({
  selector: 'app-arena-results',
  imports: [ResponsiveTable, RouterLink, DatePipe, TPipe, MathText],
  template: `
    @if (results(); as r) {
      <div class="page-head">
        <div>
          <a routerLink="/arena" class="muted">← {{ 'arena.title' | t }}</a>
          <h1>📊 {{ r.title }}</h1>
          <p class="muted">{{ r.courseTitle }}{{ r.groupName ? ' — ' + r.groupName : '' }} · {{ r.finishedAtUtc ? (r.finishedAtUtc | date: 'medium') : ('arena.status.' + r.status | t) }}</p>
        </div>
        @if (r.status !== 'Finished') {
          <a class="btn" [routerLink]="['/arena', r.id, 'host']">● {{ 'arena.resume' | t }}</a>
        }
      </div>

      <div class="stats">
        <div class="card stat"><div class="v">{{ r.playerCount }}</div><div class="muted">{{ 'arena.players' | t }}</div></div>
        <div class="card stat"><div class="v">{{ r.questions.length }}</div><div class="muted">{{ 'exams.questions' | t }}</div></div>
        <div class="card stat"><div class="v" [class.ok]="(r.classAccuracyPercent ?? 0) >= 70" [class.warn]="(r.classAccuracyPercent ?? 0) < 50">{{ r.classAccuracyPercent !== null ? r.classAccuracyPercent + '%' : '—' }}</div><div class="muted">{{ 'arena.classAccuracy' | t }}</div></div>
        @if (hardest(); as h) {
          <div class="card stat wide"><div class="v small">⚠️ <app-math-text [text]="h.text" /></div><div class="muted">{{ 'arena.hardest' | t }} · {{ h.accuracyPercent }}%</div></div>
        }
      </div>

      <div class="card">
        <h2>{{ 'arena.byQuestion' | t }}</h2>
        <div class="qs">
          @for (q of r.questions; track q.id) {
            <div class="q">
              <div class="q-head">
                <span class="num">{{ q.sortOrder + 1 }}</span>
                <app-math-text class="text" [text]="q.text" />
                <span class="acc" [class.ok]="q.accuracyPercent >= 70" [class.warn]="q.accuracyPercent < 50">{{ q.accuracyPercent }}%</span>
              </div>
              <div class="bars">
                @for (d of q.distribution; track d.optionId; let i = $index) {
                  <div class="bar-row" [class.correct]="d.isCorrect">
                    <span class="shape" [style.background]="styles[i].color">{{ styles[i].shape }}</span>
                    <app-math-text class="label" [text]="d.text" />
                    <div class="bar"><div class="fill" [style.width.%]="pct(d.count, r.playerCount)" [style.background]="d.isCorrect ? 'var(--ok)' : styles[i].color"></div></div>
                    <span class="n">{{ d.count }}</span>
                  </div>
                }
              </div>
              <div class="muted tiny">{{ q.answered }}/{{ r.playerCount }} {{ 'arena.answered' | t }}@if (q.fastestCorrectMs !== null) { · ⚡ {{ (q.fastestCorrectMs / 1000).toFixed(1) }}s }</div>
            </div>
          }
        </div>
      </div>

      <div class="card">
        <h2>🏆 {{ 'arena.leaderboard' | t }}</h2>
        <table appResponsiveTable class="table">
          <thead><tr><th>#</th><th>{{ 'common.name' | t }}</th><th>{{ 'arena.score' | t }}</th><th>{{ 'arena.correct' | t }}</th><th>{{ 'arena.bestStreak' | t }}</th><th>XP</th></tr></thead>
          <tbody>
            @for (p of r.leaderboard; track p.id) {
              <tr>
                <td>{{ p.rank <= 3 ? ['🥇','🥈','🥉'][p.rank - 1] : p.rank }}</td>
                <td>{{ i18n.name(p.name, p.nameAr) }}</td>
                <td><strong>{{ p.score }}</strong></td>
                <td>{{ p.correctCount }}/{{ r.questions.length }}</td>
                <td>{{ p.streak }}</td>
                <td class="xp">+{{ p.xpAwarded ?? 0 }}</td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted">{{ 'arena.noPlayers' | t }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 150px), 1fr)); gap: 0.8rem; margin-bottom: 1rem; }
    .stat .v { font-size: 2rem; font-weight: 800; }
    .stat .v.small { font-size: 1.05rem; }
    .stat .v.ok { color: var(--ok); }
    .stat .v.warn { color: var(--danger); }
    .stat.wide { grid-column: span 2; }
    .card + .card { margin-top: 1rem; }
    .qs { display: grid; gap: 1rem; }
    .q { border: 1px solid var(--line); border-radius: var(--radius-sm); padding: 0.8rem 1rem; }
    .q-head { display: flex; align-items: center; gap: 0.7rem; margin-bottom: 0.5rem; }
    .num { width: 1.8rem; height: 1.8rem; border-radius: 50%; background: var(--brand); color: var(--on-brand); display: inline-flex; align-items: center; justify-content: center; font-weight: 800; flex: none; }
    .text { flex: 1; font-weight: 600; }
    .acc { font-weight: 800; }
    .acc.ok { color: var(--ok); }
    .acc.warn { color: var(--danger); }
    .bars { display: grid; gap: 0.35rem; }
    .bar-row { display: grid; grid-template-columns: 1.8rem 1fr 2fr 2rem; gap: 0.6rem; align-items: center; font-size: 0.9rem; }
    .bar-row.correct .label { font-weight: 700; color: var(--ok); }
    .shape { width: 1.8rem; height: 1.8rem; border-radius: 6px; color: #fff; display: inline-flex; align-items: center; justify-content: center; font-size: 0.85rem; }
    .bar { height: 10px; background: var(--raised); border-radius: 999px; overflow: hidden; }
    .fill { height: 100%; border-radius: 999px; transition: width 0.5s ease; }
    .n { text-align: end; font-weight: 700; }
    .tiny { font-size: 0.8rem; margin-top: 0.4rem; }
    .xp { color: var(--ok); font-weight: 700; }
  `,
})
export class ArenaResultsPage {
  private readonly api = inject(ArenaApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly i18n = inject(I18n);
  protected readonly styles = OPTION_STYLES;
  protected readonly results = signal<ArenaResults | null>(null);
  protected readonly hardest = computed(() => {
    const qs = this.results()?.questions ?? [];
    if (qs.length < 2) return null;
    return [...qs].sort((a, b) => a.accuracyPercent - b.accuracyPercent)[0];
  });

  constructor() {
    const id = this.route.snapshot.paramMap.get('id')!;
    this.api.results(id).subscribe({
      next: (r) => this.results.set(r),
      error: () => this.router.navigate(['/arena']),
    });
  }

  pct(count: number, total: number): number {
    return total === 0 ? 0 : Math.round((count / total) * 100);
  }
}
