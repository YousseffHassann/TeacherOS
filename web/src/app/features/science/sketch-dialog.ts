import { Component, output, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { TPipe } from '../../core/i18n';
import { SketchPad } from './sketch-pad';

/**
 * Full-screen drawing pad for teachers: sketch a figure (a graph, a molecule, a cell…) and get
 * it back as a PNG file, ready to attach to the question like any uploaded image.
 */
@Component({
  selector: 'app-sketch-dialog',
  imports: [TPipe, SketchPad],
  template: `
    <div class="backdrop" (click)="closed.emit()">
      <div class="sheet card" role="dialog" aria-modal="true" (click)="$event.stopPropagation()">
        <div class="head">
          <h3>{{ 'science.drawFigure' | t }}</h3>
          <button type="button" class="btn btn-outline" (click)="closed.emit()">{{ 'common.cancel' | t }}</button>
          <button type="button" class="btn" [disabled]="busy()" (click)="save()">{{ 'science.useDrawing' | t }}</button>
        </div>
        @if (failed()) { <div class="alert alert-danger">{{ 'science.exportFailed' | t }}</div> }
        <app-sketch-pad #pad />
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .backdrop { position: fixed; inset: 0; z-index: 60; background: rgba(10, 16, 28, 0.55); display: grid;
                place-items: center; padding: 0.75rem; overflow-y: auto; }
    .sheet { width: min(980px, 100%); display: grid; gap: 0.6rem; max-height: 100%; overflow-y: auto; }
    .head { display: flex; gap: 0.5rem; align-items: center; flex-wrap: wrap; }
    .head h3 { margin: 0; margin-inline-end: auto; }
  `,
})
export class SketchDialog {
  readonly saved = output<File>();
  readonly closed = output<void>();

  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  private readonly pad = viewChild.required<SketchPad>('pad');

  protected async save(): Promise<void> {
    if (this.pad().isEmpty) {
      this.closed.emit();
      return;
    }
    this.busy.set(true);
    this.failed.set(false);
    try {
      this.saved.emit(await this.pad().exportPng(`sketch-${Date.now()}.png`));
    } catch {
      this.failed.set(true);
    } finally {
      this.busy.set(false);
    }
  }
}
