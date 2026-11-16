import { DatePipe } from '@angular/common';
import { Component, DestroyRef, ElementRef, computed, effect, inject, input, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AttendanceApi, GroupsApi } from '../../core/api.services';
import { Group, GroupStudent, SessionRosterEntry } from '../../core/models';
import { I18n, TPipe } from '../../core/i18n';
import {
  easeOut,
  pickIndex,
  polar,
  shortLabels,
  sliceAngle,
  sliceColor,
  slicePath,
  sliceUnderPointer,
  targetRotation,
} from './wheel-math';

interface Entry {
  id: string;
  name: string;
}

interface Slice {
  id: string;
  path: string;
  color: string;
  label: string;
  x: number;
  y: number;
  fontSize: number;
  transform: string;
}

interface Pick {
  id: string;
  name: string;
  verdict: string;
  at: Date;
}

interface SavedState {
  picked: string[];
  noRepeat: boolean;
  presentOnly: boolean;
}

const VERDICT_KEYS = ['wheel.v1', 'wheel.v2', 'wheel.v3', 'wheel.v4', 'wheel.v5', 'wheel.v6', 'wheel.v7', 'wheel.v8'];
const SOUND_KEY = 'muthabr.wheel.sound';
const ANNOUNCE_KEY = 'muthabr.wheel.announce';

const CX = 200;
const CY = 200;
const R = 192;

/** Tiny synthesised sound effects — no audio assets, nothing to download. */
class WheelAudio {
  private ctx: AudioContext | null = null;

  /** Must be called from a user gesture; browsers keep contexts suspended until then. */
  unlock(): void {
    if (!this.ctx) {
      const Ctor = window.AudioContext ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
      if (Ctor) this.ctx = new Ctor();
    }
    void this.ctx?.resume();
  }

  /** The ratchet click of the pointer passing a peg. */
  tick(): void {
    const ctx = this.ctx;
    if (!ctx) return;
    const t = ctx.currentTime;
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.type = 'square';
    osc.frequency.setValueAtTime(1700, t);
    osc.frequency.exponentialRampToValueAtTime(500, t + 0.035);
    gain.gain.setValueAtTime(0.07, t);
    gain.gain.exponentialRampToValueAtTime(0.0001, t + 0.05);
    osc.connect(gain).connect(ctx.destination);
    osc.start(t);
    osc.stop(t + 0.06);
  }

  /** A four-note rising fanfare when the wheel stops. */
  fanfare(): void {
    const ctx = this.ctx;
    if (!ctx) return;
    const start = ctx.currentTime + 0.05;
    [523.25, 659.25, 783.99, 1046.5].forEach((freq, i) => {
      const t = start + i * 0.11;
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.type = 'triangle';
      osc.frequency.setValueAtTime(freq, t);
      gain.gain.setValueAtTime(0.0001, t);
      gain.gain.exponentialRampToValueAtTime(0.12, t + 0.02);
      gain.gain.exponentialRampToValueAtTime(0.0001, t + (i === 3 ? 0.5 : 0.22));
      osc.connect(gain).connect(ctx.destination);
      osc.start(t);
      osc.stop(t + 0.55);
    });
  }
}

interface Particle {
  x: number;
  y: number;
  vx: number;
  vy: number;
  rot: number;
  vr: number;
  w: number;
  h: number;
  color: string;
}

/**
 * Wheel of Fate — a projector-friendly random student picker for a group.
 * The teacher spins, the wheel ratchets past every name, lands with a fanfare and
 * confetti, and a verdict line delivers the (mildly dramatic) news. "No repeats"
 * keeps the round fair; a name can be skipped or brought back with one tap.
 */
