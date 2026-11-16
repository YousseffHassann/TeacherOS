import { Component, DestroyRef, HostListener, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ArenaApi } from '../../core/arena.api';
import { ArenaHub } from '../../core/arena-hub';
import { ArenaFinal, ArenaLiveQuestion, ArenaPlayer, ArenaReveal, ArenaState, ArenaStatus, OPTION_STYLES } from '../../core/arena.models';
import { I18n, TPipe } from '../../core/i18n';
import { MathText } from '../science/math-text';

/**
 * The projector screen. One host drives the room with a single big button (Start → Reveal →
 * Next → Finish); the countdown is rendered from the server's deadline (clock offset
 * corrected), auto-reveals at zero or when every player has answered, and every push from
 * the hub is mirrored by a state re-fetch on reconnect so a flaky network never desyncs
 * the class. Space/Enter presses the big button — hands stay on the board.
 */
@Component({
  selector: 'app-arena-host',
  imports: [RouterLink, TPipe, MathText],
  template: `
    @if (state(); as s) {
      <div class="stage" [class.lobby]="s.status === 'Lobby'" [class.finished]="s.status === 'Finished'">
        <header class="bar">
          <a routerLink="/arena" class="exit">✕</a>
          <div class="title">{{ s.title }} <span class="muted">· {{ s.courseTitle }}{{ s.groupName ? ' — ' + s.groupName : '' }}</span></div>
          <div class="code-pill">{{ 'arena.code' | t }} <strong>{{ s.joinCode }}</strong></div>
          <div class="players-pill">👥 {{ players().length }}</div>
        </header>

        @switch (s.status) {
          @case ('Lobby') {
            <section class="lobby-view">
              <div class="join-card">
                <div class="join-hint">{{ 'arena.joinHint' | t }}</div>
                <div class="big-code">{{ s.joinCode }}</div>
                <div class="join-sub">{{ 'arena.joinHint2' | t }}</div>
              </div>
              <div class="roster">
                @for (p of players(); track p.id) {
                  <span class="chip pop">{{ i18n.name(p.name, p.nameAr) }}</span>
                } @empty {
                  <span class="muted waiting">{{ 'arena.waitingPlayers' | t }}</span>
                }
              </div>
              <button class="big-btn" (click)="next()" [disabled]="busy() || players().length === 0">▶ {{ 'arena.start' | t }}</button>
            </section>
          }

          @case ('Question') {
            @if (question(); as q) {
              <section class="q-view">
                <div class="q-meta">
                  <span class="q-index">{{ q.index + 1 }} / {{ q.total }}</span>
                  <span class="answered">{{ answered() }} / {{ players().length }} {{ 'arena.answered' | t }}</span>
                  <span class="timer" [class.urgent]="secondsLeft() <= 5">{{ secondsLeft() }}</span>
                </div>
                <div class="timebar"><div class="fill" [style.width.%]="timePercent()" [class.urgent]="secondsLeft() <= 5"></div></div>
                <h1 class="q-text"><app-math-text [text]="q.text" /></h1>
                <div class="tiles" [class.two]="q.options.length === 2">
                  @for (o of q.options; track o.id; let i = $index) {
                    <div class="tile" [style.--opt]="styles[i].color">
                      <span class="shape">{{ styles[i].shape }}</span>
                      <app-math-text class="txt" [text]="o.text" />
                    </div>
                  }
                </div>
                <button class="big-btn ghost" (click)="revealNow()" [disabled]="busy()">👁 {{ 'arena.revealNow' | t }}</button>
              </section>
            }
          }

          @case ('Reveal') {
            @if (reveal(); as r) {
              <section class="q-view">
                <div class="q-meta">
                  <span class="q-index">{{ r.index + 1 }} / {{ r.total }}</span>
                  <span class="answered">{{ revealAnswered() }} / {{ players().length }} {{ 'arena.answered' | t }}</span>
                </div>
                <h1 class="q-text"><app-math-text [text]="r.text" /></h1>
                <div class="tiles reveal" [class.two]="r.distribution.length === 2">
                  @for (d of r.distribution; track d.optionId; let i = $index) {
                    <div class="tile" [style.--opt]="styles[i].color" [class.correct]="d.isCorrect" [class.dim]="!d.isCorrect">
                      <span class="shape">{{ styles[i].shape }}</span>
                      <app-math-text class="txt" [text]="d.text" />
                      <span class="count">{{ d.count }}</span>
                      <div class="dist" [style.width.%]="distPercent(d.count)"></div>
                      @if (d.isCorrect) { <span class="check">✓</span> }
                    </div>
                  }
                </div>
                @if (r.explanation) { <p class="explanation">💡 {{ r.explanation }}</p> }
                <div class="board-wrap">
                  <h2>🏆 {{ 'arena.leaderboard' | t }}</h2>
                  <ol class="board">
                    @for (p of r.leaderboard.slice(0, 5); track p.id) {
                      <li class="pop">
                        <span class="rank">{{ p.rank }}</span>
                        <span class="name">{{ i18n.name(p.name, p.nameAr) }}</span>
                        @if (p.streak >= 3) { <span class="streak">🔥 {{ p.streak }}</span> }
                        <span class="delta" [class.zero]="!p.lastPoints">+{{ p.lastPoints ?? 0 }}</span>
                        <span class="score">{{ p.score }}</span>
                      </li>
                    }
                  </ol>
                </div>
                <button class="big-btn" (click)="next()" [disabled]="busy()">
                  {{ r.isLast ? ('arena.showPodium' | t) : ('arena.nextQuestion' | t) }} ▶
                </button>
              </section>
            }
          }

          @case ('Finished') {
            @if (final(); as f) {
              <section class="final-view">
                <div class="confetti" aria-hidden="true">
                  @for (c of confetti; track $index) { <i [style.--x]="c.x" [style.--d]="c.d" [style.--c]="c.c"></i> }
                </div>
                <h1 class="final-title">🏆 {{ 'arena.podiumTitle' | t }}</h1>
                <div class="podium">
                  @for (slot of podium(); track slot.place) {
                    <div class="step" [class]="'step p' + slot.place">
                      @if (slot.player; as p) {
                        <div class="medal">{{ ['🥇','🥈','🥉'][slot.place - 1] }}</div>
                        <div class="pname">{{ i18n.name(p.name, p.nameAr) }}</div>
                        <div class="pscore">{{ p.score }}</div>
                        <div class="pxp">+{{ p.xpAwarded ?? 0 }} XP</div>
                      }
                      <div class="block"></div>
                    </div>
                  }
                </div>
                <ol class="board full">
                  @for (p of f.leaderboard; track p.id) {
                    <li>
                      <span class="rank">{{ p.rank }}</span>
                      <span class="name">{{ i18n.name(p.name, p.nameAr) }}</span>
                      <span class="muted">{{ p.correctCount }}/{{ f.questionCount }}</span>
                      <span class="delta">+{{ p.xpAwarded ?? 0 }} XP</span>
                      <span class="score">{{ p.score }}</span>
                    </li>
                  }
                </ol>
                <div class="final-actions">
                  <a class="big-btn ghost" [routerLink]="['/arena', s.id, 'results']">📊 {{ 'arena.results' | t }}</a>
                  <a class="big-btn" routerLink="/arena">{{ 'arena.backToList' | t }}</a>
                </div>
              </section>
            }
          }

          @default {
            <section class="lobby-view">
              <p class="muted">{{ 'arena.notOpen' | t }}</p>
              <button class="big-btn" (click)="open()" [disabled]="busy()">{{ 'arena.openLobby' | t }}</button>
            </section>
          }
        }

        @if (error()) { <div class="toast">{{ error() }}</div> }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; }
    .stage { position: fixed; inset: 0; z-index: 50; background: radial-gradient(1200px 600px at 50% -10%, var(--brand-soft), transparent), var(--bg); color: var(--ink); display: flex; flex-direction: column; overflow: auto; }
    .bar { display: flex; align-items: center; gap: 1rem; padding: 0.8rem 1.2rem; border-bottom: 1px solid var(--line); background: var(--card); }
    .exit { width: 2.2rem; height: 2.2rem; border-radius: 50%; display: inline-flex; align-items: center; justify-content: center; border: 1px solid var(--line-strong); color: var(--ink); }
    .title { flex: 1; font-weight: 700; font-size: 1.05rem; }
    .code-pill, .players-pill { border-radius: 999px; padding: 0.35rem 0.9rem; background: var(--raised); font-weight: 600; }
    .code-pill strong { letter-spacing: 0.2em; color: var(--brand); font-size: 1.1rem; }

    .lobby-view, .q-view, .final-view { flex: 1; display: flex; flex-direction: column; align-items: center; padding: 2rem 1.5rem 3rem; gap: 1.4rem; max-width: 1200px; width: 100%; margin: 0 auto; }
    .join-card { text-align: center; background: var(--card); border: 1px solid var(--line); border-radius: 24px; padding: 2rem 3rem; box-shadow: var(--shadow-2); }
    .join-hint { color: var(--ink-soft); font-weight: 600; }
    .big-code { font-size: clamp(3rem, 12vw, 8rem); font-weight: 900; letter-spacing: 0.25em; color: var(--brand); line-height: 1.1; }
    .join-sub { color: var(--ink-faint); font-size: 0.9rem; }
    .roster { display: flex; flex-wrap: wrap; gap: 0.5rem; justify-content: center; min-height: 3rem; }
    .chip { background: var(--card); border: 1px solid var(--line); border-radius: 999px; padding: 0.4rem 0.9rem; font-weight: 600; box-shadow: var(--shadow-1); }
    .waiting { animation: blink 1.5s ease-in-out infinite; }
    .big-btn { border: none; border-radius: 999px; padding: 0.9rem 2.2rem; font-size: 1.15rem; font-weight: 800; cursor: pointer; background: linear-gradient(135deg, var(--brand), var(--brand-strong)); color: var(--on-brand); box-shadow: var(--shadow-2); transition: transform 0.15s ease, filter 0.15s ease; font-family: inherit; }
    .big-btn:hover:not(:disabled) { transform: translateY(-2px); filter: brightness(1.06); }
    .big-btn:disabled { opacity: 0.5; cursor: not-allowed; }
    .big-btn.ghost { background: var(--card); color: var(--ink); border: 1px solid var(--line-strong); box-shadow: none; }

    .q-meta { width: 100%; display: flex; align-items: center; justify-content: space-between; font-weight: 700; }
    .q-index { color: var(--ink-soft); }
    .timer { font-size: 2rem; font-weight: 900; min-width: 3rem; text-align: center; color: var(--brand); }
    .timer.urgent { color: var(--danger); animation: pulse 0.6s ease-in-out infinite; }
    .timebar { width: 100%; height: 10px; border-radius: 999px; background: var(--raised); overflow: hidden; }
    .timebar .fill { height: 100%; background: var(--brand); transition: width 0.25s linear; }
    .timebar .fill.urgent { background: var(--danger); }
    .q-text { font-size: clamp(1.3rem, 3vw, 2.3rem); text-align: center; margin: 0.4rem 0; max-width: 34ch; line-height: 1.25; }
    .tiles { width: 100%; display: grid; grid-template-columns: 1fr 1fr; gap: 0.9rem; }
    .tiles.two { grid-template-columns: 1fr 1fr; }
    .tile { position: relative; display: flex; align-items: center; gap: 1rem; padding: 1rem 1.3rem; border-radius: 18px; background: var(--opt); color: #fff; font-size: clamp(1rem, 2vw, 1.45rem); font-weight: 700; min-height: 4.6rem; box-shadow: var(--shadow-1); overflow: hidden; transition: opacity 0.3s ease, transform 0.3s ease; }
    .tile .shape { font-size: 1.6rem; width: 2.4rem; text-align: center; flex: none; }
    .tile .txt { position: relative; z-index: 1; flex: 1; }
    .tile.dim { opacity: 0.45; }
    .tile.correct { transform: scale(1.02); box-shadow: 0 0 0 4px var(--ok), var(--shadow-2); }
    .tile .count { position: relative; z-index: 1; font-size: 1.8rem; font-weight: 900; }
    .tile .dist { position: absolute; inset-inline-start: 0; bottom: 0; height: 100%; background: rgba(255,255,255,0.22); transition: width 0.6s ease; }
    .tile .check { position: absolute; top: 0.4rem; inset-inline-end: 0.6rem; font-size: 1.4rem; }
    .explanation { background: var(--card); border: 1px solid var(--line); border-radius: var(--radius); padding: 0.8rem 1.1rem; max-width: 70ch; text-align: center; margin: 0; }
    .board-wrap { width: 100%; max-width: 720px; }
    .board-wrap h2 { text-align: center; }
    .board { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.45rem; width: 100%; }
    .board li { display: grid; grid-template-columns: 2.4rem 1fr auto auto auto; gap: 0.8rem; align-items: center; background: var(--card); border: 1px solid var(--line); border-radius: 12px; padding: 0.6rem 1rem; font-size: 1.05rem; }
    .board li:first-child { border-color: var(--brand); background: var(--brand-soft); }
    .rank { font-weight: 900; color: var(--brand); }
    .name { font-weight: 700; }
    .streak { color: var(--warn); font-weight: 700; }
    .delta { color: var(--ok); font-weight: 800; }
    .delta.zero { color: var(--ink-faint); }
    .score { font-weight: 900; font-variant-numeric: tabular-nums; }
    .board.full { max-width: 720px; }

    .final-title { font-size: clamp(1.8rem, 4vw, 3rem); }
    .podium { display: grid; grid-template-columns: repeat(3, minmax(120px, 200px)); gap: 1rem; align-items: end; justify-content: center; width: 100%; }
    .step { display: flex; flex-direction: column; align-items: center; gap: 0.2rem; animation: rise 0.8s ease both; }
    .step.p1 { order: 2; animation-delay: 0.6s; }
    .step.p2 { order: 1; animation-delay: 0.3s; }
    .step.p3 { order: 3; }
    .medal { font-size: 2.6rem; }
    .pname { font-weight: 800; text-align: center; }
    .pscore { font-weight: 900; font-size: 1.3rem; }
    .pxp { color: var(--ok); font-weight: 700; font-size: 0.9rem; }
    .block { width: 100%; border-radius: 12px 12px 0 0; background: linear-gradient(180deg, var(--brand), var(--brand-strong)); }
    .p1 .block { height: 9rem; }
    .p2 .block { height: 6.5rem; opacity: 0.85; }
    .p3 .block { height: 4.5rem; opacity: 0.7; }
    .final-actions { display: flex; gap: 0.8rem; flex-wrap: wrap; justify-content: center; }
    .confetti { position: absolute; inset: 0; pointer-events: none; overflow: hidden; }
    .confetti i { position: absolute; top: -10px; left: var(--x); width: 10px; height: 14px; background: var(--c); opacity: 0.9; animation: fall 3.2s linear var(--d) infinite; border-radius: 2px; }
    .toast { position: fixed; bottom: 1.2rem; inset-inline-start: 50%; transform: translateX(-50%); background: var(--danger); color: var(--on-danger); padding: 0.6rem 1rem; border-radius: 999px; font-weight: 600; }
    .pop { animation: pop 0.35s ease both; }

    @keyframes pop { from { transform: scale(0.6); opacity: 0; } to { transform: scale(1); opacity: 1; } }
    @keyframes pulse { 0%, 100% { transform: scale(1); } 50% { transform: scale(1.15); } }
    @keyframes blink { 0%, 100% { opacity: 0.4; } 50% { opacity: 1; } }
    @keyframes rise { from { transform: translateY(40px); opacity: 0; } to { transform: none; opacity: 1; } }
    @keyframes fall { to { transform: translateY(110vh) rotate(720deg); } }
    @media (max-width: 640px) { .tiles, .tiles.two { grid-template-columns: 1fr; } .podium { grid-template-columns: repeat(3, 1fr); } }
  `,
})
export class ArenaHostPage {
  private readonly api = inject(ArenaApi);
  private readonly hub = inject(ArenaHub);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly i18n = inject(I18n);

