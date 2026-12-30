import { Component, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { ThemeService } from '../core/theme';

interface Particle {
  id: number;
  x: number;
  y: number;
  left: number;
  top: number;
}

let nextId = 0;

/**
 * Pixel moon/sun theme switch: dotted SVG icons, a springy sliding knob whose
 * glow swaps blue (dark) for amber (light), and a short particle dissolve on
 * toggle. Drives the existing ThemeService, so persistence, the OS-preference
 * default and the `data-theme` tokens all keep working unchanged.
 * `size="sm"` is the navbar size; `size="lg"` suits settings/hero spots.
 */
@Component({
  selector: 'app-theme-switch',
  template: `
    <button
      type="button"
      class="ts-track"
      [class.is-light]="!theme.isDark()"
      [class.is-sm]="size() === 'sm'"
      (click)="toggle()"
      [attr.aria-label]="ariaLabel()"
      [title]="ariaLabel()"
      [attr.aria-pressed]="theme.isDark()"
    >
      <span class="ts-knob">
        <svg class="ts-icon ts-moon" viewBox="0 0 52 52" aria-hidden="true">
          <defs>
            <pattern [id]="moonDots" width="5" height="5" patternUnits="userSpaceOnUse">
              <circle cx="2.2" cy="2.2" r="1.9" fill="#f4f6ff" />
            </pattern>
          </defs>
          <path [attr.fill]="'url(#' + moonDots + ')'" d="M34 5a21 21 0 1 0 13 27A17 17 0 0 1 34 5z" />
          <path [attr.fill]="'url(#' + moonDots + ')'" d="M40 6l1.6 4.4L46 12l-4.4 1.6L40 18l-1.6-4.4L34 12l4.4-1.6z" />
        </svg>
        <svg class="ts-icon ts-sun" viewBox="0 0 52 52" aria-hidden="true">
          <defs>
            <pattern [id]="sunDots" width="5" height="5" patternUnits="userSpaceOnUse">
              <circle cx="2.2" cy="2.2" r="1.9" fill="#3a332a" />
            </pattern>
          </defs>
          <g [attr.fill]="'url(#' + sunDots + ')'">
            <circle cx="26" cy="26" r="10" />
            <rect x="24" y="3" width="4" height="8" rx="2" />
            <rect x="24" y="41" width="4" height="8" rx="2" />
            <rect x="3" y="24" width="8" height="4" rx="2" />
            <rect x="41" y="24" width="8" height="4" rx="2" />
            <rect x="9" y="9" width="4" height="8" rx="2" transform="rotate(-45 11 13)" />
            <rect x="39" y="35" width="4" height="8" rx="2" transform="rotate(-45 41 39)" />
            <rect x="39" y="9" width="4" height="8" rx="2" transform="rotate(45 41 13)" />
            <rect x="9" y="35" width="4" height="8" rx="2" transform="rotate(45 11 39)" />
          </g>
        </svg>
        @for (p of particles(); track p.id) {
          <span
            class="ts-particle"
            [style.left.%]="p.left"
            [style.top.%]="p.top"
            [style.background]="theme.isDark() ? '#e8edff' : '#2b2b2b'"
            [style.--x]="p.x + 'px'"
            [style.--y]="p.y + 'px'"
          ></span>
        }
      </span>
    </button>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: inline-flex; flex: none; }
    .ts-track {
      --w: 190px; --h: 92px; --pad: 6px; --knob-w: 92px;
      --radius: 28px; --icon: 52px; --glow: 34px;
      position: relative; width: var(--w); height: var(--h);
      border: 0; padding: 0; border-radius: var(--radius); cursor: pointer;
      background: linear-gradient(145deg, #23262f, #191b21);
      box-shadow: inset 0 2px 6px rgba(255,255,255,.06), inset 0 -8px 18px rgba(0,0,0,.55), 0 18px 40px rgba(0,0,0,.45);
      transition: background .8s ease, box-shadow .8s ease;
    }
    .ts-track.is-sm { --w: 76px; --h: 38px; --pad: 3px; --knob-w: 38px; --radius: 12px; --icon: 22px; --glow: 16px; }
    .ts-track.is-light {
      background: linear-gradient(145deg, #ffffff, #eceae6);
      box-shadow: inset 0 2px 6px rgba(255,255,255,.9), inset 0 -8px 18px rgba(0,0,0,.06), 0 18px 40px rgba(120,90,40,.18);
    }
    .ts-track:focus-visible { outline: 2px solid var(--brand); outline-offset: 2px; }
    .ts-knob {
      position: absolute; top: var(--pad); inset-inline-start: var(--pad);
      width: var(--knob-w); height: calc(var(--h) - var(--pad) * 2);
      border-radius: calc(var(--radius) - 5px);
      display: flex; align-items: center; justify-content: center;
      background: linear-gradient(150deg, #333845, #22252e);
      box-shadow: 0 10px 24px rgba(0,0,0,.5), inset 0 1px 0 rgba(255,255,255,.14),
        0 0 var(--glow) rgba(140,170,255,.55), inset -14px 0 26px rgba(140,170,255,.28);
      transition: transform .75s cubic-bezier(.34,1.4,.4,1), background .8s ease, box-shadow .8s ease;
    }
    .ts-track.is-light .ts-knob {
      transform: translateX(calc(var(--w) - var(--knob-w) - var(--pad) * 2));
      background: linear-gradient(150deg, #fffdf8, #f6ecd9);
      box-shadow: 0 10px 24px rgba(150,110,50,.28), inset 0 1px 0 #fff,
        0 0 calc(var(--glow) + 6px) rgba(255,176,66,.75), inset 14px 0 26px rgba(255,176,66,.35);
    }
    /* RTL: knob starts at the inline-start (right) edge, so it slides left. */
    :host-context(html[dir='rtl']) .ts-track.is-light .ts-knob {
      transform: translateX(calc((var(--w) - var(--knob-w) - var(--pad) * 2) * -1));
    }
    .ts-icon { position: absolute; width: var(--icon); height: var(--icon);
      transition: opacity .45s ease, transform .6s cubic-bezier(.34,1.4,.4,1); }
    .ts-moon { opacity: 1; transform: scale(1) rotate(0deg); }
    .ts-sun { opacity: 0; transform: scale(.5) rotate(-50deg); }
    .ts-track.is-light .ts-moon { opacity: 0; transform: scale(.5) rotate(50deg); }
    .ts-track.is-light .ts-sun { opacity: 1; transform: scale(1) rotate(0deg); }
    .ts-particle { position: absolute; width: 4px; height: 4px; border-radius: 50%;
      pointer-events: none; animation: ts-fly .85s cubic-bezier(.17,.67,.35,1) forwards; }
    .ts-track.is-sm .ts-particle { width: 3px; height: 3px; }
    @keyframes ts-fly { to { transform: translate(var(--x), var(--y)) scale(.2); opacity: 0; } }
    @media (prefers-reduced-motion: reduce) {
      .ts-knob, .ts-icon, .ts-track { transition-duration: .01ms; }
      .ts-particle { display: none; }
    }
  `,
})
export class ThemeSwitch {
  protected readonly theme = inject(ThemeService);

  readonly size = input<'lg' | 'sm'>('sm');
  readonly ariaLabel = input('Toggle theme');

  protected readonly particles = signal<Particle[]>([]);

  // Unique per instance: several switches share a page (mobile bar + sidebar),
  // and duplicate SVG pattern ids would make later icons borrow the first fill.
  private readonly uid = ++nextId;
  protected readonly moonDots = `ts-moon-dots-${this.uid}`;
  protected readonly sunDots = `ts-sun-dots-${this.uid}`;

  protected toggle(): void {
    this.theme.toggle();

    const base = this.size() === 'sm' ? 14 : 34;
    const spread = this.size() === 'sm' ? 24 : 58;
    this.particles.set(
      Array.from({ length: 34 }, (_, i) => {
        const angle = Math.random() * Math.PI * 2;
        const dist = base + Math.random() * spread;
        return {
          id: Date.now() + i,
          x: Math.cos(angle) * dist,
          y: Math.sin(angle) * dist * 0.72,
          left: 42 + Math.random() * 16,
          top: 40 + Math.random() * 20,
        };
      }),
    );
    setTimeout(() => this.particles.set([]), 900);
  }
}