@Component({
  selector: 'app-group-wheel',
  imports: [RouterLink, DatePipe, TPipe],
  host: { '(document:keydown.space)': 'onSpace($event)' },
  template: `
    @if (group(); as g) {
      <div class="page-head">
        <div>
          <h1>🎡 {{ 'wheel.title' | t }}</h1>
          <p class="muted">{{ g.name }} · {{ g.courseTitle }}</p>
          <p class="muted tagline">{{ 'wheel.subtitle' | t }}</p>
        </div>
        <div class="head-actions">
          <a class="btn btn-outline" [routerLink]="['/groups', g.id]">{{ 'wheel.backToGroup' | t }}</a>
        </div>
      </div>

      <div class="stage card" #stage>
        <div class="toolbar">
          <label class="switch">
            <input type="checkbox" [checked]="noRepeat()" (change)="toggleNoRepeat()" />
            {{ 'wheel.noRepeat' | t }}
          </label>
          @if (todayRoster()) {
            <label class="switch">
              <input type="checkbox" [checked]="presentOnly()" (change)="togglePresentOnly()" />
              {{ 'wheel.presentOnly' | t }} ({{ presentIds().size }})
            </label>
          }
          <label class="switch">
            <input type="checkbox" [checked]="sound()" (change)="toggleSound()" />
            🔊 {{ 'wheel.sound' | t }}
          </label>
          @if (canSpeak) {
            <label class="switch">
              <input type="checkbox" [checked]="announce()" (change)="toggleAnnounce()" />
              🗣️ {{ 'wheel.announce' | t }}
            </label>
          }
          <span class="spacer"></span>
          <button type="button" class="btn btn-outline" (click)="toggleFullscreen()">
            {{ (fullscreen() ? 'wheel.exitFullscreen' : 'wheel.fullscreen') | t }}
          </button>
        </div>

        <div class="arena">
          <div class="wheel-wrap">
            <svg class="pointer" #pointer viewBox="0 0 40 54" aria-hidden="true">
              <path d="M20 52 L4 14 A18 18 0 1 1 36 14 Z" />
              <circle cx="20" cy="22" r="6" class="pin" />
            </svg>

            <svg class="wheel" viewBox="0 0 400 400" [style.transform]="'rotate(' + rotation() + 'deg)'" role="img"
                 [attr.aria-label]="'wheel.title' | t">
              @for (slice of slices(); track slice.id) {
                <path [attr.d]="slice.path" [attr.fill]="slice.color" class="slice" [class.win]="slice.id === winner()?.id" />
                <text [attr.x]="slice.x" [attr.y]="slice.y" [attr.transform]="slice.transform" [attr.font-size]="slice.fontSize"
                      text-anchor="middle" dominant-baseline="middle" class="label">{{ slice.label }}</text>
              } @empty {
                <circle [attr.cx]="CX" [attr.cy]="CY" [attr.r]="R" class="empty-disc" />
              }
              <circle [attr.cx]="CX" [attr.cy]="CY" [attr.r]="R" class="rim" />
            </svg>

            <button type="button" class="spin" (click)="spin()" [disabled]="spinning() || wheelEntries().length === 0"
                    [attr.aria-label]="'wheel.spin' | t">
              <svg viewBox="0 0 48 48" aria-hidden="true">
                <circle cx="24" cy="21.5" r="6.5" class="sun" />
                <path class="ray" d="M24 7.5v3.2M12.6 12.2l2.3 2.3M35.4 12.2l-2.3 2.3M8 21.5h3.2M36.8 21.5H40" />
              </svg>
              <span>{{ (spinning() ? 'wheel.spinning' : 'wheel.spin') | t }}</span>
            </button>

            <canvas #confetti class="confetti" aria-hidden="true"></canvas>

            @if (wheelEntries().length === 0 && roster() !== null) {
              <div class="overlay">
                @if (entries().length === 0) {
                  <p>{{ (presentOnly() ? 'wheel.nonePresent' : 'wheel.noStudents') | t }}</p>
                } @else {
                  <p class="big">{{ 'wheel.allDone' | t }}</p>
                  <p class="muted">{{ 'wheel.allDoneHint' | t }}</p>
                  <button type="button" class="btn" (click)="reset()">↺ {{ 'wheel.reset' | t }}</button>
                }
              </div>
            }
          </div>

          <aside class="side">
            @if (winner(); as w) {
              <div class="result pop">
                <div class="eyebrow">{{ 'wheel.chosen' | t }}</div>
                <div class="winner-name">{{ w.name }}</div>
                <div class="verdict">{{ w.verdict }}</div>
              </div>
            } @else {
              <div class="result idle">
                <div class="eyebrow">{{ 'wheel.idleTitle' | t }}</div>
                <div class="verdict">{{ 'wheel.idleHint' | t }}</div>
              </div>
            }

            @if (allPicked() && winner()) {
              <div class="done-note">
                <span>{{ 'wheel.allDone' | t }}</span>
                <button type="button" class="btn btn-outline btn-small" (click)="reset()">↺ {{ 'wheel.reset' | t }}</button>
              </div>
            }

            <div class="pool">
              <div class="pool-head">
                <strong>{{ 'wheel.pool' | t }}</strong>
                <span class="muted">{{ wheelEntries().length }} / {{ entries().length }} {{ 'wheel.left' | t }}</span>
                <button type="button" class="link" (click)="reset()" [disabled]="picked().size === 0">↺ {{ 'wheel.reset' | t }}</button>
              </div>
              <div class="chips">
                @for (entry of entries(); track entry.id) {
                  <button type="button" class="chip" [class.out]="picked().has(entry.id)" (click)="togglePicked(entry.id)"
                          [title]="(picked().has(entry.id) ? 'wheel.bringBack' : 'wheel.skip') | t">
                    {{ entry.name }}
                  </button>
                }
              </div>
            </div>

            @if (history().length > 0) {
              <div class="history">
                <strong>{{ 'wheel.history' | t }}</strong>
                <ol>
                  @for (pick of history(); track pick.at.getTime()) {
                    <li><span>{{ pick.name }}</span><time class="muted">{{ pick.at | date: 'shortTime' }}</time></li>
                  }
                </ol>
              </div>
            }
          </aside>
        </div>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; }
    .head-actions { display: flex; gap: 0.5rem; }
    .tagline { margin-top: 0.15rem; font-style: italic; }

    .stage { padding: 1rem 1.25rem 1.25rem; background: var(--card); }
    .stage:fullscreen { padding: 1.5rem 2rem; border-radius: 0; overflow: auto; }

    .toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: 0.5rem 1.1rem; margin-bottom: 1rem; }
    .switch { display: inline-flex; align-items: center; gap: 0.4rem; font-size: 0.88rem; color: var(--ink-soft); cursor: pointer; }
    .switch input { accent-color: var(--brand); }
    .spacer { flex: 1; }

    .arena { display: grid; grid-template-columns: minmax(0, 1fr) 300px; gap: 1.5rem; align-items: start; }
    .stage:fullscreen .arena { grid-template-columns: minmax(0, 1fr) 360px; min-height: calc(100vh - 7rem); align-items: center; }

    .wheel-wrap {
      position: relative; width: min(100%, 560px); aspect-ratio: 1; margin: 0 auto; user-select: none;
    }
    .stage:fullscreen .wheel-wrap { width: min(100%, 80vh); }

    .wheel { width: 100%; height: 100%; display: block; will-change: transform; filter: drop-shadow(0 8px 24px rgba(20, 30, 60, 0.22)); }
    .slice { stroke: var(--card); stroke-width: 1.5; transition: filter 0.3s ease; }
    .slice.win { stroke: #fff; stroke-width: 5; filter: brightness(1.12) drop-shadow(0 0 10px rgba(255, 255, 255, 0.7)); }
    .rim { fill: none; stroke: var(--card); stroke-width: 6; }
    .empty-disc { fill: var(--raised); }
    .label {
      fill: #fff; font-weight: 700; paint-order: stroke; stroke: rgba(0, 0, 0, 0.28); stroke-width: 2.5px; stroke-linejoin: round;
      pointer-events: none; font-family: inherit;
    }

    .pointer {
      position: absolute; top: -14px; left: 50%; width: 11%; max-width: 56px; transform: translateX(-50%);
      transform-origin: 50% 20%; z-index: 3; filter: drop-shadow(0 3px 6px rgba(0, 0, 0, 0.3));
      fill: var(--ink); color: var(--ink);
    }
    .pointer .pin { fill: var(--card); }
    .pointer.tick { animation: peg 0.09s ease-out; }
    @keyframes peg { 0% { transform: translateX(-50%) rotate(-14deg); } 100% { transform: translateX(-50%) rotate(0); } }

    .spin {
      position: absolute; top: 50%; left: 50%; width: 22%; aspect-ratio: 1; transform: translate(-50%, -50%);
      border-radius: 50%; border: 5px solid var(--card); cursor: pointer; z-index: 2;
      background: linear-gradient(135deg, var(--brand), var(--brand-strong)); color: var(--on-brand);
      display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 0;
      font-weight: 800; font-size: clamp(0.7rem, 2.4vw, 1.05rem); letter-spacing: 0.04em; text-transform: uppercase;
      box-shadow: 0 6px 18px rgba(20, 30, 60, 0.3); transition: transform 0.15s ease, box-shadow 0.15s ease;
    }
    :host-context(html[lang='ar']) .spin { letter-spacing: 0; text-transform: none; }
    .spin svg { width: 46%; margin-bottom: -6%; }
    .spin .sun { fill: var(--on-brand); }
    .spin .ray { fill: none; stroke: var(--on-brand); stroke-width: 2.8; stroke-linecap: round; }
    .spin:hover:not(:disabled) { transform: translate(-50%, -50%) scale(1.06); box-shadow: 0 10px 26px rgba(20, 30, 60, 0.35); }
    .spin:active:not(:disabled) { transform: translate(-50%, -50%) scale(0.97); }
    .spin:disabled { cursor: default; filter: saturate(0.6); }
    .spin:not(:disabled) { animation: breathe 2.4s ease-in-out infinite; }
    @keyframes breathe { 0%, 100% { box-shadow: 0 6px 18px rgba(20, 30, 60, 0.3); } 50% { box-shadow: 0 6px 18px rgba(20, 30, 60, 0.3), 0 0 0 14px var(--brand-soft); } }

    .confetti { position: absolute; inset: -10%; width: 120%; height: 120%; pointer-events: none; z-index: 4; }

    .overlay {
      position: absolute; inset: 0; display: flex; flex-direction: column; align-items: center; justify-content: center;
      gap: 0.5rem; text-align: center; padding: 2rem; border-radius: 50%; background: color-mix(in srgb, var(--card) 88%, transparent);
      z-index: 5;
    }
    .overlay .big { font-size: 1.4rem; font-weight: 800; margin: 0; }
    .overlay p { margin: 0; }

    .side { display: grid; gap: 1rem; min-width: 0; }
    .result {
      border-radius: var(--radius); padding: 1.1rem 1.2rem; text-align: center;
      background: linear-gradient(135deg, var(--brand), var(--brand-strong)); color: var(--on-brand);
      box-shadow: var(--shadow-2);
    }
    .result.idle { background: var(--raised); color: var(--ink); box-shadow: none; border: 1px dashed var(--line-strong); }
    .result.pop { animation: pop-in 0.45s cubic-bezier(0.2, 1.4, 0.4, 1) both; }
    .eyebrow { font-size: 0.72rem; font-weight: 700; letter-spacing: 0.12em; text-transform: uppercase; opacity: 0.8; }
    :host-context(html[lang='ar']) .eyebrow { letter-spacing: 0; text-transform: none; font-size: 0.82rem; }
    .winner-name { font-size: clamp(1.4rem, 3.2vw, 2rem); font-weight: 800; line-height: 1.15; margin: 0.35rem 0; overflow-wrap: anywhere; }
    .stage:fullscreen .winner-name { font-size: clamp(1.8rem, 3.6vw, 2.8rem); }
    .verdict { font-size: 0.95rem; opacity: 0.92; }

    .done-note {
      display: flex; align-items: center; justify-content: space-between; gap: 0.6rem; font-weight: 600; font-size: 0.92rem;
      padding: 0.6rem 0.9rem; border-radius: var(--radius-sm); background: var(--ok-bg); color: var(--ok);
      animation: pop-in 0.4s ease both;
    }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .pool { border: 1px solid var(--line); border-radius: var(--radius); padding: 0.8rem 0.9rem; }
    .pool-head { display: flex; align-items: center; gap: 0.5rem; margin-bottom: 0.6rem; font-size: 0.9rem; }
    .pool-head .muted { flex: 1; font-size: 0.82rem; }
    .link { background: none; border: 0; color: var(--brand); font-weight: 600; cursor: pointer; padding: 0; font-size: 0.85rem; }
    .link:disabled { color: var(--ink-faint); cursor: default; }
    .chips { display: flex; flex-wrap: wrap; gap: 0.35rem; max-height: 260px; overflow-y: auto; }
    .stage:fullscreen .chips { max-height: 38vh; }
    .chip {
      border: 1px solid var(--line-strong); background: var(--card); color: var(--ink); border-radius: 999px;
      padding: 0.22rem 0.65rem; font-size: 0.82rem; cursor: pointer; transition: all 0.15s ease;
    }
    .chip:hover { border-color: var(--brand); color: var(--brand); }
    .chip.out { text-decoration: line-through; opacity: 0.45; background: var(--raised); }

    .history strong { display: block; margin-bottom: 0.4rem; font-size: 0.9rem; }
    .history ol { margin: 0; padding-inline-start: 1.2rem; display: grid; gap: 0.2rem; font-size: 0.88rem; }
    .history li { display: flex; justify-content: space-between; gap: 0.6rem; }
    .history li:first-child span { font-weight: 700; }
    .history time { font-size: 0.78rem; }

    @media (max-width: 900px) {
      .arena, .stage:fullscreen .arena { grid-template-columns: 1fr; }
      .wheel-wrap { width: min(100%, 440px); }
    }
  `,
})
export class GroupWheelPage {
  readonly id = input.required<string>();

