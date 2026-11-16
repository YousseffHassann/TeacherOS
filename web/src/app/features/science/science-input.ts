import { Component, ElementRef, computed, input, model, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { TPipe } from '../../core/i18n';
import { MathText, splitMath } from './math-text';
import { SymbolKey, insertSymbol } from './science-symbols';
import { SymbolPalette } from './symbol-palette';

/**
 * A text field that can write science: a ∑ button opens the symbol keyboard (math, functions,
 * chemistry, biochemistry, physics), symbols go in at the caret as `$…$` LaTeX, and whatever
 * the field holds is typeset live underneath.
 */
@Component({
  selector: 'app-science-input',
  imports: [TPipe, MathText, SymbolPalette],
  template: `
    <div class="row">
      @if (multiline()) {
        <textarea #field [rows]="rows()" [value]="value() ?? ''" [placeholder]="placeholder()"
                  [attr.maxlength]="maxlength()" [attr.aria-label]="label()" dir="auto"
                  (input)="value.set(field.value)"></textarea>
      } @else {
        <input #field type="text" [value]="value() ?? ''" [placeholder]="placeholder()"
               [attr.maxlength]="maxlength()" [attr.aria-label]="label()" dir="auto"
               (input)="value.set(field.value)" />
      }
      <button type="button" class="toggle" [class.on]="open()" [attr.aria-expanded]="open()"
              [title]="'science.symbols' | t" [attr.aria-label]="'science.symbols' | t"
              (mousedown)="$event.preventDefault()" (click)="open.set(!open())">∑</button>
    </div>
    @if (open()) {
      <app-symbol-palette (pick)="insert($event)" />
    }
    @if (hasMath()) {
      <div class="preview"><app-math-text [text]="value()" /></div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    /* minmax(0, 1fr): the keyboard's row of tabs scrolls inside the field's width instead of
       stretching the whole field past a phone screen. */
    :host { display: grid; grid-template-columns: minmax(0, 1fr); gap: 0.35rem; min-width: 0; }
    .row { display: flex; gap: 0.35rem; align-items: flex-start; }
    textarea, input { flex: 1; min-width: 0; width: 100%; border: 1px solid var(--line); border-radius: 8px;
                      padding: 0.5rem 0.7rem; font: inherit; background: var(--card); color: var(--ink); }
    .toggle { flex: none; width: 2.3rem; height: 2.3rem; border: 1px solid var(--line); border-radius: 8px;
              background: var(--card); color: var(--ink-soft); font-size: 1.05rem; cursor: pointer; }
    .toggle.on, .toggle:hover { border-color: var(--brand); color: var(--brand); background: var(--brand-soft); }
    .preview { border: 1px dashed var(--line-strong); border-radius: 8px; padding: 0.45rem 0.7rem;
               background: var(--card); overflow-x: auto; }
  `,
})
export class ScienceInput {
  readonly value = model<string | null>('');
  readonly multiline = input(false);
  readonly rows = input(2);
  readonly placeholder = input('');
  readonly maxlength = input<number | null>(null);
  readonly label = input<string | null>(null);

  protected readonly open = signal(false);
  protected readonly hasMath = computed(() => splitMath(this.value()).some((segment) => segment.math));

  private readonly field = viewChild<ElementRef<HTMLInputElement | HTMLTextAreaElement>>('field');

  protected insert(key: SymbolKey): void {
    const element = this.field()?.nativeElement;
    if (!element) return;
    const text = element.value;
    const result = insertSymbol(text, element.selectionStart ?? text.length, element.selectionEnd ?? text.length, key);
    const limit = this.maxlength();
    if (limit !== null && result.text.length > limit) return;
    // Write the DOM first so the caret can be placed now; the model then agrees with it.
    element.value = result.text;
    element.focus();
    element.setSelectionRange(result.caret, result.caret);
    this.value.set(result.text);
  }
}