  protected readonly styles = OPTION_STYLES;
  protected readonly state = signal<ArenaState | null>(null);
  protected readonly players = signal<ArenaPlayer[]>([]);
  protected readonly question = signal<ArenaLiveQuestion | null>(null);
  protected readonly reveal = signal<ArenaReveal | null>(null);
  protected readonly final = signal<ArenaFinal | null>(null);
  protected readonly answered = signal(0);
  protected readonly secondsLeft = signal(0);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly confetti = Array.from({ length: 40 }, (_, i) => ({
    x: `${(i * 37) % 100}%`,
    d: `${(i % 10) * 0.3}s`,
    c: ['#d9342b', '#1f6fd1', '#c9930a', '#1e8f4d', '#7b3fbf'][i % 5],
  }));

  protected readonly timePercent = computed(() => {
    const q = this.question();
    if (!q) return 0;
    return Math.max(0, Math.min(100, (this.secondsLeft() / q.timeLimitSeconds) * 100));
  });

  protected readonly podium = computed(() => {
    const board = this.final()?.leaderboard ?? [];
    return [1, 2, 3].map((place) => ({ place, player: board.find((p) => p.rank === place) ?? null }));
  });

  private readonly id = this.route.snapshot.paramMap.get('id')!;
  /** serverNow - clientNow, so the countdown follows the server's deadline. */
  private clockOffsetMs = 0;
  private ticker: ReturnType<typeof setInterval> | null = null;
  private autoRevealed = false;

