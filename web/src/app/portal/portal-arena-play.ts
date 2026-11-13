import { Component, DestroyRef, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ArenaApi } from '../core/arena.api';
import { ArenaHub } from '../core/arena-hub';
import { ArenaFinal, ArenaLiveQuestion, ArenaPlayer, ArenaReveal, ArenaState, ArenaStatus, OPTION_STYLES } from '../core/arena.models';
import { I18n, TPipe } from '../core/i18n';
import { MathText } from '../features/science/math-text';

/**
 * The phone screen. Four big tiles, one tap, then wait for the projector: correctness is
 * only pushed at reveal, so nobody can read the answer off a neighbour's phone. Every
 * state is rebuildable from `GET state`, which runs on load and after every reconnect.
 */
@Component({
  selector: 'app-portal-arena-play',
  imports: [RouterLink, TPipe, MathText],
  template: `
    @if (state(); as s) {
      <div class="play">
        <header class="top">
          <a routerLink="/portal/arena" class="back">✕</a>
          <span class="t">{{ s.title }}</span>
          @if (me(); as m) { <span class="score">{{ m.score }}</span> }
        </header>

        @switch (s.status) {
          @case ('Lobby') {
            <section class="center">
              <div class="pulse">🎮</div>
              <h2>{{ 'arena.youreIn' | t }}</h2>
              <p class="muted">{{ 'arena.waitHost' | t }}</p>
              <p class="muted small">{{ players().length }} {{ 'arena.playersJoined' | t }}</p>
            </section>
          }

          @case ('Question') {
            @if (question(); as q) {
              <section class="q">
                <div class="q-meta">
                  <span>{{ q.index + 1 }} / {{ q.total }}</span>
                  <span class="timer" [class.urgent]="secondsLeft() <= 5">{{ secondsLeft() }}</span>
                </div>
                <div class="timebar"><div class="fill" [style.width.%]="timePercent()"></div></div>
                <p class="q-text"><app-math-text [text]="q.text" /></p>
                @if (answered()) {
                  <div class="locked">
                    <div class="lock">🔒</div>
                    <h3>{{ 'arena.answerLocked' | t }}</h3>
                    <p class="muted">{{ 'arena.waitReveal' | t }}</p>
                  </div>
                } @else if (secondsLeft() === 0) {
                  <div class="locked"><div class="lock">⏰</div><h3>{{ 'arena.timeUp' | t }}</h3></div>
                } @else {
                  <div class="tiles">
                    @for (o of q.options; track o.id; let i = $index) {
                      <button class="tile" [style.--opt]="styles[i].color" (click)="answer(o.id)" [disabled]="sending()">
                        <span class="shape">{{ styles[i].shape }}</span>
                        <app-math-text class="txt" [text]="o.text" />
                      </button>
                    }
                  </div>
                }
              </section>
            }
          }

          @case ('Reveal') {
            @if (reveal(); as r) {
              <section class="center result" [class.good]="mine()?.lastCorrect === true" [class.bad]="mine()?.lastCorrect === false" [class.none]="mine()?.lastCorrect == null">
                @if (mine()?.lastCorrect === true) {
                  <div class="big">🎉</div>
                  <h2>{{ 'arena.correct' | t }}</h2>
                  <div class="points" dir="ltr">+{{ mine()?.lastPoints ?? 0 }}</div>
                  @if ((mine()?.streak ?? 0) >= 3) { <div class="streak">🔥 {{ mine()?.streak }} {{ 'arena.inARow' | t }}</div> }
                } @else if (mine()?.lastCorrect === false) {
                  <div class="big">😅</div>
                  <h2>{{ 'arena.wrong' | t }}</h2>
                  <p class="muted">{{ 'arena.correctWas' | t }} <strong>{{ correctText(r) }}</strong></p>
                } @else {
                  <div class="big">💤</div>
                  <h2>{{ 'arena.noAnswer' | t }}</h2>
                  <p class="muted">{{ 'arena.correctWas' | t }} <strong>{{ correctText(r) }}</strong></p>
                }
                @if (r.explanation) { <p class="explain">💡 {{ r.explanation }}</p> }
                @if (mine(); as m) {
                  <div class="rank-pill">#{{ m.rank }} · {{ m.score }} {{ 'arena.pts' | t }}</div>
                }
              </section>
            }
          }

          @case ('Finished') {
            @if (final(); as f) {
              <section class="center final">
                @if (mine(); as m) {
                  <div class="big">{{ m.rank === 1 ? '🥇' : m.rank === 2 ? '🥈' : m.rank === 3 ? '🥉' : '🏁' }}</div>
                  <h2>{{ m.rank <= 3 ? ('arena.podiumYou' | t) : ('arena.gameOver' | t) }}</h2>
                  <div class="rank-big" dir="ltr">#{{ m.rank }} <span class="of">/ {{ f.leaderboard.length }}</span></div>
                  <div class="muted">{{ m.correctCount }}/{{ f.questionCount }} {{ 'arena.correctLower' | t }} · {{ m.score }} {{ 'arena.pts' | t }}</div>
                  <div class="xp-earned" dir="ltr">+{{ m.xpAwarded ?? 0 }} XP</div>
                  @if (myAwards().length > 0) {
                    <div class="awards">
                      @for (a of myAwards(); track $index) {
                        <span class="award">{{ 'arena.xp.' + a.source | t }} +{{ a.points }}</span>
                      }
                    </div>
                  }
                }
                <ol class="board">
                  @for (p of f.leaderboard.slice(0, 5); track p.id) {
                    <li [class.me]="p.id === me()?.id"><span>{{ p.rank }}</span><span class="n">{{ i18n.name(p.name, p.nameAr) }}</span><strong>{{ p.score }}</strong></li>
                  }
                </ol>
                <a class="btn" routerLink="/portal/arena">{{ 'arena.backToLeague' | t }}</a>
              </section>
            }
          }

          @default {
            <section class="center"><p class="muted">{{ 'arena.notOpen' | t }}</p></section>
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
    .play { position: fixed; inset: 0; z-index: 50; background: var(--bg); display: flex; flex-direction: column; overflow: auto; }
    .top { display: flex; align-items: center; gap: 0.8rem; padding: 0.7rem 1rem; background: var(--card); border-bottom: 1px solid var(--line); }
    .back { width: 2rem; height: 2rem; border-radius: 50%; border: 1px solid var(--line-strong); display: inline-flex; align-items: center; justify-content: center; color: var(--ink); }
    .t { flex: 1; font-weight: 700; }
    .score { font-weight: 900; color: var(--brand); font-size: 1.1rem; }
    .center { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; text-align: center; padding: 2rem 1.5rem; gap: 0.6rem; }
    .pulse { font-size: 4rem; animation: pulse 1.4s ease-in-out infinite; }
    .small { font-size: 0.85rem; }
    .q { flex: 1; display: flex; flex-direction: column; padding: 1rem; gap: 0.7rem; }
    .q-meta { display: flex; justify-content: space-between; font-weight: 700; color: var(--ink-soft); }
    .timer { font-size: 1.5rem; font-weight: 900; color: var(--brand); }
    .timer.urgent { color: var(--danger); animation: pulse 0.6s ease-in-out infinite; }
    .timebar { height: 8px; border-radius: 999px; background: var(--raised); overflow: hidden; }
    .fill { height: 100%; background: var(--brand); transition: width 0.25s linear; }
    .q-text { font-size: 1.2rem; font-weight: 700; text-align: center; margin: 0.3rem 0; }
    .tiles { flex: 1; display: grid; grid-template-columns: 1fr 1fr; grid-auto-rows: minmax(7rem, 1fr); gap: 0.7rem; }
    .tile { border: none; border-radius: 18px; background: var(--opt); color: #fff; font-size: 1.05rem; font-weight: 700; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 0.4rem; padding: 0.8rem; cursor: pointer; box-shadow: var(--shadow-1); transition: transform 0.1s ease; font-family: inherit; }
    .tile:active { transform: scale(0.96); }
    .tile:disabled { opacity: 0.6; }
    .tile .shape { font-size: 1.8rem; }
    .locked { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; text-align: center; }
    .lock { font-size: 3.5rem; }
    .result.good { background: var(--ok-bg); }
    .result.bad { background: var(--danger-bg); }
    .big { font-size: 4rem; animation: pop 0.4s ease both; }
    .points { font-size: 3rem; font-weight: 900; color: var(--ok); animation: pop 0.5s ease 0.15s both; }
    .streak { font-weight: 800; color: var(--warn); font-size: 1.1rem; }
    .explain { background: var(--card); border: 1px solid var(--line); border-radius: var(--radius); padding: 0.7rem 1rem; margin: 0.4rem 0 0; }
    .rank-pill { margin-top: 0.8rem; border-radius: 999px; background: var(--card); border: 1px solid var(--line); padding: 0.4rem 1rem; font-weight: 800; }
    .rank-big { font-size: 3rem; font-weight: 900; color: var(--brand); line-height: 1; white-space: nowrap; }
    .of { font-size: 1.2rem; color: var(--ink-soft); font-weight: 600; }
    .xp-earned { font-size: 1.6rem; font-weight: 900; color: var(--ok); margin-top: 0.4rem; animation: pop 0.5s ease 0.3s both; }
    .awards { display: flex; flex-wrap: wrap; gap: 0.4rem; justify-content: center; }
    .award { background: var(--brand-soft); color: var(--brand); border-radius: 999px; padding: 0.25rem 0.7rem; font-size: 0.82rem; font-weight: 700; }
    .board { list-style: none; margin: 1rem 0; padding: 0; width: 100%; max-width: 420px; display: grid; gap: 0.35rem; }
    .board li { display: grid; grid-template-columns: 2rem 1fr auto; gap: 0.6rem; align-items: center; background: var(--card); border: 1px solid var(--line); border-radius: 10px; padding: 0.5rem 0.8rem; text-align: start; }
    .board li.me { border-color: var(--brand); background: var(--brand-soft); }
    .n { font-weight: 600; }
    .toast { position: fixed; bottom: 1rem; inset-inline-start: 50%; transform: translateX(-50%); background: var(--danger); color: var(--on-danger); padding: 0.5rem 1rem; border-radius: 999px; font-weight: 600; }
    @keyframes pop { from { transform: scale(0.5); opacity: 0; } to { transform: scale(1); opacity: 1; } }
    @keyframes pulse { 0%, 100% { transform: scale(1); } 50% { transform: scale(1.12); } }
  `,
})
export class PortalArenaPlayPage {
  private readonly api = inject(ArenaApi);
  private readonly hub = inject(ArenaHub);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly i18n = inject(I18n);

