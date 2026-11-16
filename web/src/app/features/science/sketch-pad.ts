import { Component, ElementRef, computed, effect, input, model, signal, untracked, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TPipe } from '../../core/i18n';
import { SketchLayer } from './sketch-layer';
import {
  INK_COLORS, MAX_SKETCH_CHARS, SKETCH_HEIGHT, SKETCH_WIDTH, STAMPS, SketchBackground, SketchScene, SketchShape,
  StampKind, emptyScene, groupBounds, groupOf, hitTest, plotShapes, rotateShape, scaleShape, sceneSize,
  simplifyPath, stampShapes, translateShape,
} from './sketch-model';

type Tool = 'select' | 'pen' | 'line' | 'arrow' | 'rect' | 'ellipse' | 'text' | 'eraser';

const TOOLS: { id: Tool; icon: string }[] = [
  { id: 'select', icon: '⤧' }, { id: 'pen', icon: '✎' }, { id: 'line', icon: '╱' }, { id: 'arrow', icon: '➝' },
  { id: 'rect', icon: '▭' }, { id: 'ellipse', icon: '◯' }, { id: 'text', icon: 'T' }, { id: 'eraser', icon: '⌫' },
];
const QUICK_LABELS = ['C', 'H', 'O', 'N', 'OH', 'CH₃', 'NH₂', 'COOH', 'δ⁺', 'δ⁻', 'x', 'y'];
const HISTORY_LIMIT = 60;

/**
 * The drawing pad: freehand ink, lines / arrows / bonds, boxes, circles, text, ready-made math,
 * chemistry and biochemistry figures, and function plots on a coordinate grid. Works with
 * mouse, pen and touch. The scene is plain data (see sketch-model) bound two-way.
 */
