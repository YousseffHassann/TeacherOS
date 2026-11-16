import { Component, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { TPipe } from '../../core/i18n';
import { SYMBOL_GROUPS, SymbolGroupId, SymbolKey } from './science-symbols';

/** The on-screen symbol keyboard: tabs per subject, one button per symbol. */
@Component({
  selector: 'app-symbol-palette',
  imports: [TPipe],
  template: `
    <div class="tabs" role="tablist">
      @for (group of groups; track group.id) {
        <button type="button" role="tab" class="tab" [class.on]="group.id === active()"
                [attr.aria-selected]="group.id === active()" (click)="active.set(group.id)">
          {{ 'science.group.' + group.id | t }}
        </button>
      }
    </div>
    <div class="keys">
      @for (key of keys(); track key.label) {
        <!-- mousedown is cancelled so the text field keeps its focus and selection -->
        <button type="button" class="key" [class.wide]="key.label.length > 5"
                (mousedown)="$event.preventDefault()" (click)="pick.emit(key)">{{ key.label }}</button>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; border: 1px solid var(--line); border-radius: 10px; background: var(--raised); padding: 0.4rem; }
    .tabs { display: flex; gap: 0.25rem; overflow-x: auto; padding-bottom: 0.35rem; scrollbar-width: thin; }
    .tab { border: 0; background: none; color: var(--ink-soft); font: inherit; font-size: 0.8rem; font-weight: 600;
           padding: 0.25rem 0.6rem; border-radius: 999px; cursor: pointer; white-space: nowrap; }
    .tab.on { background: var(--brand); color: var(--on-brand); }
    .keys { display: flex; flex-wrap: wrap; gap: 0.3rem; direction: ltr; }
    .key { min-width: 2.4rem; height: 2.2rem; padding: 0 0.45rem; border: 1px solid var(--line-strong); border-radius: 8px;
           background: var(--card); color: var(--ink); font-size: 0.95rem; cursor: pointer; font-family: inherit; }
    .key.wide { font-size: 0.78rem; }
    .key:hover { border-color: var(--brand); color: var(--brand); }
  `,
})
export class SymbolPalette {
  readonly pick = output<SymbolKey>();

  protected readonly groups = SYMBOL_GROUPS;
  protected readonly active = signal<SymbolGroupId>('math');
  protected keys(): SymbolKey[] {
    return SYMBOL_GROUPS.find((group) => group.id === this.active())?.keys ?? [];
  }
}
