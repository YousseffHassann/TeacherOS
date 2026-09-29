import { compileExpression, sampleFunction } from './expression';

/**
 * The drawing pad's scene: plain vector shapes on a fixed virtual canvas. A scene is data, not
 * markup — it is stored as JSON (a student's Drawing answer) and always rendered through
 * template bindings, so nothing a client puts in it can run.
 */
export type SketchBackground = 'none' | 'grid' | 'axes' | 'image';

interface Stroke {
  /** Ink colour, `#rrggbb`. */
  c: string;
  /** Stroke width in canvas units. */
  s: number;
  /** Shapes stamped together share a group and move / delete as one. */
  g?: number;
}

export type SketchShape =
  | (Stroke & { t: 'path'; p: number[] })
  | (Stroke & { t: 'line'; x1: number; y1: number; x2: number; y2: number; arrow?: boolean; m?: 1 | 2 | 3 })
  | (Stroke & { t: 'rect' | 'ellipse'; x: number; y: number; w: number; h: number; f?: string })
  | (Stroke & { t: 'poly'; p: number[]; closed?: boolean; f?: string })
  | (Stroke & { t: 'text'; x: number; y: number; text: string; size: number });

export interface SketchScene {
  v: 1;
  w: number;
  h: number;
  bg: SketchBackground;
  shapes: SketchShape[];
}

export const SKETCH_WIDTH = 800;
export const SKETCH_HEIGHT = 500;
/** Canvas units per 1 on the axes background (origin at the centre). */
export const AXIS_UNIT = 40;
/** The pad refuses new ink past this many characters of JSON; the server's own cap is far above. */
export const MAX_SKETCH_CHARS = 150_000;

export const INK_COLORS = ['#1a2333', '#c23535', '#2757c7', '#177a47', '#9a5b00', '#7a3fb5'] as const;
const DEFAULT_INK = INK_COLORS[0];

export function emptyScene(bg: SketchBackground = 'none', w = SKETCH_WIDTH, h = SKETCH_HEIGHT): SketchScene {
  return { v: 1, w, h, bg, shapes: [] };
}

/** Only `#rrggbb` ever reaches a stroke/fill attribute, whatever a stored scene claims. */
export function safeColor(color: unknown, fallback: string = DEFAULT_INK): string {
  return typeof color === 'string' && /^#[0-9a-f]{6}$/i.test(color) ? color : fallback;
}

/** Reads a stored scene defensively: anything malformed becomes an empty drawing. */
export function parseScene(json: string | null | undefined): SketchScene | null {
  if (!json) return null;
  try {
    const raw = JSON.parse(json) as Partial<SketchScene>;
    if (!raw || typeof raw !== 'object' || !Array.isArray(raw.shapes)) return null;
    const dimension = (value: unknown, fallback: number) =>
      typeof value === 'number' && value >= 100 && value <= 4000 ? value : fallback;
    const bg: SketchBackground = ['none', 'grid', 'axes', 'image'].includes(raw.bg as string) ? raw.bg! : 'none';
    return {
      v: 1,
      w: dimension(raw.w, SKETCH_WIDTH),
      h: dimension(raw.h, SKETCH_HEIGHT),
      bg,
      shapes: raw.shapes.filter(isShape),
    };
  } catch {
    return null;
  }
}

function isShape(value: unknown): value is SketchShape {
  if (!value || typeof value !== 'object') return false;
  const shape = value as Record<string, unknown>;
  const numbers = (...keys: string[]) => keys.every((key) => Number.isFinite(shape[key]));
  const points = () => Array.isArray(shape['p']) && shape['p'].length >= 4 && shape['p'].every(Number.isFinite);
  switch (shape['t']) {
    case 'path':
    case 'poly':
      return points();
    case 'line':
      return numbers('x1', 'y1', 'x2', 'y2');
    case 'rect':
    case 'ellipse':
      return numbers('x', 'y', 'w', 'h');
    case 'text':
      return numbers('x', 'y', 'size') && typeof shape['text'] === 'string';
    default:
      return false;
  }
}

export function sceneSize(scene: SketchScene): number {
  return JSON.stringify(scene).length;
}