  protected readonly styles = OPTION_STYLES;
  protected readonly state = signal<ArenaState | null>(null);
  protected readonly me = signal<ArenaPlayer | null>(null);
  protected readonly players = signal<ArenaPlayer[]>([]);
  protected readonly question = signal<ArenaLiveQuestion | null>(null);
  protected readonly reveal = signal<ArenaReveal | null>(null);
  protected readonly final = signal<ArenaFinal | null>(null);
  protected readonly answered = signal(false);
  protected readonly sending = signal(false);
  protected readonly secondsLeft = signal(0);
  protected readonly error = signal<string | null>(null);

  /** My row on the latest board (reveal or final), which carries last-question points. */
  protected readonly mine = computed(() => {
    const id = this.me()?.id;
    const board = this.final()?.leaderboard ?? this.reveal()?.leaderboard ?? [];
    return board.find((p) => p.id === id) ?? this.me();
  });
  protected readonly myAwards = computed(() => {
    const sid = this.me()?.studentId;
    return (this.final()?.awards ?? []).filter((a) => a.studentId === sid);
  });
  protected readonly timePercent = computed(() => {
    const q = this.question();
    return q ? Math.max(0, Math.min(100, (this.secondsLeft() / q.timeLimitSeconds) * 100)) : 0;
  });