  constructor() {
    this.hub.start();
    const sub = this.hub.events.subscribe((e) => {
      const s = this.state();
      if (!s) return;
      switch (e.kind) {
        case 'lobby':
          if (e.data.arenaId !== s.id) return;
          this.players.set(e.data.players);
          break;
        case 'question':
          if (e.data.arenaId !== s.id) return;
          this.setStatus('Question');
          this.question.set(e.data);
          this.reveal.set(null);
          this.answered.set(0);
          this.autoRevealed = false;
          this.startTicker();
          break;
        case 'answers':
          if (e.data.arenaId !== s.id || e.data.questionId !== this.question()?.id) return;
          this.answered.set(e.data.answered);
          if (e.data.answered >= e.data.players && e.data.players > 0) this.autoReveal();
          break;
        case 'reveal':
          if (e.data.arenaId !== s.id) return;
          this.setStatus('Reveal');
          this.reveal.set(e.data);
          this.players.set(e.data.leaderboard);
          this.stopTicker();
          break;
        case 'finished':
          if (e.data.arenaId !== s.id) return;
          this.setStatus('Finished');
          this.final.set(e.data);
          this.players.set(e.data.leaderboard);
          this.stopTicker();
          break;
      }
    });
    const recon = this.hub.reconnected.subscribe(() => this.load());
    this.destroyRef.onDestroy(() => {
      sub.unsubscribe();
      recon.unsubscribe();
      this.stopTicker();
    });
    this.load();
  }