  private readonly groups = inject(GroupsApi);
  private readonly attendance = inject(AttendanceApi);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly i18n = inject(I18n);

  protected readonly CX = CX;
  protected readonly CY = CY;
  protected readonly R = R;
  protected readonly canSpeak = typeof window !== 'undefined' && 'speechSynthesis' in window;

  private readonly stage = viewChild<ElementRef<HTMLElement>>('stage');
  private readonly pointer = viewChild<ElementRef<SVGElement>>('pointer');
  private readonly confettiCanvas = viewChild<ElementRef<HTMLCanvasElement>>('confetti');

  protected readonly group = signal<Group | null>(null);
  protected readonly roster = signal<GroupStudent[] | null>(null);
  /** Roster of today's attendance session for this group, when one exists. */
  protected readonly todayRoster = signal<SessionRosterEntry[] | null>(null);

  protected readonly picked = signal<Set<string>>(new Set());
  protected readonly noRepeat = signal(true);
  protected readonly presentOnly = signal(false);
  protected readonly sound = signal(this.restoreFlag(SOUND_KEY, true));
  protected readonly announce = signal(this.restoreFlag(ANNOUNCE_KEY, false));
  protected readonly fullscreen = signal(false);

  protected readonly rotation = signal(0);
  protected readonly spinning = signal(false);
  protected readonly winner = signal<Pick | null>(null);
  protected readonly history = signal<Pick[]>([]);