// ---------------------------------------------------------------- geometry

const round = (value: number) => Math.round(value * 10) / 10;

/** Ramer–Douglas–Peucker: a freehand stroke keeps its look with a fraction of its points. */
export function simplifyPath(points: number[], epsilon = 1.2): number[] {
  const count = points.length / 2;
  if (count <= 2) return points.map(Math.round);
  const keep = new Array<boolean>(count).fill(false);
  keep[0] = keep[count - 1] = true;
  const stack: [number, number][] = [[0, count - 1]];
  while (stack.length) {
    const [first, last] = stack.pop()!;
    let farthest = -1;
    let maxDistance = epsilon;
    for (let i = first + 1; i < last; i++) {
      const distance = distanceToSegment(
        points[2 * i], points[2 * i + 1],
        points[2 * first], points[2 * first + 1], points[2 * last], points[2 * last + 1]);
      if (distance > maxDistance) {
        maxDistance = distance;
        farthest = i;
      }
    }
    if (farthest > 0) {
      keep[farthest] = true;
      stack.push([first, farthest], [farthest, last]);
    }
  }
  const result: number[] = [];
  for (let i = 0; i < count; i++) if (keep[i]) result.push(Math.round(points[2 * i]), Math.round(points[2 * i + 1]));
  return result;
}

export function distanceToSegment(px: number, py: number, x1: number, y1: number, x2: number, y2: number): number {
  const dx = x2 - x1;
  const dy = y2 - y1;
  const lengthSquared = dx * dx + dy * dy;
  const t = lengthSquared === 0 ? 0 : Math.max(0, Math.min(1, ((px - x1) * dx + (py - y1) * dy) / lengthSquared));
  return Math.hypot(px - (x1 + t * dx), py - (y1 + t * dy));
}

export interface Bounds { x: number; y: number; w: number; h: number }

export function shapeBounds(shape: SketchShape): Bounds {
  switch (shape.t) {
    case 'path':
    case 'poly': {
      const xs = shape.p.filter((_, i) => i % 2 === 0);
      const ys = shape.p.filter((_, i) => i % 2 === 1);
      const x = Math.min(...xs);
      const y = Math.min(...ys);
      return { x, y, w: Math.max(...xs) - x, h: Math.max(...ys) - y };
    }
    case 'line':
      return {
        x: Math.min(shape.x1, shape.x2), y: Math.min(shape.y1, shape.y2),
        w: Math.abs(shape.x2 - shape.x1), h: Math.abs(shape.y2 - shape.y1),
      };
    case 'rect':
    case 'ellipse':
      return { x: shape.x, y: shape.y, w: shape.w, h: shape.h };
    case 'text': {
      // (x, y) is the text's centre; the width is an estimate (no DOM here).
      const width = Math.max(shape.size * 0.6, shape.text.length * shape.size * 0.58);
      return { x: shape.x - width / 2, y: shape.y - shape.size * 0.6, w: width, h: shape.size * 1.2 };
    }
  }
}

export function groupBounds(shapes: SketchShape[]): Bounds | null {
  if (shapes.length === 0) return null;
  const all = shapes.map(shapeBounds);
  const x = Math.min(...all.map((b) => b.x));
  const y = Math.min(...all.map((b) => b.y));
  return {
    x, y,
    w: Math.max(...all.map((b) => b.x + b.w)) - x,
    h: Math.max(...all.map((b) => b.y + b.h)) - y,
  };
}

/** Topmost shape under the point, or -1. Closed figures and text catch clicks anywhere inside. */
export function hitTest(shapes: SketchShape[], x: number, y: number, tolerance = 8): number {
  for (let i = shapes.length - 1; i >= 0; i--) {
    const shape = shapes[i];
    if (shape.t === 'line') {
      if (distanceToSegment(x, y, shape.x1, shape.y1, shape.x2, shape.y2) <= tolerance + (shape.m ?? 1) * 2) return i;
      continue;
    }
    const b = shapeBounds(shape);
    const inBox = x >= b.x - tolerance && x <= b.x + b.w + tolerance && y >= b.y - tolerance && y <= b.y + b.h + tolerance;
    if (!inBox) continue;
    if (shape.t !== 'path' && shape.t !== 'poly') return i; // rect, ellipse, text: anywhere inside
    if (shape.t === 'poly' && shape.closed) return i;
    for (let j = 0; j + 3 < shape.p.length; j += 2) {
      if (distanceToSegment(x, y, shape.p[j], shape.p[j + 1], shape.p[j + 2], shape.p[j + 3]) <= tolerance) return i;
    }
  }
  return -1;
}