  @HostListener('document:keydown', ['$event'])
  onKey(e: KeyboardEvent): void {
    if (e.key !== ' ' && e.key !== 'Enter') return;
    const target = e.target as HTMLElement | null;
    if (target && ['INPUT', 'TEXTAREA', 'BUTTON', 'A'].includes(target.tagName)) return;
    e.preventDefault();
    const s = this.state();
    if (!s || this.busy()) return;
    if (s.status === 'Lobby' && this.players().length > 0) this.next();
    else if (s.status === 'Question') this.revealNow();
    else if (s.status === 'Reveal') this.next();
  }

  private load(): void {
    this.api.state(this.id).subscribe({
      next: (s) => this.applyState(s),
      error: () => this.router.navigate(['/arena']),
    });
  }

  private applyState(s: ArenaState): void {
    this.clockOffsetMs = new Date(s.serverTimeUtc).getTime() - Date.now();
    this.state.set(s);
    this.players.set(s.players);
    this.question.set(s.question);
    this.reveal.set(s.reveal);
    this.final.set(s.final);
    this.answered.set(s.players.filter((p) => p.lastCorrect !== null).length);
    if (s.status === 'Question') { this.autoRevealed = false; this.startTicker(); } else this.stopTicker();
  }

  private setStatus(status: ArenaStatus): void {
    const s = this.state();
    if (s) this.state.set({ ...s, status });
  }