  private readonly audio = new WheelAudio();
  private raf = 0;
  private confettiRaf = 0;
  private lastPickId: string | null = null;

  protected readonly presentIds = computed(() => {
    const roster = this.todayRoster() ?? [];
    return new Set(roster.filter((r) => r.status === 'Present' || r.status === 'Late').map((r) => r.studentId));
  });

  /** Everyone eligible for this wheel, in roster order and in the active language. */
  protected readonly entries = computed<Entry[]>(() => {
    const present = this.presentIds();
    const onlyPresent = this.presentOnly() && this.todayRoster() !== null;
    return (this.roster() ?? [])
      .filter((s) => s.status === 'Active' && (!onlyPresent || present.has(s.studentId)))
      .map((s) => ({ id: s.studentId, name: this.i18n.name(s.fullName, s.fullNameAr) }));
  });

  /**
   * What is actually painted on the wheel: entries minus skipped/picked names. The
   * latest winner stays on the wheel (under the pointer) until the next spin starts,
   * otherwise the slice vanishes the instant the wheel stops and the pointer seems to
   * point at somebody else.
   */
  protected readonly wheelEntries = computed(() => {
    const out = this.picked();
    const keep = this.winner()?.id;
    return this.entries().filter((e) => !out.has(e.id) || e.id === keep);
  });

