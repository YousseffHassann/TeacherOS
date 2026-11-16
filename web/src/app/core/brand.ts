import { Component, input, ChangeDetectionStrategy } from '@angular/core';
import { TPipe } from './i18n';

/**
 * The Muthabr lockup: a rising sun over an open book (perseverance pays off at
 * dawn) next to the name in the current language, with the other script as a
 * small caption so the mark reads the same to Arabic and English users.
 *
 * Colours come from the theme tokens, so the mark follows light/dark and any
 * later brand change on its own. `tone="brand"` paints the name with the brand
 * gradient (login hero); the default inherits the host's text colour.
 */
@Component({
  selector: 'app-brand',
  imports: [TPipe],
  template: `
    <span [class]="'lockup size-' + size() + ' tone-' + tone()">
      <svg class="mark" viewBox="0 0 48 48" aria-hidden="true" focusable="false">
        <defs>
          <linearGradient [attr.id]="gid" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0" style="stop-color: var(--brand-2)" />
            <stop offset="1" style="stop-color: var(--brand-strong)" />
          </linearGradient>
        </defs>
        <rect width="48" height="48" rx="13" [attr.fill]="'url(#' + gid + ')'" />
        <!-- sun -->
        <circle cx="24" cy="21.5" r="6.5" class="ink" />
        <path class="ray" d="M24 7.5v3.2M12.6 12.2l2.3 2.3M35.4 12.2l-2.3 2.3M8 21.5h3.2M36.8 21.5H40" />
        <!-- open book -->
        <path class="ink page-a" d="M24 40c-4-3-10-3.6-15-2V24c5-1.6 11-1 15 2z" />
        <path class="ink page-b" d="M24 40c4-3 10-3.6 15-2V24c-5-1.6-11-1-15 2z" />
      </svg>
      <span class="word">
        <span class="name">{{ 'app.name' | t }}</span>
        <span class="alt">{{ 'app.nameAlt' | t }}</span>
      </span>
    </span>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: inline-block; line-height: 1; }
    .lockup { display: inline-flex; align-items: center; gap: 0.6rem; --mark: 36px; }
    .size-sm { --mark: 28px; gap: 0.5rem; }
    .size-lg { --mark: 56px; gap: 0.8rem; }

    .mark { width: var(--mark); height: var(--mark); flex-shrink: 0; filter: drop-shadow(0 1px 2px rgba(20, 30, 60, 0.18)); }
    .ink { fill: var(--on-brand); }
    .page-b { opacity: 0.72; }
    .ray { fill: none; stroke: var(--on-brand); stroke-width: 2.8; stroke-linecap: round; }

    .word { display: flex; flex-direction: column; line-height: 1.05; min-width: 0; }
    .name { font-weight: 800; font-size: 1.25rem; color: inherit; white-space: nowrap; }
    .size-sm .name { font-size: 1.05rem; }
    .size-lg .name { font-size: 1.9rem; }

    /* The caption is the other script - Latin gets tracked small caps, Arabic never does. */
    .alt { font-size: 0.66rem; font-weight: 500; opacity: 0.62; letter-spacing: 0.1em; text-transform: uppercase; white-space: nowrap; }
    .size-sm .alt { font-size: 0.58rem; }
    .size-lg .alt { font-size: 0.8rem; }
    :host-context(html[lang='en']) .alt { letter-spacing: 0; text-transform: none; font-size: 0.78rem; }
    :host-context(html[lang='en']) .size-sm .alt { font-size: 0.68rem; }
    :host-context(html[lang='en']) .size-lg .alt { font-size: 0.95rem; }

    .tone-brand .name {
      background: linear-gradient(90deg, var(--brand), var(--brand-2));
      -webkit-background-clip: text;
      background-clip: text;
      color: transparent;
    }
  `,
})
export class Brand {
  /** Overall scale: `sm` for top bars, `md` for the sidebar, `lg` for hero spots. */
  readonly size = input<'sm' | 'md' | 'lg'>('md');
  /** `ink` inherits the host colour; `brand` paints the name with the brand gradient. */
  readonly tone = input<'ink' | 'brand'>('ink');
  /** Gradient ids must be unique per instance - the sidebar and mobile bar both render one. */
  protected readonly gid = 'brand-g-' + Math.random().toString(36).slice(2, 8);
}
