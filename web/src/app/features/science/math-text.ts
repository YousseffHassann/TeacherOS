import { Component, Injectable, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';

/** A run of question text: plain, or a LaTeX formula (`display` = its own centered line). */
export interface MathSegment {
  text: string;
  math: boolean;
  display: boolean;
}

/**
 * Splits text into plain runs and `$…$` / `$$…$$` formulas. Prices must survive — "$5 and $10"
 * is not math — so inline math follows the usual rules: the opening `$` hugs the formula, the
 * closing `$` hugs it too and is not followed by a digit, and a formula never spans lines.
 * `\$` is a literal dollar sign.
 */
export function splitMath(text: string | null | undefined): MathSegment[] {
  const source = text ?? '';
  const segments: MathSegment[] = [];
  let plain = '';
  const flushPlain = () => {
    if (plain) segments.push({ text: plain, math: false, display: false });
    plain = '';
  };

  let i = 0;
  while (i < source.length) {
    const ch = source[i];
    if (ch === '\\' && source[i + 1] === '$') {
      plain += '$';
      i += 2;
      continue;
    }
    if (ch !== '$') {
      plain += ch;
      i++;
      continue;
    }

    const display = source[i + 1] === '$';
    const open = display ? 2 : 1;
    const end = findClosing(source, i + open, display);
    if (end < 0) {
      plain += ch;
      i++;
      continue;
    }
    flushPlain();
    segments.push({ text: source.slice(i + open, end).trim(), math: true, display });
    i = end + open;
  }
  flushPlain();
  return segments;
}

function findClosing(source: string, from: number, display: boolean): number {
  if (display) {
    const end = source.indexOf('$$', from);
    return end > from ? end : -1;
  }
  if (from >= source.length || /\s/.test(source[from])) return -1;
  for (let j = from; j < source.length; j++) {
    const ch = source[j];
    if (ch === '\n') return -1;
    if (ch === '\\') {
      j++; // skip the escaped character (\$ inside a formula)
      continue;
    }
    if (ch !== '$') continue;
    const hugs = j > from && !/\s/.test(source[j - 1]);
    const beforeDigit = /\d/.test(source[j + 1] ?? '');
    return hugs && !beforeDigit ? j : -1;
  }
  return -1;
}

/** True when the caret sits inside an unclosed `$…` — i.e. a palette symbol needs no new delimiters. */
export function caretInsideMath(text: string, caret: number): boolean {
  let open = false;
  for (let i = 0; i < caret && i < text.length; i++) {
    if (text[i] === '\\') i++;
    else if (text[i] === '$') open = !open;
  }
  return open;
}

type Katex = typeof import('katex').default;

/**
 * KaTeX (+ its mhchem chemistry extension and stylesheet) is only fetched the first time a
 * formula actually appears, so pages without math pay nothing for it.
 */
@Injectable({ providedIn: 'root' })
export class KatexLoader {
  readonly katex = signal<Katex | null>(null);
  private loading = false;

  load(): void {
    if (this.loading) return;
    this.loading = true;
    import('katex')
      .then(async (module) => {
        await import('katex/contrib/mhchem');
        this.addStylesheet();
        this.katex.set(module.default);
      })
      .catch(() => (this.loading = false)); // offline blip: formulas stay as source, retry next time
  }

  private addStylesheet(): void {
    if (typeof document === 'undefined' || document.getElementById('katex-css')) return;
    const link = document.createElement('link');
    link.id = 'katex-css';
    link.rel = 'stylesheet';
    link.href = 'katex.css'; // the non-injected bundle declared in angular.json
    document.head.appendChild(link);
  }
}

interface RenderedSegment extends MathSegment {
  html: SafeHtml | null;
}

/** Text with its `$…$` formulas typeset: math, chemistry (`\ce{…}`), units (`\pu{…}`). */
@Component({
  selector: 'app-math-text',
  template: `@for (seg of rendered(); track $index) {@if (seg.html) {<span class="formula" [class.display]="seg.display" [innerHTML]="seg.html"></span>} @else {<span>{{ seg.math ? '$' + seg.text + '$' : seg.text }}</span>}}`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { white-space: pre-wrap; overflow-wrap: anywhere; }
    /* Formulas always read left-to-right, even inside Arabic text. */
    .formula { direction: ltr; unicode-bidi: isolate; display: inline-block; max-width: 100%; }
    .formula.display { display: block; text-align: center; margin: 0.4rem 0; overflow-x: auto; }
  `,
})
export class MathText {
  readonly text = input<string | null | undefined>('');

  private readonly loader = inject(KatexLoader);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly segments = computed(() => splitMath(this.text()));

  protected readonly rendered = computed<RenderedSegment[]>(() => {
    const katex = this.loader.katex();
    return this.segments().map((seg) => ({
      ...seg,
      html: seg.math && katex ? this.typeset(katex, seg) : null,
    }));
  });

  constructor() {
    effect(() => {
      if (this.segments().some((seg) => seg.math)) this.loader.load();
    });
  }

  private typeset(katex: Katex, seg: MathSegment): SafeHtml {
    // KaTeX escapes its input and, with trust off, emits no links, scripts or external
    // resources — its markup is safe to bind; Angular's sanitizer would only strip the inline
    // styles the layout depends on. maxExpand bounds macro bombs.
    const html = katex.renderToString(seg.text, {
      displayMode: seg.display,
      throwOnError: false,
      strict: 'ignore',
      trust: false,
      maxExpand: 300,
      maxSize: 12,
    });
    return this.sanitizer.bypassSecurityTrustHtml(html);
  }
}