  private readonly id = this.route.snapshot.paramMap.get('id')!;
  private clockOffsetMs = 0;
  private ticker: ReturnType<typeof setInterval> | null = null;

  constructor() {
    this.hub.start();
    const sub = this.hub.events.subscribe((e) => {
      const s = this.state();
      if (!s || e.data.arenaId !== s.id) return;
      switch (e.kind) {
        case 'lobby':
          this.players.set(e.data.players);
          break;
        case 'question':
          this.setStatus('Question');
          this.question.set(e.data);
          this.reveal.set(null);
          this.answered.set(false);
          this.startTicker();
          break;
        case 'reveal':
          this.setStatus('Reveal');
          this.reveal.set(e.data);
          this.stopTicker();
          this.syncMe(e.data.leaderboard);
          break;
        case 'finished':
          this.setStatus('Finished');
          this.final.set(e.data);
          this.stopTicker();
          this.syncMe(e.data.leaderboard);
          break;
      }
    });
    const recon = this.hub.reconnected.subscribe(() => this.load());
    this.destroyRef.onDestroy(() => { sub.unsubscribe(); recon.unsubscribe(); this.stopTicker(); });
    // Join is idempotent: it seats us if we came straight from a link, else returns state.
    this.api.joinById(this.id).subscribe({
      next: (s) => this.applyState(s),
      error: (e) => {
        this.error.set(e?.error?.detail ?? this.i18n.t('common.error'));
        setTimeout(() => this.router.navigate(['/portal/arena']), 1500);
      },
    });
  }

