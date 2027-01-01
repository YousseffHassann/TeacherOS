import { ResponsiveTable } from '../../core/responsive-table';
import { Component, computed, effect, inject, input, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { I18n, TPipe } from '../../core/i18n';
import { CourseEnrollment, MonthlyRevenuePoint, RevenuePoint } from '../../core/models';

/* ------------------------------------------------------------------------- *
 * Shared formatting helpers (locale-aware; Arabic digits under ar).         *
 * ------------------------------------------------------------------------- */

function locale(i18n: I18n): string {
  return i18n.lang() === 'ar' ? 'ar-EG' : 'en-EG';
}

export function fmtMoney(v: number, i18n: I18n): string {
  return new Intl.NumberFormat(locale(i18n), {
    style: 'currency',
    currency: 'EGP',
    maximumFractionDigits: 0,
  }).format(v);
}

function fmtCompact(v: number, i18n: I18n): string {
  return new Intl.NumberFormat(locale(i18n), { notation: 'compact', maximumFractionDigits: 1 }).format(v);
}

function fmtInt(v: number, i18n: I18n): string {
  return new Intl.NumberFormat(locale(i18n), { maximumFractionDigits: 0 }).format(v);
}

function fmtPercent(v: number, i18n: I18n): string {
  return new Intl.NumberFormat(locale(i18n), { style: 'percent', maximumFractionDigits: 1 }).format(v / 100);
}

/** Round up to a friendly axis maximum (1/2/2.5/5 × 10^k). */
function niceMax(v: number): number {
  if (v <= 0) return 1;
  const pow = Math.pow(10, Math.floor(Math.log10(v)));
  const unit = v / pow;
  const nice = unit <= 1 ? 1 : unit <= 2 ? 2 : unit <= 2.5 ? 2.5 : unit <= 5 ? 5 : 10;
  return nice * pow;
}

/** yyyy-MM-dd → Date at local midnight (no timezone surprises). */
function parseDay(iso: string): Date {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, m - 1, d);
}

/** Rect path with only the top corners rounded (bars: rounded data end, square baseline). */
function roundedTopRect(x: number, y: number, w: number, h: number, r: number): string {
  const rr = Math.min(r, w / 2, h);
  return `M${x},${y + h} V${y + rr} Q${x},${y} ${x + rr},${y} H${x + w - rr} Q${x + w},${y} ${x + w},${y + rr} V${y + h} Z`;
}

/** Read live (not snapshotted) so a mid-session OS toggle is honored, like the CSS media query. */
function reducedMotion(): boolean {
  return typeof matchMedia !== 'undefined' && matchMedia('(prefers-reduced-motion: reduce)').matches;
}

/* ------------------------------------------------------------------------- *
 * Stat tile — value + optional delta, sparkline or meter.                   *
 * ------------------------------------------------------------------------- */