@Component({
  selector: 'app-sketch-pad',
  imports: [FormsModule, TPipe, SketchLayer],
  template: `
    <div class="bar">
      @for (t of tools; track t.id) {
        <button type="button" class="tool" [class.on]="tool() === t.id" [title]="'science.tool.' + t.id | t"
                [attr.aria-label]="'science.tool.' + t.id | t" (click)="pickTool(t.id)">{{ t.icon }}</button>
      }
      <span class="sep"></span>
      @for (c of colors; track c) {
        <button type="button" class="ink" [class.on]="color() === c" [style.background]="c"
                [attr.aria-label]="c" (click)="color.set(c)"></button>
      }
      <select class="pick" [ngModel]="width()" (ngModelChange)="width.set(+$event)" [attr.aria-label]="'science.strokeWidth' | t">
        <option [value]="2">─</option><option [value]="3.5">━</option><option [value]="6">▬</option>
      </select>
      @if (tool() === 'line') {
        <select class="pick" [ngModel]="bond()" (ngModelChange)="bond.set(+$event)" [attr.aria-label]="'science.bond' | t">
          <option [value]="1">—</option><option [value]="2">═</option><option [value]="3">≡</option>
        </select>
      }
      <span class="sep"></span>
      <button type="button" class="tool" [disabled]="!canUndo()" [title]="'science.undo' | t"
              [attr.aria-label]="'science.undo' | t" (click)="undo()">↶</button>
      <button type="button" class="tool" [disabled]="!canRedo()" [title]="'science.redo' | t"
              [attr.aria-label]="'science.redo' | t" (click)="redo()">↷</button>
      <button type="button" class="tool" [disabled]="!scene().shapes.length" [title]="'science.clear' | t"
              [attr.aria-label]="'science.clear' | t" (click)="clear()">🗑</button>
    </div>

    <div class="bar">
      <select class="pick" [ngModel]="scene().bg" (ngModelChange)="setBackground($event)" [attr.aria-label]="'science.background' | t">
        <option value="none">{{ 'science.bg.none' | t }}</option>
        <option value="grid">{{ 'science.bg.grid' | t }}</option>
        <option value="axes">{{ 'science.bg.axes' | t }}</option>
        @if (imageUrl()) { <option value="image">{{ 'science.bg.image' | t }}</option> }
      </select>
      <select #stampSelect class="pick" (change)="addStamp(stampSelect)" [attr.aria-label]="'science.shapes' | t">
        <option value="">＋ {{ 'science.shapes' | t }}</option>
        @for (group of stamps; track group.group) {
          <optgroup [label]="'science.group.' + group.group | t">
            @for (kind of group.kinds; track kind) { <option [value]="kind">{{ 'science.stamp.' + kind | t }}</option> }
          </optgroup>
        }
      </select>
      <span class="plot">
        <span class="fx">f(x) =</span>
        <input class="pick expr" dir="ltr" [(ngModel)]="expression" placeholder="x^2 - 3" (keydown.enter)="plot()"
               [attr.aria-label]="'science.plot' | t" />
        <button type="button" class="tool text-btn" (click)="plot()">{{ 'science.plot' | t }}</button>
      </span>
    </div>

    @if (tool() === 'text') {
      <div class="bar">
        <input class="pick label" [(ngModel)]="label" [placeholder]="'science.textPlaceholder' | t" maxlength="60" dir="auto" />
        @for (quick of quickLabels; track quick) {
          <button type="button" class="chip" (click)="label = quick">{{ quick }}</button>
        }
      </div>
    }
    @if (selection().length) {
      <div class="bar">
        <button type="button" class="tool text-btn" (click)="resize(1.2)">＋ {{ 'science.bigger' | t }}</button>
        <button type="button" class="tool text-btn" (click)="resize(1 / 1.2)">－ {{ 'science.smaller' | t }}</button>
        <button type="button" class="tool text-btn" (click)="rotate(15)">↻ 15°</button>
        <button type="button" class="tool text-btn" (click)="rotate(-15)">↺ 15°</button>
        <button type="button" class="tool text-btn danger" (click)="removeSelection()">{{ 'science.delete' | t }}</button>
      </div>
    }
    @if (notice(); as message) { <p class="notice">{{ message | t }}</p> }

    <svg #canvas class="canvas" [class]="'canvas tool-' + tool()" [attr.viewBox]="'0 0 ' + scene().w + ' ' + scene().h"
         [style.aspect-ratio]="scene().w + ' / ' + scene().h"
         (pointerdown)="down($event)" (pointermove)="move($event)" (pointerup)="up($event)" (pointercancel)="up($event)">
      <g [appSketchLayer]="visible()" [imageUrl]="imageUrl()"></g>
      @if (selectionBox(); as box) {
        <rect data-ui [attr.x]="box.x - 6" [attr.y]="box.y - 6" [attr.width]="box.w + 12" [attr.height]="box.h + 12"
              fill="none" stroke="#2757c7" stroke-width="1.5" stroke-dasharray="6 4" />
      }
    </svg>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: grid; gap: 0.4rem; min-width: 0; }
    .bar { display: flex; flex-wrap: wrap; gap: 0.3rem; align-items: center; }
    .tool { min-width: 2.2rem; height: 2.2rem; border: 1px solid var(--line); border-radius: 8px; background: var(--card);
            color: var(--ink); font-size: 1rem; cursor: pointer; font-family: inherit; }
    .tool.on { border-color: var(--brand); background: var(--brand-soft); color: var(--brand); }
    .tool:disabled { opacity: 0.4; cursor: default; }
    .text-btn { font-size: 0.8rem; padding: 0 0.6rem; }
    .danger { color: var(--danger); border-color: var(--danger); }
    .ink { width: 1.5rem; height: 1.5rem; border-radius: 50%; border: 2px solid var(--card); outline: 1px solid var(--line-strong); cursor: pointer; padding: 0; }
    .ink.on { outline: 2px solid var(--brand); }
    .sep { width: 1px; height: 1.5rem; background: var(--line); margin: 0 0.15rem; }
    .pick { height: 2.2rem; border: 1px solid var(--line); border-radius: 8px; background: var(--card); color: var(--ink);
            padding: 0 0.5rem; font: inherit; font-size: 0.85rem; }
    .plot { display: inline-flex; align-items: center; gap: 0.3rem; direction: ltr; }
    .fx { font-style: italic; color: var(--ink-soft); font-size: 0.85rem; }
    .expr { width: 9rem; } .label { width: 11rem; }
    .chip { border: 1px solid var(--line); border-radius: 999px; background: var(--card); color: var(--ink);
            padding: 0.15rem 0.55rem; font-size: 0.8rem; cursor: pointer; }
    .notice { margin: 0; font-size: 0.82rem; color: var(--warn); }
    .canvas { display: block; width: 100%; height: auto; border: 1px solid var(--line-strong); border-radius: 10px;
              background: #fff; touch-action: none; user-select: none; -webkit-user-select: none; cursor: crosshair; }
    .canvas.tool-select { cursor: default; } .canvas.tool-eraser { cursor: cell; }
  `,
})
export class SketchPad {
  readonly scene = model<SketchScene>(emptyScene());
  /** A figure the student may draw on (adds the "on the image" background). */
  readonly imageUrl = input<string | null>(null);