/** Indices that move together with `index` (its whole stamp group). */
export function groupOf(shapes: SketchShape[], index: number): number[] {
  const group = shapes[index]?.g;
  if (group === undefined) return index >= 0 && index < shapes.length ? [index] : [];
  return shapes.flatMap((shape, i) => (shape.g === group ? [i] : []));
}

function mapPoints(shape: SketchShape, map: (x: number, y: number) => [number, number]): SketchShape {
  const pairs = (p: number[]) => {
    const out: number[] = [];
    for (let i = 0; i + 1 < p.length; i += 2) {
      const [x, y] = map(p[i], p[i + 1]);
      out.push(round(x), round(y));
    }
    return out;
  };
  switch (shape.t) {
    case 'path':
    case 'poly':
      return { ...shape, p: pairs(shape.p) };
    case 'line': {
      const [x1, y1] = map(shape.x1, shape.y1);
      const [x2, y2] = map(shape.x2, shape.y2);
      return { ...shape, x1: round(x1), y1: round(y1), x2: round(x2), y2: round(y2) };
    }
    case 'text': {
      const [x, y] = map(shape.x, shape.y);
      return { ...shape, x: round(x), y: round(y) };
    }
    case 'rect':
    case 'ellipse': {
      const [x, y] = map(shape.x, shape.y);
      return { ...shape, x: round(x), y: round(y) };
    }
  }
}

export function translateShape(shape: SketchShape, dx: number, dy: number): SketchShape {
  return mapPoints(shape, (x, y) => [x + dx, y + dy]);
}

export function scaleShape(shape: SketchShape, factor: number, cx: number, cy: number): SketchShape {
  const moved = mapPoints(shape, (x, y) => [cx + (x - cx) * factor, cy + (y - cy) * factor]);
  if (moved.t === 'rect' || moved.t === 'ellipse') return { ...moved, w: round(moved.w * factor), h: round(moved.h * factor) };
  if (moved.t === 'text') return { ...moved, size: round(Math.max(8, Math.min(96, moved.size * factor))) };
  return moved;
}

/** Rotation keeps boxes honest by turning rectangles and ellipses into outlines first. */
export function rotateShape(shape: SketchShape, degrees: number, cx: number, cy: number): SketchShape {
  const angle = (degrees * Math.PI) / 180;
  const cos = Math.cos(angle);
  const sin = Math.sin(angle);
  const turn = (x: number, y: number): [number, number] =>
    [cx + (x - cx) * cos - (y - cy) * sin, cy + (x - cx) * sin + (y - cy) * cos];
  return mapPoints(outline(shape), turn);
}

function outline(shape: SketchShape): SketchShape {
  if (shape.t === 'rect') {
    const { x, y, w, h } = shape;
    return { t: 'poly', c: shape.c, s: shape.s, g: shape.g, f: shape.f, closed: true, p: [x, y, x + w, y, x + w, y + h, x, y + h] };
  }
  if (shape.t === 'ellipse') {
    const p: number[] = [];
    for (let i = 0; i < 36; i++) {
      const a = (i / 36) * 2 * Math.PI;
      p.push(shape.x + shape.w / 2 + (shape.w / 2) * Math.cos(a), shape.y + shape.h / 2 + (shape.h / 2) * Math.sin(a));
    }
    return { t: 'poly', c: shape.c, s: shape.s, g: shape.g, f: shape.f, closed: true, p };
  }
  return shape;
}