  /** Every eligible student has been picked (or skipped) — time for a new round. */
  protected readonly allPicked = computed(() => {
    const out = this.picked();
    const all = this.entries();
    return all.length > 0 && all.every((e) => out.has(e.id));
  });

  /** Geometry per slice, computed once per pool change rather than once per animation frame. */
  protected readonly slices = computed<Slice[]>(() => {
    const entries = this.wheelEntries();
    const n = entries.length;
    const maxChars = n <= 10 ? 14 : n <= 20 ? 11 : n <= 32 ? 9 : 7;
    const labels = shortLabels(entries.map((e) => e.name), maxChars);
    const fontSize = Math.max(7.5, Math.min(17, 230 / Math.max(n, 1) + 5));
    return entries.map((entry, i) => {
      const mid = (i + 0.5) * sliceAngle(n);
      const [x, y] = n <= 1 ? [CX, CY - R * 0.55] : polar(CX, CY, R * 0.62, mid);
      return {
        id: entry.id,
        path: slicePath(i, n, CX, CY, R),
        color: sliceColor(i, n),
        label: labels[i],
        x,
        y,
        fontSize,
        transform: n <= 1 ? '' : `rotate(${mid - 90} ${x} ${y})`,
      };
    });
  });

  constructor() {
    effect(() => this.load(this.id()));

    const onFullscreen = () => this.fullscreen.set(document.fullscreenElement === this.stage()?.nativeElement);
    document.addEventListener('fullscreenchange', onFullscreen);
    this.destroyRef.onDestroy(() => {
      document.removeEventListener('fullscreenchange', onFullscreen);
      cancelAnimationFrame(this.raf);
      cancelAnimationFrame(this.confettiRaf);
      if (this.canSpeak) window.speechSynthesis.cancel();
    });
  }