  protected readonly tools = TOOLS;
  protected readonly colors = INK_COLORS;
  protected readonly stamps = STAMPS;
  protected readonly quickLabels = QUICK_LABELS;

  protected readonly tool = signal<Tool>('pen');
  protected readonly color = signal<string>(INK_COLORS[0]);
  protected readonly width = signal(3.5);
  protected readonly bond = signal(1);
  protected readonly selection = signal<number[]>([]);
  protected readonly notice = signal<string | null>(null);
  protected expression = '';
  protected label = '';

  /** The shape being drawn right now; shown on top of the scene until the pointer lifts. */
  private readonly draft = signal<SketchShape | null>(null);
  private readonly undoStack = signal<SketchScene[]>([]);
  private readonly redoStack = signal<SketchScene[]>([]);
  private readonly canvas = viewChild.required<ElementRef<SVGSVGElement>>('canvas');

  private pointerId: number | null = null;
  private last: [number, number] | null = null;
  private beforeGesture: SketchScene | null = null;
  private nextGroup = Date.now() % 1_000_000;
  private imageHeight = SKETCH_HEIGHT;

  protected readonly canUndo = computed(() => this.undoStack().length > 0);
  protected readonly canRedo = computed(() => this.redoStack().length > 0);
  protected readonly visible = computed<SketchScene>(() => {
    const draft = this.draft();
    return draft ? { ...this.scene(), shapes: [...this.scene().shapes, draft] } : this.scene();
  });
  protected readonly selectionBox = computed(() => {
    const shapes = this.scene().shapes;
    return groupBounds(this.selection().flatMap((i) => (shapes[i] ? [shapes[i]] : [])));
  });

  constructor() {
    // Drawing on the question's image: the canvas takes the image's proportions so ink and
    // picture stay aligned at every size — and it is the default when there is an image.
    effect(() => {
      const url = this.imageUrl();
      if (!url || typeof Image === 'undefined') return;
      const probe = new Image();
      probe.onload = () => {
        if (!probe.naturalWidth) return;
        this.imageHeight = Math.round(Math.max(300, Math.min(1000, (SKETCH_WIDTH * probe.naturalHeight) / probe.naturalWidth)));
        const current = untracked(this.scene);
        if (current.shapes.length === 0 && (current.bg === 'none' || current.bg === 'image'))
          this.scene.set({ ...current, bg: 'image', h: this.imageHeight });
      };
      probe.src = url;
    });
  }

  // ------------------------------------------------------------ toolbar actions

  protected pickTool(tool: Tool): void {
    this.tool.set(tool);
    if (tool !== 'select') this.selection.set([]);
    this.notice.set(null);
  }

  protected setBackground(bg: SketchBackground): void {
    const scene = this.scene();
    // An empty canvas takes the proportions of what is behind it; once there is ink the size
    // stays put so nothing already drawn shifts.
    const h = scene.shapes.length ? scene.h : bg === 'image' ? this.imageHeight : SKETCH_HEIGHT;
    this.commit({ ...scene, bg, h });
  }

  protected addStamp(select: HTMLSelectElement): void {
    const kind = select.value as StampKind | '';
    select.value = ''; // back to the "＋ Shapes" caption, so the same figure can be added twice
    if (!kind) return;
    const scene = this.scene();
    const shapes = stampShapes(kind, scene.w / 2, scene.h / 2, this.color(), this.width(), this.nextGroup++);
    this.add(shapes, true);
  }

  protected plot(): void {
    if (!this.expression.trim()) return;
    const scene = this.scene();
    try {
      const curves = plotShapes(this.expression, scene.w, scene.h, this.color(), this.width(), this.nextGroup++);
      if (curves.length === 0) {
        this.notice.set('science.plotOutOfView');
        return;
      }
      // A plot only means something against the axes it was computed for.
      this.commit({ ...scene, bg: 'axes', shapes: [...scene.shapes, ...curves] });
    } catch {
      this.notice.set('science.plotError');
    }
  }

  protected resize(factor: number): void {
    this.transformSelection((shape, cx, cy) => scaleShape(shape, factor, cx, cy));
  }