/** The three points of an arrow head at (x2, y2), as an SVG points string. */
export function arrowHead(x1: number, y1: number, x2: number, y2: number, size: number): string {
  const angle = Math.atan2(y2 - y1, x2 - x1);
  const spread = Math.PI / 7;
  const ax = x2 - size * Math.cos(angle - spread);
  const ay = y2 - size * Math.sin(angle - spread);
  const bx = x2 - size * Math.cos(angle + spread);
  const by = y2 - size * Math.sin(angle + spread);
  return `${round(x2)},${round(y2)} ${round(ax)},${round(ay)} ${round(bx)},${round(by)}`;
}

/** Offsets for a bond's parallel strokes (single, double, triple), perpendicular to the line. */
export function bondOffsets(shape: { x1: number; y1: number; x2: number; y2: number; m?: number; s: number }): [number, number][] {
  const count = shape.m ?? 1;
  const length = Math.hypot(shape.x2 - shape.x1, shape.y2 - shape.y1) || 1;
  const nx = -(shape.y2 - shape.y1) / length;
  const ny = (shape.x2 - shape.x1) / length;
  const gap = shape.s + 3.5;
  return Array.from({ length: count }, (_, i) => {
    const k = (i - (count - 1) / 2) * gap;
    return [round(nx * k), round(ny * k)] as [number, number];
  });
}

export function pointsAttr(p: number[]): string {
  const parts: string[] = [];
  for (let i = 0; i + 1 < p.length; i += 2) parts.push(`${p[i]},${p[i + 1]}`);
  return parts.join(' ');
}

// ---------------------------------------------------------------- function plots

/** Plots f(x) on the axes background (origin at the centre, AXIS_UNIT per 1). Throws if the
 *  expression does not parse; returns no shapes when nothing of the curve is in view. */
export function plotShapes(expression: string, w: number, h: number, c: string, s: number, g: number): SketchShape[] {
  const fn = compileExpression(expression);
  const xMax = w / 2 / AXIS_UNIT;
  const yMax = h / 2 / AXIS_UNIT;
  return sampleFunction(fn, -xMax, xMax, -yMax, yMax).map((curve) => ({
    t: 'poly' as const, c, s, g,
    p: curve.flatMap(([x, y]) => [round(w / 2 + x * AXIS_UNIT), round(h / 2 - y * AXIS_UNIT)]),
  }));
}

// ---------------------------------------------------------------- stamps

export type StampKind =
  | 'triangle' | 'numberLine' | 'angle'
  | 'benzene' | 'hexagon' | 'pentagon' | 'equilibrium' | 'beaker' | 'flask'
  | 'glucose' | 'aminoAcid' | 'phospholipid' | 'dna' | 'cell';

export const STAMPS: { group: 'math' | 'chem' | 'bio'; kinds: StampKind[] }[] = [
  { group: 'math', kinds: ['triangle', 'angle', 'numberLine'] },
  { group: 'chem', kinds: ['benzene', 'hexagon', 'pentagon', 'equilibrium', 'beaker', 'flask'] },
  { group: 'bio', kinds: ['glucose', 'aminoAcid', 'phospholipid', 'dna', 'cell'] },
];

function ring(cx: number, cy: number, r: number, sides: number, startDegrees: number): number[] {
  const p: number[] = [];
  for (let i = 0; i < sides; i++) {
    const a = ((startDegrees + (360 / sides) * i) * Math.PI) / 180;
    p.push(round(cx + r * Math.cos(a)), round(cy + r * Math.sin(a)));
  }
  return p;
}