  private startTicker(): void {
    this.stopTicker();
    const tick = () => {
      const q = this.question();
      if (!q) return;
      const now = Date.now() + this.clockOffsetMs;
      const left = Math.max(0, Math.ceil((new Date(q.endsAtUtc).getTime() - now) / 1000));
      this.secondsLeft.set(left);
      if (left === 0) this.autoReveal();
    };
    tick();
    this.ticker = setInterval(tick, 250);
  }

  private stopTicker(): void {
    if (this.ticker) clearInterval(this.ticker);
    this.ticker = null;
  }

  /** Reveal once per question when the clock hits zero or the room is done answering. */
  private autoReveal(): void {
    if (this.autoRevealed || this.state()?.status !== 'Question') return;
    this.autoRevealed = true;
    // A beat so the last answer lands before the tally is computed.
    setTimeout(() => this.revealNow(), 600);
  }

  private run(call: ReturnType<ArenaApi['next']>): void {
    this.busy.set(true);
    this.error.set(null);
    call.subscribe({
      next: (s) => { this.busy.set(false); this.applyState(s); },
      error: (e) => {
        this.busy.set(false);
        this.error.set(e?.error?.detail ?? this.i18n.t('common.error'));
        setTimeout(() => this.error.set(null), 3000);
        this.load();
      },
    });
  }

  open(): void { this.run(this.api.open(this.id)); }
  next(): void { this.run(this.api.next(this.id)); }
  revealNow(): void {
    if (this.state()?.status !== 'Question') return;
    this.run(this.api.reveal(this.id));
  }

  revealAnswered(): number {
    return this.reveal()?.distribution.reduce((a, d) => a + d.count, 0) ?? 0;
  }

  distPercent(count: number): number {
    const total = this.revealAnswered();
    return total === 0 ? 0 : Math.round((count / total) * 100);
  }
}