  protected rotate(degrees: number): void {
    this.transformSelection((shape, cx, cy) => rotateShape(shape, degrees, cx, cy));
  }

  protected removeSelection(): void {
    const selected = new Set(this.selection());
    const scene = this.scene();
    this.selection.set([]);
    this.commit({ ...scene, shapes: scene.shapes.filter((_, i) => !selected.has(i)) });
  }

  protected clear(): void {
    this.selection.set([]);
    this.commit({ ...this.scene(), shapes: [] });
  }

  protected undo(): void {
    const previous = this.undoStack().at(-1);
    if (!previous) return;
    this.undoStack.update((stack) => stack.slice(0, -1));
    this.redoStack.update((stack) => [...stack, this.scene()]);
    this.selection.set([]);
    this.scene.set(previous);
  }

  protected redo(): void {
    const next = this.redoStack().at(-1);
    if (!next) return;
    this.redoStack.update((stack) => stack.slice(0, -1));
    this.undoStack.update((stack) => [...stack, this.scene()]);
    this.selection.set([]);
    this.scene.set(next);
  }

  // ------------------------------------------------------------ pointer gestures

  protected down(event: PointerEvent): void {
    if (this.pointerId !== null || (event.pointerType === 'mouse' && event.button !== 0)) return;
    this.pointerId = event.pointerId;
    this.canvas().nativeElement.setPointerCapture(event.pointerId);
    const [x, y] = this.toCanvas(event);
    this.last = [x, y];
    this.notice.set(null);
    const ink = { c: this.color(), s: this.width() };

    switch (this.tool()) {
      case 'select': {
        const hit = hitTest(this.scene().shapes, x, y);
        this.selection.set(hit < 0 ? [] : groupOf(this.scene().shapes, hit));
        this.beforeGesture = this.scene();
        break;
      }
      case 'eraser':
        this.beforeGesture = this.scene();
        this.eraseAt(x, y);
        break;
      case 'pen':
        this.draft.set({ t: 'path', ...ink, p: [x, y, x, y] });
        break;
      case 'line':
      case 'arrow':
        this.draft.set({
          t: 'line', ...ink, x1: x, y1: y, x2: x, y2: y,
          arrow: this.tool() === 'arrow' || undefined,
          m: this.tool() === 'line' && this.bond() > 1 ? (this.bond() as 2 | 3) : undefined,
        });
        break;
      case 'rect':
      case 'ellipse':
        this.draft.set({ t: this.tool() as 'rect' | 'ellipse', ...ink, x, y, w: 0, h: 0 });
        break;
      case 'text':
        if (this.label.trim()) this.add([{ t: 'text', ...ink, x, y, text: this.label.trim().slice(0, 60), size: 14 + this.width() * 2 }], false);
        else this.notice.set('science.textFirst');
        break;
    }
  }

  protected move(event: PointerEvent): void {
    if (event.pointerId !== this.pointerId || !this.last) return;
    const [x, y] = this.toCanvas(event);
    const [lastX, lastY] = this.last;
    const draft = this.draft();

    if (this.tool() === 'select' && this.selection().length) {
      const selected = new Set(this.selection());
      const scene = this.scene();
      this.scene.set({ ...scene, shapes: scene.shapes.map((s, i) => (selected.has(i) ? translateShape(s, x - lastX, y - lastY) : s)) });
      this.last = [x, y];
    } else if (this.tool() === 'eraser') {
      this.eraseAt(x, y);
    } else if (draft?.t === 'path') {
      if (Math.hypot(x - lastX, y - lastY) < 2) return;
      this.draft.set({ ...draft, p: [...draft.p, x, y] });
      this.last = [x, y];
    } else if (draft?.t === 'line') {
      this.draft.set({ ...draft, x2: x, y2: y });
    } else if (draft?.t === 'rect' || draft?.t === 'ellipse') {
      // `last` stays at the press point: the box always spans press → pointer.
      this.draft.set({ ...draft, x: Math.min(lastX, x), y: Math.min(lastY, y), w: Math.abs(x - lastX), h: Math.abs(y - lastY) });
    }
  }