  // ---- spinning ----

  protected onSpace(event: Event): void {
    const target = event.target as HTMLElement | null;
    if (target && /^(input|textarea|select|button|a)$/i.test(target.tagName)) return;
    event.preventDefault();
    this.spin();
  }

  spin(): void {
    if (this.spinning()) return;
    this.winner.set(null); // drops the previous winner from the wheel when "no repeats" is on
    const pool = this.wheelEntries();
    if (pool.length === 0) return;
    if (this.sound()) this.audio.unlock();
    if (this.canSpeak) window.speechSynthesis.cancel();

    const n = pool.length;
    const winnerIndex = pickIndex(n);
    const reduced = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false;
    const from = this.rotation() % 360;
    const to = targetRotation(from, n, winnerIndex, reduced ? 1 : 5 + Math.random() * 3, (Math.random() - 0.5) * 0.7);
    const duration = reduced ? 500 : 4600 + Math.random() * 1600;

    this.rotation.set(from);
    this.spinning.set(true);

    const start = performance.now();
    let lastSlice = sliceUnderPointer(from, n);
    const frame = (now: number) => {
      const p = Math.min(1, (now - start) / duration);
      const angle = from + (to - from) * easeOut(p);
      this.rotation.set(angle);
      const slice = sliceUnderPointer(angle, n);
      if (slice !== lastSlice) {
        lastSlice = slice;
        this.peg();
      }
      if (p < 1) this.raf = requestAnimationFrame(frame);
      else this.land(pool[winnerIndex], n, reduced);
    };
    this.raf = requestAnimationFrame(frame);
  }

