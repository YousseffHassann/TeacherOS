import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import { Component, input, output, ChangeDetectionStrategy } from '@angular/core';
import { TPipe } from '../../core/i18n';
import { MathText } from './math-text';

export interface OrderItem {
  id: string;
  optionText: string;
}

/** `items` with the entry at `from` moved to `to` (out-of-range moves return the same order). */
export function moveItem<T>(items: readonly T[], from: number, to: number): T[] {
  const next = [...items];
  if (from < 0 || from >= next.length || to < 0 || to >= next.length) return next;
  moveItemInArray(next, from, to);
  return next;
}

/**
 * A rearrange answer: drag an item by its handle (touch, pen or mouse) or step it with the
 * arrows — only the handle starts a drag, so the page still scrolls when the list is touched.
 */
@Component({
  selector: 'app-order-list',
  imports: [CdkDropList, CdkDrag, CdkDragHandle, TPipe, MathText],
  template: `
    <ol class="list" cdkDropList (cdkDropListDropped)="drop($event)">
      @for (item of items(); track item.id; let i = $index; let last = $last) {
        <li class="item" cdkDrag cdkDragLockAxis="y" cdkDragBoundary=".list">
          <span class="handle" cdkDragHandle [attr.aria-label]="'science.dragToReorder' | t">⠿</span>
          <span class="position">{{ i + 1 }}</span>
          <span class="text"><app-math-text [text]="item.optionText" /></span>
          <button type="button" class="step" [disabled]="i === 0" [attr.aria-label]="'science.moveUp' | t"
                  (click)="reordered.emit(move(i, i - 1))">▲</button>
          <button type="button" class="step" [disabled]="last" [attr.aria-label]="'science.moveDown' | t"
                  (click)="reordered.emit(move(i, i + 1))">▼</button>
        </li>
      }
    </ol>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .list { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.4rem; }
    .item { display: flex; align-items: center; gap: 0.5rem; padding: 0.45rem 0.6rem; border: 1px solid var(--line);
            border-radius: 8px; background: var(--card); }
    .handle { cursor: grab; color: var(--ink-faint); font-size: 1.2rem; padding: 0.2rem 0.35rem; touch-action: none; user-select: none; }
    .position { min-width: 1.5rem; height: 1.5rem; border-radius: 50%; background: var(--brand-soft); color: var(--brand-strong);
                display: grid; place-items: center; font-size: 0.78rem; font-weight: 700; }
    .text { flex: 1; min-width: 0; }
    .step { border: 1px solid var(--line); background: var(--card); color: var(--ink-soft); border-radius: 6px;
            width: 2rem; height: 2rem; cursor: pointer; font-size: 0.7rem; }
    .step:disabled { opacity: 0.35; cursor: default; }
    .cdk-drag-preview { box-shadow: 0 6px 18px rgba(0, 0, 0, 0.25); border-color: var(--brand); }
    .cdk-drag-placeholder { opacity: 0.25; }
    .cdk-drag-animating, .list.cdk-drop-list-dragging .item:not(.cdk-drag-placeholder) { transition: transform 180ms ease; }
  `,
})
export class OrderList {
  readonly items = input.required<OrderItem[]>();
  readonly reordered = output<OrderItem[]>();

  protected move(from: number, to: number): OrderItem[] {
    return moveItem(this.items(), from, to);
  }

  protected drop(event: CdkDragDrop<unknown>): void {
    if (event.previousIndex !== event.currentIndex) this.reordered.emit(this.move(event.previousIndex, event.currentIndex));
  }
}
