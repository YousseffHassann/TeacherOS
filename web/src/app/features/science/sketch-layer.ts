import { Component, computed, input, ChangeDetectionStrategy } from '@angular/core';
import {
  AXIS_UNIT, SketchScene, SketchShape, arrowHead, bondOffsets, pointsAttr, safeColor,
} from './sketch-model';

type LineShape = Extract<SketchShape, { t: 'line' }>;

/**
 * Draws a scene inside an `<svg>`: paper, background (grid / axes / the question's image) and
 * the shapes. Everything is bound attribute by attribute from the scene's numbers and
 * `#rrggbb` colours, with presentation attributes only (no CSS), so the same markup can be
 * serialized to a standalone image.
 */
@Component({
  selector: 'g[appSketchLayer]',
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <svg:rect x="0" y="0" [attr.width]="scene().w" [attr.height]="scene().h" fill="#ffffff" />
    @if (scene().bg === 'image' && imageUrl()) {
      <svg:image [attr.href]="imageUrl()" x="0" y="0" [attr.width]="scene().w" [attr.height]="scene().h"
                 preserveAspectRatio="xMidYMid meet" />
    }
    @if (scene().bg === 'grid' || scene().bg === 'axes') {
      @for (x of grid().xs; track x) {
        <svg:line [attr.x1]="x" y1="0" [attr.x2]="x" [attr.y2]="scene().h" stroke="#e3e8f0" stroke-width="1" />
      }
      @for (y of grid().ys; track y) {
        <svg:line x1="0" [attr.y1]="y" [attr.x2]="scene().w" [attr.y2]="y" stroke="#e3e8f0" stroke-width="1" />
      }
    }
    @if (scene().bg === 'axes') {
      <svg:line x1="0" [attr.y1]="scene().h / 2" [attr.x2]="scene().w" [attr.y2]="scene().h / 2" stroke="#526075" stroke-width="1.6" />
      <svg:line [attr.x1]="scene().w / 2" y1="0" [attr.x2]="scene().w / 2" [attr.y2]="scene().h" stroke="#526075" stroke-width="1.6" />
      @for (tick of grid().ticks; track $index) {
        <svg:text [attr.x]="tick.x" [attr.y]="tick.y" font-size="11" font-family="sans-serif" fill="#7d8a9e"
                  text-anchor="middle" dominant-baseline="central">{{ tick.label }}</svg:text>
      }
    }

    @for (shape of scene().shapes; track $index) {
      @switch (shape.t) {
        @case ('path') {
          <svg:polyline [attr.points]="points(shape.p)" fill="none" [attr.stroke]="ink(shape.c)"
                        [attr.stroke-width]="shape.s" stroke-linecap="round" stroke-linejoin="round" />
        }
        @case ('poly') {
          @if (shape.closed) {
            <svg:polygon [attr.points]="points(shape.p)" [attr.fill]="fill(shape.f)" [attr.stroke]="ink(shape.c)"
                         [attr.stroke-width]="shape.s" stroke-linejoin="round" />
          } @else {
            <svg:polyline [attr.points]="points(shape.p)" fill="none" [attr.stroke]="ink(shape.c)"
                          [attr.stroke-width]="shape.s" stroke-linecap="round" stroke-linejoin="round" />
          }
        }
        @case ('line') {
          @for (offset of offsets(shape); track $index) {
            <svg:line [attr.x1]="shape.x1 + offset[0]" [attr.y1]="shape.y1 + offset[1]"
                      [attr.x2]="shape.x2 + offset[0]" [attr.y2]="shape.y2 + offset[1]"
                      [attr.stroke]="ink(shape.c)" [attr.stroke-width]="shape.s" stroke-linecap="round" />
          }
          @if (shape.arrow) {
            <svg:polygon [attr.points]="head(shape)" [attr.fill]="ink(shape.c)" [attr.stroke]="ink(shape.c)"
                         [attr.stroke-width]="shape.s" stroke-linejoin="round" />
          }
        }
        @case ('rect') {
          <svg:rect [attr.x]="shape.x" [attr.y]="shape.y" [attr.width]="shape.w" [attr.height]="shape.h"
                    [attr.fill]="fill(shape.f)" [attr.stroke]="ink(shape.c)" [attr.stroke-width]="shape.s" />
        }
        @case ('ellipse') {
          <svg:ellipse [attr.cx]="shape.x + shape.w / 2" [attr.cy]="shape.y + shape.h / 2"
                       [attr.rx]="shape.w / 2" [attr.ry]="shape.h / 2"
                       [attr.fill]="fill(shape.f)" [attr.stroke]="ink(shape.c)" [attr.stroke-width]="shape.s" />
        }
        @case ('text') {
          <svg:text [attr.x]="shape.x" [attr.y]="shape.y" [attr.font-size]="shape.size" font-family="sans-serif"
                    font-weight="600" [attr.fill]="ink(shape.c)" text-anchor="middle"
                    dominant-baseline="central">{{ shape.text }}</svg:text>
        }
      }
    }
  `,
})
export class SketchLayer {
  readonly scene = input.required<SketchScene>({ alias: 'appSketchLayer' });
  /** Shown when the scene's background is 'image' (a Drawing question's first figure). */
  readonly imageUrl = input<string | null>(null);

  /** Grid lines step out from the centre so they always line up with the axes. */
  protected readonly grid = computed(() => {
    const { w, h } = this.scene();
    const xs: number[] = [];
    const ys: number[] = [];
    const ticks: { x: number; y: number; label: string }[] = [];
    // A number sitting on the canvas edge would be cut in half, so the outermost ones are skipped.
    const labelled = (k: number, position: number, size: number) =>
      k !== 0 && k % 2 === 0 && position >= 16 && position <= size - 16;
    for (let k = -Math.floor(w / 2 / AXIS_UNIT); k * AXIS_UNIT <= w / 2; k++) {
      const x = w / 2 + k * AXIS_UNIT;
      xs.push(x);
      if (labelled(k, x, w)) ticks.push({ x, y: h / 2 + 12, label: String(k) });
    }
    for (let k = -Math.floor(h / 2 / AXIS_UNIT); k * AXIS_UNIT <= h / 2; k++) {
      const y = h / 2 - k * AXIS_UNIT;
      ys.push(y);
      if (labelled(k, y, h)) ticks.push({ x: w / 2 - 12, y, label: String(k) });
    }
    return { xs, ys, ticks };
  });

  protected readonly points = pointsAttr;
  protected readonly offsets = bondOffsets;
  protected ink(color: string): string {
    return safeColor(color);
  }
  protected fill(color: string | undefined): string {
    return color ? safeColor(color, 'none') : 'none';
  }
  protected head(shape: LineShape): string {
    return arrowHead(shape.x1, shape.y1, shape.x2, shape.y2, 8 + shape.s * 2.5);
  }
}

/** A finished drawing, read-only — what the teacher grades and the student reviews. */
@Component({
  selector: 'app-sketch-view',
  imports: [SketchLayer],
  template: `
    <svg [attr.viewBox]="'0 0 ' + scene().w + ' ' + scene().h" role="img">
      <g [appSketchLayer]="scene()" [imageUrl]="imageUrl()"></g>
    </svg>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; max-width: 640px; }
    svg { display: block; width: 100%; height: auto; border: 1px solid var(--line); border-radius: 8px; background: #fff; }
  `,
})
export class SketchView {
  readonly scene = input.required<SketchScene>();
  readonly imageUrl = input<string | null>(null);
}
