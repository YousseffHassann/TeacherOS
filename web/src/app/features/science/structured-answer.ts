import { Component, computed, input, ChangeDetectionStrategy } from '@angular/core';
import { mediaUrl } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { AnswerReview, QuestionType } from '../../core/models';
import { MathText } from './math-text';
import { BoardPin, PinBoard } from './pin-board';
import { SketchView } from './sketch-layer';
import { parseScene } from './sketch-model';

const STRUCTURED: QuestionType[] = ['Ordering', 'Labeling', 'Drawing'];

/** Question types whose answer is not a line of text and needs <app-structured-answer>. */
export function isStructured(type: QuestionType): boolean {
  return STRUCTURED.includes(type);
}

/**
 * A submitted Ordering / Labeling / Drawing answer, for the teacher's results page and the
 * student's review alike: the sequence with each position marked, the map with each pin
 * marked, or the sketch itself. The marks come from the server (keyOptions).
 */
@Component({
  selector: 'app-structured-answer',
  imports: [TPipe, MathText, PinBoard, SketchView],
  template: `
    @switch (answer().questionType) {
      @case ('Ordering') {
        <ol class="rows">
          @for (row of answer().keyOptions ?? []; track row.id) {
            <li class="row" [class.ok]="row.givenCorrect" [class.bad]="!row.givenCorrect">
              <span class="mark">{{ row.givenCorrect ? '✓' : '✗' }}</span>
              <span class="given"><app-math-text [text]="row.given ?? '—'" /></span>
              @if (!row.givenCorrect) {
                <span class="key">→ <app-math-text [text]="row.optionText" /></span>
              }
            </li>
          }
        </ol>
      }
      @case ('Labeling') {
        @if (boardImage(); as url) {
          <app-pin-board [imageUrl]="url" [pins]="pins()" />
        }
        <ol class="rows">
          @for (row of answer().keyOptions ?? []; track row.id) {
            <li class="row" [class.ok]="row.givenCorrect" [class.bad]="!row.givenCorrect">
              <span class="mark">{{ row.givenCorrect ? '✓' : '✗' }}</span>
              <span class="given">{{ row.given ?? '—' }}</span>
              @if (!row.givenCorrect) { <span class="key">→ {{ row.optionText }}</span> }
            </li>
          }
        </ol>
      }
      @case ('Drawing') {
        @if (scene(); as drawing) {
          <app-sketch-view [scene]="drawing" [imageUrl]="boardImage()" />
        } @else if (!answer().answerPhotos?.length) {
          <!-- With photos attached, the drawing was made on paper: the page shows them instead. -->
          <p class="muted">{{ 'science.noDrawing' | t }}</p>
        }
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: grid; gap: 0.5rem; margin: 0.4rem 0; }
    .rows { margin: 0; padding: 0; list-style: none; counter-reset: row; display: grid; gap: 0.3rem; }
    .row { counter-increment: row; display: flex; flex-wrap: wrap; align-items: baseline; gap: 0.45rem; padding: 0.3rem 0.6rem;
           border-radius: 8px; border: 1px solid var(--line); }
    .row::before { content: counter(row) '.'; color: var(--ink-faint); font-size: 0.85rem; min-width: 1.4rem; }
    .row.ok { background: var(--ok-bg); border-color: transparent; }
    .row.bad { background: var(--danger-bg); border-color: transparent; }
    .ok .mark { color: var(--ok); } .bad .mark { color: var(--danger); }
    .mark { font-weight: 700; }
    .key { color: var(--ink-soft); font-size: 0.9rem; }
  `,
})
export class StructuredAnswer {
  readonly answer = input.required<AnswerReview>();

  /** Pins sit on (and drawings may be made over) the question's first figure. */
  protected readonly boardImage = computed(() => {
    const first = this.answer().images[0];
    return first ? mediaUrl(first.url) : null;
  });

  protected readonly pins = computed<BoardPin[]>(() =>
    (this.answer().keyOptions ?? []).map((row, i) => ({
      number: i + 1,
      x: row.pinX ?? 0,
      y: row.pinY ?? 0,
      state: row.givenCorrect ? 'ok' : 'bad',
    })),
  );

  protected readonly scene = computed(() => parseScene(this.answer().answerData));
}