/** Ready-made figures, dropped at (cx, cy) as one movable group. */
export function stampShapes(kind: StampKind, cx: number, cy: number, c: string, s: number, g: number): SketchShape[] {
  const ink = { c, s, g };
  const line = (x1: number, y1: number, x2: number, y2: number, extra: { arrow?: boolean; m?: 1 | 2 | 3 } = {}): SketchShape =>
    ({ t: 'line', ...ink, x1: round(cx + x1), y1: round(cy + y1), x2: round(cx + x2), y2: round(cy + y2), ...extra });
  const text = (x: number, y: number, value: string, size = 20): SketchShape =>
    ({ t: 'text', ...ink, x: round(cx + x), y: round(cy + y), text: value, size });
  const poly = (p: number[], closed = true, f?: string): SketchShape =>
    ({ t: 'poly', ...ink, closed, f, p: p.map((v, i) => round(v + (i % 2 === 0 ? cx : cy))) });
  const ellipse = (x: number, y: number, w: number, h: number, f?: string): SketchShape =>
    ({ t: 'ellipse', ...ink, x: round(cx + x), y: round(cy + y), w, h, f });

  switch (kind) {
    case 'triangle':
      return [
        poly([-70, 50, 70, 50, -70, -50]),
        poly([-70, 36, -56, 36, -56, 50], false), // right-angle mark
      ];
    case 'angle': {
      const arc: number[] = [];
      for (let d = 0; d <= 45; d += 5) arc.push(-60 + 34 * Math.cos((-d * Math.PI) / 180), 40 + 34 * Math.sin((-d * Math.PI) / 180));
      return [line(-60, 40, 70, 40), line(-60, 40, 32, -52), poly(arc, false), text(-14, 22, 'θ', 18)];
    }
    case 'numberLine': {
      const shapes: SketchShape[] = [line(-170, 0, 170, 0, { arrow: true }), line(170, 0, -170, 0, { arrow: true })];
      for (let n = -5; n <= 5; n++) shapes.push(line(n * 30, -6, n * 30, 6), text(n * 30, 22, String(n), 14));
      return shapes;
    }
    case 'benzene':
      return [{ t: 'poly', ...ink, closed: true, p: ring(cx, cy, 44, 6, 30) }, ellipse(-25, -25, 50, 50)];
    case 'hexagon':
      return [{ t: 'poly', ...ink, closed: true, p: ring(cx, cy, 44, 6, 30) }];
    case 'pentagon':
      return [{ t: 'poly', ...ink, closed: true, p: ring(cx, cy, 40, 5, -90) }];
    case 'equilibrium':
      return [line(-50, -6, 50, -6, { arrow: true }), line(50, 6, -50, 6, { arrow: true })];
    case 'beaker':
      return [poly([-44, -56, -36, -56, -36, 56, 36, 56, 36, -56, 44, -56], false), line(-36, -8, 36, -8)];
    case 'flask':
      return [poly([-14, -60, -14, -14, -52, 52, 52, 52, 14, -14, 14, -60], false), line(-20, -60, 20, -60), line(-36, 24, 36, 24)];
    case 'glucose': {
      // Haworth-style pyranose ring: a flattened hexagon with the ring oxygen top-right.
      const p = [-50, 0, -26, -34, 26, -34, 50, 0, 26, 34, -26, 34];
      return [poly(p), ellipse(14, -46, 24, 24, '#ffffff'), text(26, -34, 'O', 18), text(-68, 0, 'HO', 15), text(68, 0, 'OH', 15), text(-26, -50, 'CH₂OH', 14)];
    }
    case 'aminoAcid':
      return [
        text(-78, 0, 'H₂N'), line(-54, 0, -14, 0), text(0, 0, 'C'), line(14, 0, 50, 0), text(80, 0, 'COOH'),
        line(0, -14, 0, -38), text(0, -52, 'H'), line(0, 14, 0, 38), text(0, 52, 'R'),
      ];
    case 'phospholipid': {
      const tail = (x: number) => {
        const p: number[] = [];
        for (let i = 0; i <= 8; i++) p.push(x + (i % 2 === 0 ? -4 : 4), -14 + i * 11);
        return poly(p, false);
      };
      return [ellipse(-18, -50, 36, 36, '#dbe6ff'), tail(-8), tail(8)];
    }
    case 'dna': {
      const a: number[] = [];
      const b: number[] = [];
      const rungs: SketchShape[] = [];
      for (let i = 0; i <= 48; i++) {
        const x = -120 + i * 5;
        const y = 26 * Math.sin((i / 48) * 4 * Math.PI);
        a.push(x, y);
        b.push(x, -y);
        if (i % 4 === 2) rungs.push(line(x, y, x, -y));
      }
      return [poly(a, false), poly(b, false), ...rungs];
    }
    case 'cell':
      return [ellipse(-90, -60, 180, 120), ellipse(-30, -24, 60, 48, '#dbe6ff'), ellipse(-8, -8, 16, 16, c)];
  }
}