  private load(): void {
    this.api.state(this.id).subscribe((s) => this.applyState(s));
  }

  private applyState(s: ArenaState): void {
    this.clockOffsetMs = new Date(s.serverTimeUtc).getTime() - Date.now();
    this.state.set(s);
    this.me.set(s.me);
    this.players.set(s.players);
    this.question.set(s.question);
    this.reveal.set(s.reveal);
    this.final.set(s.final);
    this.answered.set(s.myAnswered);
    if (s.status === 'Question') this.startTicker(); else this.stopTicker();
  }

  private syncMe(board: ArenaPlayer[]): void {
    const id = this.me()?.id;
    const row = board.find((p) => p.id === id);
    if (row) this.me.set(row);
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
      this.secondsLeft.set(Math.max(0, Math.ceil((new Date(q.endsAtUtc).getTime() - now) / 1000)));
    };
    tick();
    this.ticker = setInterval(tick, 250);
  }

  private stopTicker(): void {
    if (this.ticker) clearInterval(this.ticker);
    this.ticker = null;
  }

  answer(optionId: string): void {
    const q = this.question();
    if (!q || this.answered() || this.sending()) return;
    this.sending.set(true);
    this.api.answer(this.id, q.id, optionId).subscribe({
      next: (ack) => {
        this.sending.set(false);
        if (ack.accepted || ack.reason === 'duplicate') this.answered.set(true);
        else if (ack.reason === 'late') { this.secondsLeft.set(0); this.stopTicker(); }
        else this.load();
      },
      error: (e) => {
        this.sending.set(false);
        this.error.set(e?.error?.detail ?? this.i18n.t('common.error'));
        setTimeout(() => this.error.set(null), 2500);
      },
    });
  }

  correctText(r: ArenaReveal): string {
    return r.distribution.filter((d) => d.isCorrect).map((d) => d.text).join(', ');
  }
}
