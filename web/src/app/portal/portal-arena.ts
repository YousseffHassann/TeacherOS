import { StarMap } from '../gamification/star-map';
import { Challenges } from '../gamification/challenges';
import { DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ArenaApi } from '../core/arena.api';
import { ArenaHub } from '../core/arena-hub';
import { BADGE_ICONS, OpenArena, StudentXp, XP_SOURCE_ICONS } from '../core/arena.models';
import { I18n, TPipe } from '../core/i18n';

/**
 * The student's Arena home: join a live game (by code, or one tap on a game already open
 * for their group), then their league card — level, XP progress, badges, rank in each
 * group, and the history of games played.
 */
@Component({
  selector: 'app-portal-arena',
  imports: [Challenges, StarMap, RouterLink, FormsModule, DatePipe, TPipe],
  template: `
    <h1>🏟️ {{ 'arena.title' | t }}</h1>

    <div class="card join">
      <h2>{{ 'arena.joinGame' | t }}</h2>
      @for (o of open(); track o.id) {
        <a class="open-game" [routerLink]="['/portal/arena', o.id]">
          <span class="dot"></span>
          <span class="og-title">{{ o.title }} <span class="muted">· {{ o.courseTitle }}{{ o.groupName ? ' — ' + o.groupName : '' }}</span></span>
          <span class="og-cta">{{ o.joined ? ('arena.rejoin' | t) : ('arena.join' | t) }} →</span>
        </a>
      }
      <form class="code-form" (ngSubmit)="join()">
        <input class="code-input" [(ngModel)]="code" name="code" inputmode="numeric" maxlength="7" [placeholder]="'arena.codePlaceholder' | t" autocomplete="off" />
        <button class="btn" type="submit" [disabled]="busy() || code.replace(nonDigits, '').length !== 6">{{ 'arena.join' | t }}</button>
      </form>
      @if (error()) { <div class="alert alert-danger">{{ error() }}</div> }
      @if (open().length === 0) { <p class="muted small">{{ 'arena.noOpenGames' | t }}</p> }
    </div>

    <app-challenges />
    @if (xp(); as x) {
      <app-star-map [xp]="x" />
      <div class="card league">
        <div class="level-row">
          <div class="level-badge">{{ x.level }}</div>
          <div class="level-info">
            <div class="level-name">{{ 'arena.level' | t }} {{ x.level }} · {{ levelName(x.level) | t }}</div>
            <div class="progress"><div class="fill" [style.width.%]="progress(x)"></div></div>
            <div class="muted small"><bdi dir="ltr">{{ x.totalXp }} XP</bdi> · <bdi>{{ x.nextLevelXp - x.totalXp }} {{ 'arena.toNextLevel' | t }}</bdi></div>
          </div>
        </div>

        <div class="mini-stats">
          <div><strong>{{ x.arenasPlayed }}</strong><span class="muted">{{ 'arena.gamesPlayed' | t }}</span></div>
          <div><strong>{{ x.podiumFinishes }}</strong><span class="muted">{{ 'arena.podiums' | t }}</span></div>
          @for (r of x.groupRanks; track r.groupId) {
            <div><strong>#{{ r.rank }}<span class="of">/{{ r.members }}</span></strong><span class="muted">{{ r.groupName }}</span></div>
          }
        </div>

        <h3>{{ 'arena.badges' | t }}</h3>
        <div class="badges">
          @for (b of allBadges; track b) {
            <div class="badge-tile" [class.earned]="has(x, b)" [title]="'arena.badge.' + b + '.hint' | t">
              <span class="ico">{{ icons[b] }}</span>
              <span class="bname">{{ 'arena.badge.' + b | t }}</span>
              @if (count(x, b) > 1) { <span class="cnt">×{{ count(x, b) }}</span> }
            </div>
          }
        </div>

        @if (x.groupRanks.length > 0) {
          <div class="board-links">
            @for (r of x.groupRanks; track r.groupId) {
              <a class="btn btn-outline" [routerLink]="['/portal/arena/league', r.groupId]">🏆 {{ 'arena.groupLeague' | t }} — {{ r.groupName }}</a>
            }
          </div>
        }
      </div>

      <div class="card">
        <h3>{{ 'arena.history' | t }}</h3>
        @if (x.history.length === 0) {
          <p class="muted">{{ 'arena.noHistory' | t }}</p>
        } @else {
          <ul class="history">
            @for (h of x.history; track h.arenaId) {
              <li>
                <span class="h-rank">{{ h.rank <= 3 ? ['🥇','🥈','🥉'][h.rank - 1] : '#' + h.rank }}</span>
                <span class="h-main">
                  <span class="h-title">{{ h.title }}</span>
                  <span class="muted small"><bdi dir="ltr">{{ h.finishedAtUtc | date: 'mediumDate' }}</bdi> · <bdi dir="ltr">{{ h.correctCount }}/{{ h.questionCount }}</bdi> · <bdi dir="ltr">#{{ h.rank }}</bdi> {{ 'common.of' | t }} {{ h.players }}</span>
                </span>
                <span class="h-xp" dir="ltr">+{{ h.xpAwarded }} XP</span>
              </li>
            }
          </ul>
        }
        @if (x.recent.length > 0) {
          <h3 class="recent-h">{{ 'arena.recentXp' | t }}</h3>
          <ul class="recent">
            @for (e of x.recent; track $index) {
              <li><span>{{ sourceIcons[e.source] }} {{ 'arena.xp.' + e.source | t }} @if (e.label) { <span class="muted">· {{ e.label }}</span> }</span><strong>+{{ e.points }}</strong></li>
            }
          </ul>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .card + .card { margin-top: 1rem; }
    .join h2 { margin-bottom: 0.6rem; }
    .open-game { display: flex; align-items: center; gap: 0.7rem; padding: 0.8rem 1rem; border-radius: var(--radius-sm); background: var(--ok-bg); color: var(--ink); margin-bottom: 0.6rem; border: 1px solid transparent; }
    .open-game:hover { border-color: var(--ok); }
    .dot { width: 10px; height: 10px; border-radius: 50%; background: var(--ok); animation: blink 1.2s ease-in-out infinite; flex: none; }
    .og-title { flex: 1; font-weight: 700; }
    .og-cta { font-weight: 700; color: var(--ok); }
    .code-form { display: flex; gap: 0.6rem; }
    .code-input { flex: 1; border: 2px solid var(--line-strong); border-radius: var(--radius-sm); padding: 0.6rem 0.9rem; font-size: 1.4rem; font-weight: 800; letter-spacing: 0.25em; text-align: center; background: var(--card); color: var(--ink); font-family: inherit; min-width: 0; }
    .code-input:focus { outline: none; border-color: var(--brand); box-shadow: 0 0 0 3px var(--brand-ring); }
    .small { font-size: 0.85rem; }
    .level-row { display: flex; align-items: center; gap: 1rem; }
    .level-badge { width: 4.2rem; height: 4.2rem; border-radius: 50%; background: linear-gradient(135deg, var(--brand), var(--brand-2)); color: var(--on-brand); font-size: 1.9rem; font-weight: 900; display: flex; align-items: center; justify-content: center; box-shadow: var(--shadow-2); flex: none; }
    .level-info { flex: 1; }
    .level-name { font-weight: 800; margin-bottom: 0.3rem; }
    .progress { height: 10px; background: var(--raised); border-radius: 999px; overflow: hidden; }
    .fill { height: 100%; background: linear-gradient(90deg, var(--brand), var(--brand-2)); transition: width 0.6s ease; }
    .mini-stats { display: flex; flex-wrap: wrap; gap: 0.6rem; margin: 1rem 0; }
    .mini-stats div { display: flex; flex-direction: column; background: var(--raised); border-radius: var(--radius-sm); padding: 0.5rem 0.9rem; min-width: 6rem; }
    .mini-stats strong { font-size: 1.3rem; }
    .of { font-size: 0.85rem; color: var(--ink-soft); font-weight: 600; }
    .badges { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 96px), 1fr)); gap: 0.5rem; }
    .badge-tile { display: flex; flex-direction: column; align-items: center; gap: 0.2rem; padding: 0.6rem 0.3rem; border-radius: var(--radius-sm); background: var(--raised); opacity: 0.4; filter: grayscale(1); text-align: center; position: relative; }
    .badge-tile.earned { opacity: 1; filter: none; background: var(--brand-soft); }
    .ico { font-size: 1.7rem; }
    .bname { font-size: 0.75rem; font-weight: 700; }
    .cnt { position: absolute; top: 0.3rem; inset-inline-end: 0.4rem; font-size: 0.7rem; font-weight: 800; color: var(--brand); }
    .board-links { display: flex; flex-wrap: wrap; gap: 0.5rem; margin-top: 1rem; }
    .history, .recent { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.4rem; }
    .history li { display: flex; align-items: center; gap: 0.8rem; padding: 0.55rem 0.7rem; background: var(--raised); border-radius: var(--radius-sm); }
    .h-rank { font-weight: 800; min-width: 2rem; }
    .h-main { flex: 1; display: flex; flex-direction: column; }
    .h-title { font-weight: 700; }
    .h-xp { color: var(--ok); font-weight: 800; }
    .recent-h { margin-top: 1rem; }
    .recent li { display: flex; justify-content: space-between; padding: 0.3rem 0.2rem; border-bottom: 1px solid var(--line); font-size: 0.9rem; }
    @keyframes blink { 0%, 100% { opacity: 0.35; } 50% { opacity: 1; } }
  `,
})
export class PortalArenaPage {
  private readonly api = inject(ArenaApi);
  private readonly hub = inject(ArenaHub);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly i18n = inject(I18n);