@Component({
  selector: 'app-stat-tile',
  imports: [TPipe],
  template: `
    <div class="card stat-tile" [style.--i]="index()">
      <div class="tile-label muted">{{ label() | t }}</div>
      <div class="tile-value" dir="ltr">{{ displayText() }}</div>

      @if (deltaText(); as d) {
        <div class="tile-delta" [class.up]="delta()! > 0" [class.down]="delta()! < 0">
          <span dir="ltr">{{ d }}</span>
          <span class="muted">{{ deltaLabel() | t }}</span>
        </div>
      }

      @if (sparkPoints(); as pts) {
        <svg class="tile-spark" viewBox="0 0 120 32" preserveAspectRatio="none" aria-hidden="true" dir="ltr">
          <polyline [attr.points]="pts" />
          <circle [attr.cx]="sparkEnd().x" [attr.cy]="sparkEnd().y" r="3" />
        </svg>
      }

      @if (meter() !== null) {
        <div class="tile-meter" role="presentation">
          <div class="tile-meter-fill" [class.ok]="meter()! >= 80" [class.warn]="meter()! >= 50 && meter()! < 80"
               [class.low]="meter()! < 50" [style.width.%]="meterWidth()"></div>
        </div>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .stat-tile {
      display: flex; flex-direction: column; gap: 0.3rem;
      height: 100%; border-top: 3px solid var(--brand-soft);
      background: linear-gradient(145deg, var(--card) 50%, var(--raised));
      box-shadow: var(--surface-highlight), var(--shadow-1);
      animation-delay: calc(var(--i) * 60ms);
    }
    .tile-label { font-size: 0.85rem; }
    .tile-value { font-size: clamp(1.35rem, 2.4vw, 1.9rem); font-weight: 750; line-height: 1.35; unicode-bidi: plaintext; overflow-wrap: anywhere; font-variant-numeric: tabular-nums; }
    /* Bare digits carry no direction of their own, so 'start' would put them on the left. */
    :host-context(html[dir='rtl']) .tile-value { text-align: right; }
    .tile-delta { display: flex; flex-wrap: wrap; gap: 0.25rem 0.45rem; align-items: baseline; font-size: 0.82rem; font-weight: 600; }
    .tile-delta.up { color: var(--ok); }
    .tile-delta.down { color: var(--danger); }
    .tile-delta .muted { font-weight: 400; }
    .tile-spark { width: 100%; height: 32px; margin-top: 0.2rem; }
    .tile-spark polyline { fill: none; stroke: var(--ink-faint); stroke-width: 2; vector-effect: non-scaling-stroke; }
    .tile-spark circle { fill: var(--brand); stroke: var(--card); stroke-width: 2; }
    .tile-meter { height: 6px; border-radius: 999px; background: var(--raised); margin-top: 0.35rem; overflow: hidden; box-shadow: inset 0 1px 2px color-mix(in srgb, var(--surface-shade) 40%, transparent); }
    .tile-meter-fill {
      height: 100%; border-radius: 999px; background: var(--ok);
      transition: width 0.7s cubic-bezier(0.25, 0.9, 0.3, 1);
    }
    .tile-meter-fill.warn { background: var(--warn); }
    .tile-meter-fill.low { background: var(--danger); }
  `,
})
export class StatTile {
  private readonly i18n = inject(I18n);

  readonly label = input.required<string>();
  readonly value = input.required<number>();
  readonly format = input<'money' | 'int' | 'percent'>('int');
  readonly delta = input<number | null>(null); // percent (already ×100) or null
  readonly deltaLabel = input<string>('');
  readonly spark = input<number[] | null>(null);
  readonly meter = input<number | null>(null); // 0-100
  readonly index = input<number>(0); // stagger position

  /** Animated count-up value (snaps under prefers-reduced-motion). */
  private readonly shown = signal(0);
  private raf = 0;

  constructor() {
    effect((onCleanup) => {
      const target = this.value();
      cancelAnimationFrame(this.raf);
      onCleanup(() => cancelAnimationFrame(this.raf));
      if (reducedMotion()) {
        this.shown.set(target);
        return;
      }
      // untracked: reading `shown` reactively would re-trigger this effect on every frame.
      const from = untracked(this.shown);
      const t0 = performance.now();
      const dur = 700;
      const tick = (t: number) => {
        const p = Math.min(1, (t - t0) / dur);
        const eased = 1 - Math.pow(1 - p, 3);
        this.shown.set(from + (target - from) * eased);
        if (p < 1) this.raf = requestAnimationFrame(tick);
      };
      this.raf = requestAnimationFrame(tick);
    });
  }

  protected readonly displayText = computed(() => {
    const v = this.shown();
    switch (this.format()) {
      case 'money': return fmtMoney(v, this.i18n);
      case 'percent': return fmtPercent(v, this.i18n);
      default: return fmtInt(Math.round(v), this.i18n);
    }
  });

  protected readonly deltaText = computed(() => {
    const d = this.delta();
    if (d === null) return null;
    return new Intl.NumberFormat(locale(this.i18n), {
      style: 'percent',
      maximumFractionDigits: 0,
      signDisplay: 'exceptZero',
    }).format(d / 100);
  });

  protected readonly meterWidth = computed(() => Math.max(0, Math.min(100, this.meter() ?? 0)));

  /** Empty string (falsy → no svg) when there are fewer than 2 points to draw. */
  protected readonly sparkPoints = computed(() => {
    const s = this.spark() ?? [];
    if (s.length < 2) return '';
    const max = Math.max(...s, 1);
    const stepX = 112 / (s.length - 1);
    return s.map((v, i) => `${(4 + i * stepX).toFixed(1)},${(28 - (v / max) * 24).toFixed(1)}`).join(' ');
  });