  private land(entry: Entry, poolSize: number, reduced: boolean): void {
    this.spinning.set(false);
    const verdict = this.verdictFor(entry, poolSize);
    const pick: Pick = { id: entry.id, name: entry.name, verdict, at: new Date() };
    this.winner.set(pick);
    this.history.update((h) => [pick, ...h].slice(0, 8));
    this.lastPickId = entry.id;

    if (this.noRepeat()) {
      this.picked.update((set) => new Set(set).add(entry.id));
      this.persist();
    }
    if (this.sound()) this.audio.fanfare();
    if (!reduced) this.confetti();
    if (this.announce()) this.speak(entry.name);
  }

  private verdictFor(entry: Entry, poolSize: number): string {
    if (poolSize === 1 && this.entries().length > 1) return this.i18n.t('wheel.lastOne');
    if (entry.id === this.lastPickId) return this.i18n.t('wheel.again');
    return this.i18n.t(VERDICT_KEYS[pickIndex(VERDICT_KEYS.length)]);
  }

  private peg(): void {
    if (this.sound()) this.audio.tick();
    const el = this.pointer()?.nativeElement;
    if (!el) return;
    el.classList.remove('tick');
    void el.getBoundingClientRect(); // restart the animation
    el.classList.add('tick');
  }

  private speak(name: string): void {
    if (!this.canSpeak) return;
    const utterance = new SpeechSynthesisUtterance(name);
    utterance.lang = this.i18n.lang() === 'ar' ? 'ar-EG' : 'en-US';
    utterance.rate = 0.95;
    window.speechSynthesis.speak(utterance);
  }

  // ---- confetti ----

  private confetti(): void {
    const canvas = this.confettiCanvas()?.nativeElement;
    const ctx = canvas?.getContext('2d');
    if (!canvas || !ctx) return;
    cancelAnimationFrame(this.confettiRaf);

    const rect = canvas.getBoundingClientRect();
    canvas.width = Math.max(1, Math.round(rect.width));
    canvas.height = Math.max(1, Math.round(rect.height));
    const cx = canvas.width / 2;
    const cy = canvas.height / 2;
    const colors = ['#2757c7', '#e0525f', '#e8951f', '#2aa876', '#8b5cf6', '#0ea5c9', '#ec4899', '#ffffff'];
    const particles: Particle[] = Array.from({ length: 140 }, () => {
      const angle = -Math.PI / 2 + (Math.random() - 0.5) * 2.2;
      const speed = 6 + Math.random() * 9;
      return {
        x: cx,
        y: cy,
        vx: Math.cos(angle) * speed,
        vy: Math.sin(angle) * speed - 4,
        rot: Math.random() * Math.PI,
        vr: (Math.random() - 0.5) * 0.3,
        w: 6 + Math.random() * 6,
        h: 4 + Math.random() * 6,
        color: colors[Math.floor(Math.random() * colors.length)],
      };
    });

    const start = performance.now();
    const draw = (now: number) => {
      const elapsed = now - start;
      ctx.clearRect(0, 0, canvas.width, canvas.height);
      const fade = elapsed < 1800 ? 1 : Math.max(0, 1 - (elapsed - 1800) / 700);
      ctx.globalAlpha = fade;
      for (const p of particles) {
        p.vy += 0.32;
        p.vx *= 0.985;
        p.x += p.vx;
        p.y += p.vy;
        p.rot += p.vr;
        ctx.save();
        ctx.translate(p.x, p.y);
        ctx.rotate(p.rot);
        ctx.fillStyle = p.color;
        ctx.fillRect(-p.w / 2, -p.h / 2, p.w, p.h);
        ctx.restore();
      }
      ctx.globalAlpha = 1;
      if (elapsed < 2500) this.confettiRaf = requestAnimationFrame(draw);
      else ctx.clearRect(0, 0, canvas.width, canvas.height);
    };
    this.confettiRaf = requestAnimationFrame(draw);
  }