  protected readonly icons = BADGE_ICONS;
  protected readonly sourceIcons = XP_SOURCE_ICONS;
  protected readonly allBadges = ['rookie', 'podium', 'champion', 'perfect', 'on_fire', 'lightning', 'veteran', 'practice'] as const;
  protected readonly nonDigits = /\D/g;
  protected readonly open = signal<OpenArena[]>([]);
  protected readonly xp = signal<StudentXp | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected code = '';

  constructor() {
    this.refresh();
    // A game opening for my group shows up here without a reload.
    this.hub.start();
    const sub = this.hub.events.subscribe((e) => {
      if (e.kind === 'lobby' || e.kind === 'finished') this.api.myOpen().subscribe((o) => this.open.set(o));
    });
    this.destroyRef.onDestroy(() => sub.unsubscribe());
  }

  private refresh(): void {
    this.api.myOpen().subscribe((o) => this.open.set(o));
    this.api.myXp().subscribe((x) => this.xp.set(x));
  }

  join(): void {
    const code = this.code.replace(this.nonDigits, '');
    if (code.length !== 6) return;
    this.busy.set(true);
    this.error.set(null);
    this.api.join(code).subscribe({
      next: (s) => this.router.navigate(['/portal/arena', s.id]),
      error: (e) => {
        this.busy.set(false);
        this.error.set(e?.status === 404 ? this.i18n.t('arena.codeNotFound') : (e?.error?.detail ?? this.i18n.t('common.error')));
      },
    });
  }

  progress(x: StudentXp): number {
    const span = x.nextLevelXp - x.levelFloorXp;
    return span <= 0 ? 100 : Math.round(((x.totalXp - x.levelFloorXp) / span) * 100);
  }

  levelName(level: number): string {
    const names = ['rookie', 'challenger', 'scholar', 'expert', 'master', 'champion', 'legend'];
    return 'arena.lvl.' + names[Math.min(level, names.length) - 1];
  }

  has(x: StudentXp, code: string): boolean {
    return x.badges.some((b) => b.code === code);
  }

  count(x: StudentXp, code: string): number {
    return x.badges.find((b) => b.code === code)?.count ?? 0;
  }
}