  protected readonly sparkEnd = computed(() => {
    const pts = this.sparkPoints().split(' ');
    const last = pts[pts.length - 1]?.split(',') ?? ['0', '0'];
    return { x: last[0], y: last[1] };
  });
}

/* ------------------------------------------------------------------------- *
 * Shared SVG chart styles (bar + line cards).                               *
 * ------------------------------------------------------------------------- */

/*
 * Shared base + per-chart styles. Each component concatenates its OWN section
 * onto the base so no two components in this file carry byte-identical
 * `styles` strings. Two same-file components sharing one styles const was our
 * reliable reproducer of angular-cli#33497 (esbuild-context teardown race in
 * @angular/build 21.2.14-21.2.18: the build completes but the process never
 * exits — it hung the stg deploy for 5 hours). The toolchain is pinned to
 * 21.2.13 (last clean patch) until the upstream fix ships in a 21.x/22.1
 * stable; keeping these strings distinct also sidesteps the race outright.
 */
const CHART_BASE_STYLES = `
    :host { display: block; }
    .chart-head { display: flex; align-items: center; gap: 0.6rem; margin-bottom: 0.4rem; }
    .chart-head h3 { margin: 0; font-size: 1.02rem; flex: 1; }
    .chart-legend { display: flex; gap: 0.8rem; font-size: 0.8rem; color: var(--ink-soft); }
    .key { display: inline-flex; align-items: center; gap: 0.35rem; }
    .swatch { width: 10px; height: 10px; border-radius: 3px; display: inline-block; }
    .swatch.cash { background: var(--chart-1); }
    .swatch.online { background: var(--chart-2); }

    .chart-body { position: relative; }
    /* touch-action pan-y: vertical scroll stays native, horizontal drags stream pointer events. */
    svg { width: 100%; height: auto; display: block; overflow: visible; touch-action: pan-y; }

    /* non-scaling-stroke: hairlines stay hairlines when the viewBox scales up on wide cards. */
    .grid { stroke: var(--chart-grid); stroke-width: 1; vector-effect: non-scaling-stroke; }
    .axis { stroke: var(--line-strong); stroke-width: 1; vector-effect: non-scaling-stroke; }
    .tick { fill: var(--ink-faint); font-size: 11px; }

    .hit { fill: transparent; outline: none; }
    .hit.hovered, .hit:focus-visible { fill: var(--brand-soft); }

    .chart-tip {
      position: absolute; top: 0.4rem; transform: translateX(12px);
      background: var(--card); border: 1px solid var(--line-strong); border-radius: var(--radius-sm);
      box-shadow: var(--shadow-2); padding: 0.5rem 0.7rem; pointer-events: none; z-index: 5;
      min-width: 8.5rem; animation: fade-in 0.12s ease both;
    }
    .chart-tip.flip { transform: translateX(calc(-100% - 12px)); }
    .tip-title { font-size: 0.78rem; color: var(--ink-soft); margin-bottom: 0.3rem; white-space: nowrap; }
    .tip-row { display: flex; align-items: center; gap: 0.4rem; font-size: 0.85rem; }
    .tip-row strong { min-width: 3.5rem; }
    .tip-row span { color: var(--ink-soft); font-size: 0.78rem; }
    .tip-row.total { border-top: 1px solid var(--line); margin-top: 0.25rem; padding-top: 0.25rem; }

    .chart-empty {
      position: absolute; inset: 0; display: flex; align-items: center; justify-content: center;
      font-size: 0.9rem;
    }

    .chart-table { max-height: 15rem; overflow-y: auto; }
  `;

const DAILY_CHART_STYLES = `
    .bar { transform-box: fill-box; transform-origin: bottom; animation: bar-grow 0.5s ease both; animation-delay: calc(var(--i) * 14ms); }
    @keyframes bar-grow { from { transform: scaleY(0); } }
    .bar .cash { fill: var(--chart-1); }
    .bar .online { fill: var(--chart-2); }
  `;