  // ---- pool management ----

  togglePicked(id: string): void {
    if (this.spinning()) return;
    this.picked.update((set) => {
      const next = new Set(set);
      if (!next.delete(id)) next.add(id);
      return next;
    });
    this.persist();
  }

  reset(): void {
    if (this.spinning()) return;
    this.picked.set(new Set());
    this.winner.set(null);
    this.lastPickId = null;
    this.persist();
  }

  toggleNoRepeat(): void {
    this.noRepeat.update((v) => !v);
    this.persist();
  }

  togglePresentOnly(): void {
    this.presentOnly.update((v) => !v);
    this.persist();
  }

  toggleSound(): void {
    this.sound.update((v) => !v);
    if (this.sound()) this.audio.unlock();
    this.saveFlag(SOUND_KEY, this.sound());
  }

  toggleAnnounce(): void {
    this.announce.update((v) => !v);
    this.saveFlag(ANNOUNCE_KEY, this.announce());
  }

  toggleFullscreen(): void {
    const el = this.stage()?.nativeElement;
    if (!el) return;
    if (document.fullscreenElement) void document.exitFullscreen();
    else void el.requestFullscreen?.();
  }

  // ---- data ----

  private load(groupId: string): void {
    this.restore(groupId);
    this.groups.get(groupId).subscribe((g) => this.group.set(g));
    this.groups.students(groupId).subscribe((r) => this.roster.set(r));

    // Today's session (if the teacher already took attendance) unlocks the "present only" filter.
    const today = new Date().toDateString();
    this.attendance.sessions(1, 10, groupId).subscribe({
      next: (page) => {
        const session = page.items.find((s) => new Date(s.sessionDateUtc).toDateString() === today);
        if (!session) return;
        this.attendance.session(session.id).subscribe({
          next: (detail) => this.todayRoster.set(detail.roster),
          error: () => this.todayRoster.set(null),
        });
      },
      error: () => this.todayRoster.set(null),
    });
  }

  private storageKey(groupId = this.id()): string {
    return `muthabr.wheel.${groupId}`;
  }

  private restore(groupId: string): void {
    try {
      const raw = localStorage.getItem(this.storageKey(groupId));
      const saved = raw ? (JSON.parse(raw) as Partial<SavedState>) : null;
      this.picked.set(new Set(Array.isArray(saved?.picked) ? saved.picked : []));
      this.noRepeat.set(saved?.noRepeat ?? true);
      this.presentOnly.set(saved?.presentOnly ?? false);
    } catch {
      this.picked.set(new Set());
    }
  }

  private persist(): void {
    const state: SavedState = { picked: [...this.picked()], noRepeat: this.noRepeat(), presentOnly: this.presentOnly() };
    try {
      localStorage.setItem(this.storageKey(), JSON.stringify(state));
    } catch {
      /* private mode / quota: the wheel still works for this visit */
    }
  }

  private restoreFlag(key: string, fallback: boolean): boolean {
    try {
      const raw = localStorage.getItem(key);
      return raw === null ? fallback : raw === '1';
    } catch {
      return fallback;
    }
  }

  private saveFlag(key: string, value: boolean): void {
    try {
      localStorage.setItem(key, value ? '1' : '0');
    } catch {
      /* ignore */
    }
  }
}
