import { Component, ElementRef, input, output, viewChild, ChangeDetectionStrategy } from '@angular/core';

export interface BoardPin {
  number: number;
  /** Percent of the image's width / height. */
  x: number;
  y: number;
  state?: 'idle' | 'active' | 'filled' | 'ok' | 'bad';
}

export interface PinPosition {
  index: number;
  x: number;
  y: number;
}

const clampPercent = (value: number) => Math.round(Math.max(0, Math.min(100, value)) * 100) / 100;

/**
 * An image (a map, a cell, a circuit…) with numbered pins on it. Positions are percentages, so
 * a pin stays on the same spot at any display size. Editable: click the image to drop a pin,
 * drag a pin to move it. Otherwise pins are just selectable.
 */
@Component({
  selector: 'app-pin-board',
  template: `
    <div #board class="board" [class.editable]="editable()" (click)="onBoardClick($event)">
      <img [src]="imageUrl()" alt="" draggable="false" />
      @for (pin of pins(); track $index) {
        <button type="button" class="pin" [class]="'pin ' + (pin.state ?? 'idle')"
                [style.left.%]="pin.x" [style.top.%]="pin.y"
                (pointerdown)="startDrag($event, $index)" (pointermove)="drag($event)" (pointerup)="endDrag($event)"
                (pointercancel)="endDrag($event)" (click)="onPinClick($event, $index)">{{ pin.number }}</button>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; min-width: 0; }
    /* Pin coordinates are physical (left/top), whatever the page direction. */
    .board { position: relative; display: inline-block; max-width: 100%; line-height: 0; direction: ltr;
             border: 1px solid var(--line); border-radius: 8px; overflow: hidden; user-select: none; -webkit-user-select: none; }
    .board.editable { cursor: crosshair; }
    img { display: block; max-width: 100%; max-height: 560px; width: auto; height: auto; -webkit-user-drag: none; }
    .pin { position: absolute; transform: translate(-50%, -50%); width: 1.7rem; height: 1.7rem; padding: 0; border-radius: 50%;
           border: 2px solid #fff; background: var(--brand); color: var(--on-brand); font: inherit; font-size: 0.8rem; font-weight: 700;
           line-height: 1; cursor: pointer; box-shadow: 0 1px 4px rgba(0, 0, 0, 0.45); touch-action: none; }
    .editable .pin { cursor: grab; }
    .pin.active { outline: 3px solid var(--brand-ring); transform: translate(-50%, -50%) scale(1.2); z-index: 1; }
    .pin.filled { background: var(--ink-soft); }
    .pin.ok { background: var(--ok); }
    .pin.bad { background: var(--danger); }
  `,
})
export class PinBoard {
  readonly imageUrl = input.required<string>();
  readonly pins = input.required<BoardPin[]>();
  readonly editable = input(false);

  readonly pinAdded = output<{ x: number; y: number }>();
  readonly pinMoved = output<PinPosition>();
  readonly pinSelected = output<number>();

  private readonly board = viewChild.required<ElementRef<HTMLElement>>('board');
  private dragging: { index: number; pointerId: number; moved: boolean } | null = null;

  protected onBoardClick(event: MouseEvent): void {
    if (this.editable()) this.pinAdded.emit(this.toPercent(event));
  }

  protected onPinClick(event: MouseEvent, index: number): void {
    event.stopPropagation(); // a click on a pin never drops another pin beneath it
    this.pinSelected.emit(index);
  }

  protected startDrag(event: PointerEvent, index: number): void {
    if (!this.editable()) return;
    (event.target as HTMLElement).setPointerCapture(event.pointerId);
    this.dragging = { index, pointerId: event.pointerId, moved: false };
  }

  protected drag(event: PointerEvent): void {
    if (!this.dragging || event.pointerId !== this.dragging.pointerId) return;
    this.dragging.moved = true;
    this.pinMoved.emit({ index: this.dragging.index, ...this.toPercent(event) });
  }

  protected endDrag(event: PointerEvent): void {
    if (this.dragging?.pointerId === event.pointerId) this.dragging = null;
  }

  private toPercent(event: MouseEvent): { x: number; y: number } {
    const rect = this.board().nativeElement.getBoundingClientRect();
    return {
      x: clampPercent(((event.clientX - rect.left) / rect.width) * 100),
      y: clampPercent(((event.clientY - rect.top) / rect.height) * 100),
    };
  }
}