const MONTHLY_CHART_STYLES = `
    .crosshair { stroke: var(--ink-faint); stroke-width: 1; vector-effect: non-scaling-stroke; }
    .band { animation: fade-in 0.6s ease 0.45s both; }
    .band.cash { fill: var(--chart-1-soft); }
    .band.online { fill: var(--chart-2-soft); }
    .line {
      fill: none; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round;
      vector-effect: non-scaling-stroke;
      stroke-dasharray: 1000; stroke-dashoffset: 1000; animation: line-draw 0.9s ease-out forwards;
    }
    .line.cash-edge { stroke: var(--chart-1); }
    .line.total-edge { stroke: var(--chart-2); }
    @keyframes line-draw { to { stroke-dashoffset: 0; } }
    .dot { fill: var(--chart-2); stroke: var(--card); stroke-width: 2; }
    .end-label { fill: var(--ink); font-size: 12px; font-weight: 650; }
  `;

/* ------------------------------------------------------------------------- *
 * Daily revenue — stacked columns (cash + online), 30 days.                 *
 * ------------------------------------------------------------------------- */

const W = 640;
const H = 240;
const PAD = { top: 16, right: 10, bottom: 26, left: 48 };
const PLOT_W = W - PAD.left - PAD.right;
const PLOT_H = H - PAD.top - PAD.bottom;

interface DayColumn {
  x: number;
  w: number;
  cashPath: string | null;
  onlinePath: string | null;
  label: string;
  tickLabel: string | null;
  aria: string;
  point: RevenuePoint;
}

