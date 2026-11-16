import { Component, input, ChangeDetectionStrategy } from '@angular/core';
import { OPTION_STYLES } from '../../core/arena.models';
import { LandingCopy } from './landing-content';

/**
 * The hero illustration: an Arena question on the projector with a phone answering it.
 * Pure presentation, split out so the landing page's own stylesheet stays within the
 * project's per-component style budget.
 */
@Component({
  selector: 'app-landing-stage',
  template: `
    <div class="stage" aria-hidden="true">
      <div class="screen">
        <div class="screen-top">
          <span class="livedot"></span><span>{{ hero().live }}</span>
          <span class="spacer"></span>
          <span>{{ hero().codeLabel }}</span> <span class="code">943913</span>
        </div>
        <div class="screen-meta">
          <span>{{ hero().qindex }} · {{ hero().qmeta }}</span>
          <span class="clock">12</span>
        </div>
        <div class="timebar"><i></i></div>
        <p class="qtext">{{ hero().q }}</p>
        <div class="tiles">
          @for (o of hero().opts; track $index; let i = $index) {
            <div class="tile" [style.background]="styles[i].color"><span class="sh">{{ styles[i].shape }}</span><span>{{ o }}</span></div>
          }
        </div>
      </div>
      <div class="phone">
        <div class="ptop"><span>{{ hero().phoneTop[0] }}</span><span>{{ hero().phoneTop[1] }}</span></div>
        <div class="ptiles">
          @for (s of styles.slice(0, 4); track $index) {
            <div class="pt" [style.background]="s.color">{{ s.shape }}</div>
          }
        </div>
        <p class="plabel">{{ hero().phoneLabel }}</p>
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; }
    p { margin: 0; }
    .spacer { flex: 1; }
    .stage { position: relative; padding-bottom: 4.4rem; }
    .screen { background: var(--card); border: 1px solid var(--line); border-radius: var(--radius); box-shadow: var(--shadow-2); padding: 1.1rem 1.2rem 1.3rem; }
    .screen-top { display: flex; align-items: center; gap: 0.6rem; font-size: 0.78rem; color: var(--ink-faint); }
    .livedot { width: 8px; height: 8px; border-radius: 50%; background: var(--ok); flex: none; animation: blink 1.6s ease-in-out infinite; }
    .code { font-family: ui-monospace, 'Cascadia Mono', Consolas, monospace; letter-spacing: 0.22em; color: var(--brand); font-weight: 700; font-size: 0.95rem; }
    .screen-meta { display: flex; justify-content: space-between; align-items: baseline; margin-top: 0.8rem; font-size: 0.8rem; color: var(--ink-faint); }
    .clock { font-size: 1.5rem; color: var(--brand); font-weight: 800; font-variant-numeric: tabular-nums; }
    .timebar { height: 6px; border-radius: 999px; background: var(--raised); overflow: hidden; margin-top: 0.35rem; }
    .timebar i { display: block; height: 100%; width: 62%; background: var(--brand); border-radius: 999px; animation: drain 9s linear infinite; }
    .qtext { font-weight: 700; font-size: 1.15rem; margin: 0.9rem 0; }
    .tiles { display: grid; grid-template-columns: 1fr 1fr; gap: 0.55rem; }
    .tile { display: flex; align-items: center; gap: 0.55rem; border-radius: 12px; padding: 0.7rem 0.8rem; min-height: 3.1rem; color: #fff; font-weight: 600; font-size: 0.92rem; }
    .tile .sh { font-size: 1rem; opacity: 0.92; }
    .phone { position: absolute; inset-inline-end: -0.75rem; bottom: 0; width: 150px; background: var(--card); border: 1px solid var(--line-strong); border-radius: 20px; box-shadow: var(--shadow-2); padding: 0.6rem 0.55rem 0.75rem; }
    @media (max-width: 460px) { .phone { display: none; } }
    .ptop { display: flex; justify-content: space-between; font-size: 0.62rem; color: var(--ink-faint); padding: 0 0.2rem 0.4rem; }
    .ptiles { display: grid; grid-template-columns: 1fr 1fr; gap: 0.35rem; }
    .pt { height: 2.5rem; border-radius: 9px; display: grid; place-items: center; color: #fff; font-size: 0.85rem; }
    .plabel { text-align: center; font-size: 0.66rem; color: var(--ink-faint); padding-top: 0.45rem; }
    @keyframes blink { 0%, 100% { opacity: 0.35; } 50% { opacity: 1; } }
    @keyframes drain { from { width: 96%; } to { width: 4%; } }
    @media (prefers-reduced-motion: reduce) { .livedot, .timebar i { animation: none; } }
  `,
})
export class LandingStage {
  readonly hero = input.required<LandingCopy['hero']>();
  protected readonly styles = OPTION_STYLES;
}