  protected up(event: PointerEvent): void {
    if (event.pointerId !== this.pointerId) return;
    this.pointerId = null;
    this.last = null;
    const draft = this.draft();
    this.draft.set(null);

    // Moves and erasures changed the scene live; record the gesture as one undo step.
    if (this.beforeGesture) {
      if (this.beforeGesture !== this.scene()) this.pushUndo(this.beforeGesture);
      this.beforeGesture = null;
      return;
    }
    if (!draft) return;
    if (draft.t === 'path') this.add([{ ...draft, p: simplifyPath(draft.p) }], false);
    else if (draft.t === 'line' && Math.hypot(draft.x2 - draft.x1, draft.y2 - draft.y1) > 4) this.add([draft], false);
    else if ((draft.t === 'rect' || draft.t === 'ellipse') && draft.w > 4 && draft.h > 4) this.add([draft], false);
  }

  // ------------------------------------------------------------ internals

  private toCanvas(event: PointerEvent): [number, number] {
    const rect = this.canvas().nativeElement.getBoundingClientRect();
    const scene = this.scene();
    const x = ((event.clientX - rect.left) / rect.width) * scene.w;
    const y = ((event.clientY - rect.top) / rect.height) * scene.h;
    return [Math.round(Math.max(0, Math.min(scene.w, x))), Math.round(Math.max(0, Math.min(scene.h, y)))];
  }

  private eraseAt(x: number, y: number): void {
    const scene = this.scene();
    const hit = hitTest(scene.shapes, x, y);
    if (hit < 0) return;
    const doomed = new Set(groupOf(scene.shapes, hit));
    this.scene.set({ ...scene, shapes: scene.shapes.filter((_, i) => !doomed.has(i)) });
  }

  private add(shapes: SketchShape[], select: boolean): void {
    const scene = this.scene();
    const next = { ...scene, shapes: [...scene.shapes, ...shapes] };
    if (!this.commit(next)) return;
    if (select) {
      this.tool.set('select');
      this.selection.set(shapes.map((_, i) => scene.shapes.length + i));
    }
  }

  private transformSelection(transform: (shape: SketchShape, cx: number, cy: number) => SketchShape): void {
    const box = this.selectionBox();
    if (!box) return;
    const selected = new Set(this.selection());
    const scene = this.scene();
    const cx = box.x + box.w / 2;
    const cy = box.y + box.h / 2;
    this.commit({ ...scene, shapes: scene.shapes.map((s, i) => (selected.has(i) ? transform(s, cx, cy) : s)) });
  }

  /** Applies a change as one undo step — unless it would push the drawing past its size cap. */
  private commit(next: SketchScene): boolean {
    if (next.shapes.length > this.scene().shapes.length && sceneSize(next) > MAX_SKETCH_CHARS) {
      this.notice.set('science.sketchFull');
      return false;
    }
    this.pushUndo(this.scene());
    this.scene.set(next);
    return true;
  }

  private pushUndo(scene: SketchScene): void {
    this.undoStack.update((stack) => [...stack.slice(-(HISTORY_LIMIT - 1)), scene]);
    this.redoStack.set([]);
  }

  /** The drawing as a PNG file (2× for crisp figures) — how a teacher's sketch becomes a question image. */
  exportPng(fileName = 'sketch.png'): Promise<File> {
    const scene = this.scene();
    const svg = this.canvas().nativeElement.cloneNode(true) as SVGSVGElement;
    svg.querySelectorAll('[data-ui]').forEach((node) => node.remove());
    svg.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
    svg.setAttribute('width', String(scene.w * 2));
    svg.setAttribute('height', String(scene.h * 2));
    svg.removeAttribute('class');
    svg.removeAttribute('style');
    const url = URL.createObjectURL(new Blob([new XMLSerializer().serializeToString(svg)], { type: 'image/svg+xml' }));

    return new Promise<File>((resolve, reject) => {
      const image = new Image();
      image.onload = () => {
        const canvas = document.createElement('canvas');
        canvas.width = scene.w * 2;
        canvas.height = scene.h * 2;
        canvas.getContext('2d')!.drawImage(image, 0, 0, canvas.width, canvas.height);
        URL.revokeObjectURL(url);
        canvas.toBlob((blob) => (blob ? resolve(new File([blob], fileName, { type: 'image/png' })) : reject(new Error('png'))), 'image/png');
      };
      image.onerror = () => {
        URL.revokeObjectURL(url);
        reject(new Error('svg'));
      };
      image.src = url;
    });
  }

  get isEmpty(): boolean {
    return this.scene().shapes.length === 0;
  }
}