@Component({
  selector: 'app-daily-revenue-chart',
  imports: [ResponsiveTable, TPipe],
  template: `
    <div class="chart-head">
      <h3>{{ 'dash.dailyRevenue' | t }}</h3>
      <div class="chart-legend" aria-hidden="true">
        <span class="key"><i class="swatch cash"></i>{{ 'dash.cash' | t }}</span>
        <span class="key"><i class="swatch online"></i>{{ 'dash.online' | t }}</span>
      </div>
      <button type="button" class="icon-btn" (click)="tableMode.set(!tableMode())"
              [attr.aria-label]="(tableMode() ? 'dash.showChart' : 'dash.showTable') | t"
              [title]="(tableMode() ? 'dash.showChart' : 'dash.showTable') | t">
        {{ tableMode() ? '📈' : '▤' }}
      </button>
    </div>

    @if (!tableMode()) {
      <div class="chart-body" dir="ltr" (pointerleave)="hover.set(null)">
        <svg [attr.viewBox]="'0 0 ' + w + ' ' + h" role="img" [attr.aria-label]="'dash.dailyRevenue' | t">
          @for (t of yTicks(); track t.y) {
            <line class="grid" [attr.x1]="padLeft" [attr.x2]="w - padRight" [attr.y1]="t.y" [attr.y2]="t.y" />
            @if (!isEmpty()) {
              <text class="tick" [attr.x]="padLeft - 6" [attr.y]="t.y + 3.5" text-anchor="end">{{ t.label }}</text>
            }
          }
          <line class="axis" [attr.x1]="padLeft" [attr.x2]="w - padRight" [attr.y1]="baseY" [attr.y2]="baseY" />

          @for (c of columns(); track c.point.date; let i = $index) {
            @if (c.tickLabel) {
              <text class="tick" [attr.x]="c.x + c.w / 2" [attr.y]="h - 8" text-anchor="middle">{{ c.tickLabel }}</text>
            }
            <g class="bar" [style.--i]="i">
              @if (c.cashPath) { <path class="cash" [attr.d]="c.cashPath" /> }
              @if (c.onlinePath) { <path class="online" [attr.d]="c.onlinePath" /> }
            </g>
            @if (!isEmpty()) {
              <rect class="hit" [class.hovered]="hover() === i"
                    [attr.x]="c.x - 2" [attr.y]="padTop" [attr.width]="c.w + 4" [attr.height]="plotH"
                    tabindex="0" [attr.aria-label]="c.aria"
                    (pointerenter)="hover.set(i)" (focus)="hover.set(i)" (blur)="hover.set(null)" />
            }
          }
        </svg>

        @if (hoverData(); as hd) {
          <div class="chart-tip" [style.left.%]="hd.leftPct" [class.flip]="hd.leftPct > 60">
            <div class="tip-title">{{ hd.title }}</div>
            <div class="tip-row"><i class="swatch cash"></i><strong dir="ltr">{{ hd.cash }}</strong><span>{{ 'dash.cash' | t }}</span></div>
            <div class="tip-row"><i class="swatch online"></i><strong dir="ltr">{{ hd.online }}</strong><span>{{ 'dash.online' | t }}</span></div>
            <div class="tip-row total"><strong dir="ltr">{{ hd.total }}</strong><span>{{ 'dash.total' | t }}</span></div>
          </div>
        }

        @if (isEmpty()) {
          <div class="chart-empty muted">{{ 'dash.noData' | t }}</div>
        }
      </div>
    } @else {
      <div class="chart-table">
        <table appResponsiveTable class="table">
          <thead><tr><th>{{ 'dash.date' | t }}</th><th>{{ 'dash.cash' | t }}</th><th>{{ 'dash.online' | t }}</th><th>{{ 'dash.total' | t }}</th></tr></thead>
          <tbody>
            @for (p of data(); track p.date) {
              <tr>
                <td>{{ dayLong(p.date) }}</td>
                <td dir="ltr">{{ money(p.cash) }}</td>
                <td dir="ltr">{{ money(p.online) }}</td>
                <td dir="ltr"><strong>{{ money(p.cash + p.online) }}</strong></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: CHART_BASE_STYLES + DAILY_CHART_STYLES,
})
export class DailyRevenueChart {
  private readonly i18n = inject(I18n);

  readonly data = input.required<RevenuePoint[]>();

  protected readonly w = W;
  protected readonly h = H;
  protected readonly padLeft = PAD.left;
  protected readonly padRight = PAD.right;
  protected readonly padTop = PAD.top;
  protected readonly plotH = PLOT_H;
  protected readonly baseY = PAD.top + PLOT_H;

  protected readonly tableMode = signal(false);
  protected readonly hover = signal<number | null>(null);

  protected readonly isEmpty = computed(() => this.data().every((p) => p.cash === 0 && p.online === 0));

  private readonly maxY = computed(() =>
    niceMax(Math.max(...this.data().map((p) => Math.max(0, p.cash) + Math.max(0, p.online)), 0)));

  protected readonly yTicks = computed(() => {
    const max = this.maxY();
    return [0, 0.25, 0.5, 0.75, 1].map((f) => ({
      y: PAD.top + PLOT_H * (1 - f),
      label: fmtCompact(max * f, this.i18n),
    }));
  });

  /** Stacked columns: cash from the baseline, online above it with a 2px surface gap. */
  protected readonly columns = computed<DayColumn[]>(() => {
    const data = this.data();
    const max = this.maxY();
    const slot = PLOT_W / data.length;
    const barW = Math.min(24, slot * 0.62);
    const lang = locale(this.i18n);

    return data.map((p, i) => {
      const x = PAD.left + slot * i + (slot - barW) / 2;
      // Negative net days (refunds) draw no mark; exact values stay in tooltip + table.
      const cashH = (Math.max(0, p.cash) / max) * PLOT_H;
      const onlineH = (Math.max(0, p.online) / max) * PLOT_H;
      const gap = cashH > 0 && onlineH > 0 ? 2 : 0;
      const cashY = this.baseY - cashH;
      const onlineY = cashY - gap - onlineH;
      const date = parseDay(p.date);
      const label = date.toLocaleDateString(lang, { weekday: 'short', day: 'numeric', month: 'short' });
      return {
        x,
        w: barW,
        // Top-most segment gets the 4px rounded data end; lower segment stays square.
        cashPath: cashH > 0.5
          ? (onlineH > 0.5 ? `M${x},${cashY} h${barW} v${cashH} h${-barW} Z` : roundedTopRect(x, cashY, barW, cashH, 4))
          : null,
        onlinePath: onlineH > 0.5 ? roundedTopRect(x, onlineY, barW, onlineH, 4) : null,
        label,
        tickLabel: i % 5 === 0 ? date.toLocaleDateString(lang, { day: 'numeric' }) : null,
        aria: `${label} — ${this.i18n.t('dash.cash')}: ${fmtMoney(p.cash, this.i18n)}, ` +
          `${this.i18n.t('dash.online')}: ${fmtMoney(p.online, this.i18n)}, ` +
          `${this.i18n.t('dash.total')}: ${fmtMoney(p.cash + p.online, this.i18n)}`,
        point: p,
      };
    });
  });

  protected readonly hoverData = computed(() => {
    const i = this.hover();
    if (i === null) return null;
    const c = this.columns()[i];
    if (!c) return null;
    return {
      leftPct: ((c.x + c.w / 2) / W) * 100,
      title: c.label,
      cash: fmtMoney(c.point.cash, this.i18n),
      online: fmtMoney(c.point.online, this.i18n),
      total: fmtMoney(c.point.cash + c.point.online, this.i18n),
    };
  });

  protected money(v: number): string {
    return fmtMoney(v, this.i18n);
  }

  protected dayLong(iso: string): string {
    return parseDay(iso).toLocaleDateString(locale(this.i18n), { weekday: 'short', day: 'numeric', month: 'short' });
  }
}

/* ------------------------------------------------------------------------- *
 * Monthly revenue — stacked area (cash + online), 12 months. The series     *
 * keep the same colors as the daily chart; "total" is the top of the stack. *
 * ------------------------------------------------------------------------- */

@Component({
  selector: 'app-monthly-revenue-chart',
  imports: [ResponsiveTable, TPipe],
  template: `
    <div class="chart-head">
      <h3>{{ 'dash.monthlyRevenue' | t }}</h3>
      <div class="chart-legend" aria-hidden="true">
        <span class="key"><i class="swatch cash"></i>{{ 'dash.cash' | t }}</span>
        <span class="key"><i class="swatch online"></i>{{ 'dash.online' | t }}</span>
      </div>
      <button type="button" class="icon-btn" (click)="tableMode.set(!tableMode())"
              [attr.aria-label]="(tableMode() ? 'dash.showChart' : 'dash.showTable') | t"
              [title]="(tableMode() ? 'dash.showChart' : 'dash.showTable') | t">
        {{ tableMode() ? '📈' : '▤' }}
      </button>
    </div>

    @if (!tableMode()) {
      <div class="chart-body" dir="ltr" (pointerleave)="hover.set(null)">
        <svg [attr.viewBox]="'0 0 ' + w + ' ' + h" role="img" [attr.aria-label]="'dash.monthlyRevenue' | t">
          @for (t of yTicks(); track t.y) {
            <line class="grid" [attr.x1]="padLeft" [attr.x2]="w - padRight" [attr.y1]="t.y" [attr.y2]="t.y" />
            @if (!isEmpty()) {
              <text class="tick" [attr.x]="padLeft - 6" [attr.y]="t.y + 3.5" text-anchor="end">{{ t.label }}</text>
            }
          }
          <line class="axis" [attr.x1]="padLeft" [attr.x2]="w - padRight" [attr.y1]="baseY" [attr.y2]="baseY" />

          @for (p of points(); track p.key; let i = $index) {
            @if (i % 2 === 0) {
              <text class="tick" [attr.x]="p.x" [attr.y]="h - 8" text-anchor="middle">{{ p.monthLabel }}</text>
            }
          }

          @if (hover() !== null && points()[hover()!]; as hp) {
            <line class="crosshair" [attr.x1]="hp.x" [attr.x2]="hp.x" [attr.y1]="padTop" [attr.y2]="baseY" />
          }

          <path class="band cash" [attr.d]="cashAreaPath()" />
          <path class="band online" [attr.d]="onlineAreaPath()" />
          <path class="line cash-edge" [attr.d]="cashLinePath()" pathLength="1000" />
          <path class="line total-edge" [attr.d]="totalLinePath()" pathLength="1000" />

          @if (endPoint(); as ep) {
            <circle class="dot" [attr.cx]="ep.x" [attr.cy]="ep.y" r="4.5" />
            <text class="end-label" [attr.x]="ep.x - 8" [attr.y]="ep.y - 10" text-anchor="end">{{ ep.label }}</text>
          }

          @if (!isEmpty()) {
            @for (p of points(); track p.key; let i = $index) {
              <rect class="hit" [class.hovered]="hover() === i"
                    [attr.x]="p.hitX" [attr.y]="padTop" [attr.width]="p.hitW" [attr.height]="plotH"
                    tabindex="0" [attr.aria-label]="p.aria"
                    (pointerenter)="hover.set(i)" (focus)="hover.set(i)" (blur)="hover.set(null)" />
            }
          }
        </svg>

        @if (hoverData(); as hd) {
          <div class="chart-tip" [style.left.%]="hd.leftPct" [class.flip]="hd.leftPct > 60">
            <div class="tip-title">{{ hd.title }}</div>
            <div class="tip-row"><i class="swatch cash"></i><strong dir="ltr">{{ hd.cash }}</strong><span>{{ 'dash.cash' | t }}</span></div>
            <div class="tip-row"><i class="swatch online"></i><strong dir="ltr">{{ hd.online }}</strong><span>{{ 'dash.online' | t }}</span></div>
            <div class="tip-row total"><strong dir="ltr">{{ hd.total }}</strong><span>{{ 'dash.total' | t }}</span></div>
          </div>
        }

        @if (isEmpty()) {
          <div class="chart-empty muted">{{ 'dash.noData' | t }}</div>
        }
      </div>
    } @else {
      <div class="chart-table">
        <table appResponsiveTable class="table">
          <thead><tr><th>{{ 'dash.month' | t }}</th><th>{{ 'dash.cash' | t }}</th><th>{{ 'dash.online' | t }}</th><th>{{ 'dash.total' | t }}</th></tr></thead>
          <tbody>
            @for (p of points(); track p.key) {
              <tr>
                <td>{{ p.fullLabel }}</td>
                <td dir="ltr">{{ money(p.point.cash) }}</td>
                <td dir="ltr">{{ money(p.point.online) }}</td>
                <td dir="ltr"><strong>{{ money(p.point.cash + p.point.online) }}</strong></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: CHART_BASE_STYLES + MONTHLY_CHART_STYLES,
})
export class MonthlyRevenueChart {
  private readonly i18n = inject(I18n);

  readonly data = input.required<MonthlyRevenuePoint[]>();

  protected readonly w = W;
  protected readonly h = H;
  protected readonly padLeft = PAD.left;
  protected readonly padRight = PAD.right;
  protected readonly padTop = PAD.top;
  protected readonly plotW = PLOT_W;
  protected readonly plotH = PLOT_H;
  protected readonly baseY = PAD.top + PLOT_H;

  protected readonly tableMode = signal(false);
  protected readonly hover = signal<number | null>(null);

  protected readonly isEmpty = computed(() => this.data().every((p) => p.cash === 0 && p.online === 0));

  private readonly maxY = computed(() =>
    niceMax(Math.max(...this.data().map((p) => p.cash + p.online), 0)));

  protected readonly yTicks = computed(() => {
    const max = this.maxY();
    return [0, 0.25, 0.5, 0.75, 1].map((f) => ({
      y: PAD.top + PLOT_H * (1 - f),
      label: fmtCompact(max * f, this.i18n),
    }));
  });

  protected readonly points = computed(() => {
    const data = this.data();
    const max = this.maxY();
    const step = data.length > 1 ? PLOT_W / (data.length - 1) : 0;
    const lang = locale(this.i18n);
    return data.map((p, i) => {
      const total = p.cash + p.online;
      const d = new Date(p.year, p.month - 1, 1);
      const fullLabel = d.toLocaleDateString(lang, { month: 'long', year: 'numeric' });
      // Hit slot: half a step to each side, clamped to the plot edges.
      const x = PAD.left + step * i;
      const hitX = Math.max(PAD.left, x - step / 2);
      const hitEnd = Math.min(PAD.left + PLOT_W, x + step / 2);
      return {
        key: `${p.year}-${p.month}`,
        x,
        cashY: this.baseY - (Math.max(0, p.cash) / max) * PLOT_H,
        totalY: this.baseY - (Math.max(0, total) / max) * PLOT_H,
        hitX,
        hitW: Math.max(1, hitEnd - hitX),
        monthLabel: d.toLocaleDateString(lang, { month: 'short' }),
        fullLabel,
        aria: `${fullLabel} — ${this.i18n.t('dash.cash')}: ${fmtMoney(p.cash, this.i18n)}, ` +
          `${this.i18n.t('dash.online')}: ${fmtMoney(p.online, this.i18n)}, ` +
          `${this.i18n.t('dash.total')}: ${fmtMoney(total, this.i18n)}`,
        point: p,
      };
    });
  });

  private path(ys: (p: ReturnType<MonthlyRevenueChart['points']>[number]) => number): string {
    return this.points().map((p, i) => `${i === 0 ? 'M' : 'L'}${p.x.toFixed(1)},${ys(p).toFixed(1)}`).join(' ');
  }

  protected readonly cashLinePath = computed(() => this.path((p) => p.cashY));
  protected readonly totalLinePath = computed(() => this.path((p) => p.totalY));

  /** Cash band: baseline up to the cash edge. */
  protected readonly cashAreaPath = computed(() => {
    const pts = this.points();
    if (!pts.length) return '';
    return `${this.cashLinePath()} L${pts[pts.length - 1].x.toFixed(1)},${this.baseY} L${pts[0].x.toFixed(1)},${this.baseY} Z`;
  });

  /** Online band: between the cash edge and the stack top. */
  protected readonly onlineAreaPath = computed(() => {
    const pts = this.points();
    if (!pts.length) return '';
    const back = [...pts].reverse().map((p) => `L${p.x.toFixed(1)},${p.cashY.toFixed(1)}`).join(' ');
    return `${this.totalLinePath()} ${back} Z`;
  });

  protected readonly endPoint = computed(() => {
    const pts = this.points();
    if (!pts.length || this.isEmpty()) return null;
    const last = pts[pts.length - 1];
    return { x: last.x, y: last.totalY, label: fmtCompact(last.point.cash + last.point.online, this.i18n) };
  });

  protected readonly hoverData = computed(() => {
    const i = this.hover();
    if (i === null) return null;
    const p = this.points()[i];
    if (!p) return null;
    return {
      leftPct: (p.x / W) * 100,
      title: p.fullLabel,
      cash: fmtMoney(p.point.cash, this.i18n),
      online: fmtMoney(p.point.online, this.i18n),
      total: fmtMoney(p.point.cash + p.point.online, this.i18n),
    };
  });

  protected money(v: number): string {
    return fmtMoney(v, this.i18n);
  }
}

/* ------------------------------------------------------------------------- *
 * Students per course — horizontal bars (HTML rows, RTL flips for free).    *
 * ------------------------------------------------------------------------- */

@Component({
  selector: 'app-course-enrollment-chart',
  imports: [TPipe],
  template: `
    <div class="chart-head">
      <h3>{{ 'dash.studentsPerCourse' | t }}</h3>
    </div>

    <div class="hbar-list">
      @for (r of rows(); track r.course.courseId; let i = $index) {
        <div class="hbar-row" [style.--i]="i">
          <span class="hbar-label" [title]="r.course.courseTitle">{{ r.course.courseTitle }}</span>
          <span class="hbar-track">
            <span class="hbar-fill" [style.width.%]="r.pct"></span>
          </span>
          <span class="hbar-value" dir="ltr">{{ r.valueText }}</span>
        </div>
      } @empty {
        <p class="muted">{{ 'dash.noData' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .chart-head { display: flex; align-items: center; gap: 0.6rem; margin-bottom: 0.6rem; }
    .chart-head h3 { margin: 0; font-size: 1.02rem; flex: 1; }
    .hbar-list { display: flex; flex-direction: column; gap: 0.55rem; }
    .hbar-row { display: flex; align-items: center; gap: 0.7rem; }
    .hbar-label {
      flex: 0 0 34%; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
      font-size: 0.88rem;
    }
    .hbar-track { flex: 1; height: 14px; border-radius: 5px; background: var(--raised); overflow: hidden; }
    .hbar-fill {
      display: block; height: 100%; border-radius: 5px;
      background: var(--brand);
      animation: hbar-grow 0.6s cubic-bezier(0.25, 0.9, 0.3, 1) both;
      animation-delay: calc(var(--i) * 60ms);
      transform-origin: left center;
    }
    :host-context(html[dir='rtl']) .hbar-fill { transform-origin: right center; }
    @keyframes hbar-grow { from { transform: scaleX(0); } }
    .hbar-value { flex: 0 0 2.5rem; text-align: end; font-weight: 650; font-size: 0.9rem; }
  `,
})
export class CourseEnrollmentChart {
  private readonly i18n = inject(I18n);

  readonly data = input.required<CourseEnrollment[]>();

  protected readonly rows = computed(() => {
    const data = this.data();
    const max = Math.max(...data.map((c) => c.activeStudents), 1);
    return data.map((course) => ({
      course,
      pct: (course.activeStudents / max) * 100,
      valueText: fmtInt(course.activeStudents, this.i18n),
    }));
  });
}
