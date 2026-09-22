import {
  MAX_SKETCH_CHARS, SketchShape, emptyScene, groupOf, hitTest, parseScene, plotShapes, rotateShape,
  safeColor, scaleShape, sceneSize, simplifyPath, stampShapes, translateShape,
} from './sketch-model';

const ink = { c: '#1a2333', s: 3 };

describe('simplifyPath', () => {
  it('collapses a straight run of samples to its two ends', () => {
    const p: number[] = [];
    for (let x = 0; x <= 100; x++) p.push(x, 0.3 * Math.sin(x));
    expect(simplifyPath(p)).toEqual([0, 0, 100, -0]);
  });

  it('keeps the corner of an L', () => {
    const p: number[] = [];
    for (let i = 0; i <= 50; i++) p.push(i, 0);
    for (let i = 1; i <= 50; i++) p.push(50, i);
    expect(simplifyPath(p)).toEqual([0, 0, 50, 0, 50, 50]);
  });
});

describe('hitTest', () => {
  const shapes: SketchShape[] = [
    { t: 'rect', ...ink, x: 0, y: 0, w: 400, h: 400 },
    { t: 'line', ...ink, x1: 100, y1: 100, x2: 300, y2: 100 },
    { t: 'path', ...ink, p: [500, 500, 600, 600] },
  ];

  it('picks the topmost shape under the pointer', () => {
    expect(hitTest(shapes, 200, 104)).toBe(1); // the line, not the rectangle beneath it
    expect(hitTest(shapes, 200, 300)).toBe(0); // inside the rectangle
  });

  it('only catches an open stroke near its ink, and nothing in empty space', () => {
    expect(hitTest(shapes, 552, 548)).toBe(2);
    expect(hitTest(shapes, 590, 510)).toBe(-1); // inside the stroke's box, far from the stroke
    expect(hitTest(shapes, 700, 100)).toBe(-1);
  });
});

describe('transforms', () => {
  it('translate / scale keep a rectangle a rectangle', () => {
    const rect: SketchShape = { t: 'rect', ...ink, x: 10, y: 10, w: 20, h: 10 };
    expect(translateShape(rect, 5, -5)).toMatchObject({ x: 15, y: 5, w: 20, h: 10 });
    expect(scaleShape(rect, 2, 20, 15)).toMatchObject({ x: 0, y: 5, w: 40, h: 20 });
  });

  it('rotating a rectangle turns it into an outline with the same centre', () => {
    const rotated = rotateShape({ t: 'rect', ...ink, x: 0, y: 0, w: 20, h: 10 }, 90, 10, 5);
    expect(rotated.t).toBe('poly');
    expect((rotated as Extract<SketchShape, { t: 'poly' }>).p).toEqual([15, -5, 15, 15, 5, 15, 5, -5]);
  });
});

describe('stamps and plots', () => {
  it('stamps arrive as one group that moves together', () => {
    const shapes = [...stampShapes('benzene', 100, 100, ink.c, ink.s, 7), { t: 'line', ...ink, x1: 0, y1: 0, x2: 1, y2: 1 } as SketchShape];
    expect(groupOf(shapes, 0)).toEqual([0, 1]);
    expect(groupOf(shapes, 2)).toEqual([2]);
  });

  it('every stamp produces valid shapes', () => {
    for (const kind of ['triangle', 'angle', 'numberLine', 'benzene', 'hexagon', 'pentagon', 'equilibrium',
      'beaker', 'flask', 'glucose', 'aminoAcid', 'phospholipid', 'dna', 'cell'] as const) {
      const scene = { ...emptyScene(), shapes: stampShapes(kind, 400, 250, ink.c, ink.s, 1) };
      expect(parseScene(JSON.stringify(scene))!.shapes).toHaveLength(scene.shapes.length);
    }
  });

  it('plots y = x² through the origin of the axes background', () => {
    const [curve] = plotShapes('x^2', 800, 500, ink.c, ink.s, 1) as Extract<SketchShape, { t: 'poly' }>[];
    const middle = curve.p.length / 2 - (curve.p.length / 2) % 2;
    expect(curve.p.slice(middle, middle + 2)).toEqual([400, 250]);
  });

  it('refuses an expression it cannot parse', () => {
    expect(() => plotShapes('drop table', 800, 500, ink.c, ink.s, 1)).toThrow();
  });
});

describe('parseScene', () => {
  it('drops malformed shapes and bad dimensions instead of failing', () => {
    const scene = parseScene(JSON.stringify({
      w: 99999, h: 'tall', bg: 'javascript:', shapes: [
        { t: 'line', c: '#000000', s: 2, x1: 0, y1: 0, x2: 5, y2: 5 },
        { t: 'line', x1: 'NaN' },
        { t: 'script', src: 'x' },
        null,
      ],
    }))!;
    expect(scene).toMatchObject({ w: 800, h: 500, bg: 'none' });
    expect(scene.shapes).toHaveLength(1);
  });

  it('returns null for anything that is not a scene', () => {
    expect(parseScene('<svg onload=alert(1)>')).toBeNull();
    expect(parseScene('[1,2]')).toBeNull();
    expect(parseScene(null)).toBeNull();
  });

  it('only lets #rrggbb colours through', () => {
    expect(safeColor('#AbCdEf')).toBe('#AbCdEf');
    expect(safeColor('url(javascript:alert(1))')).toBe('#1a2333');
    expect(safeColor(undefined, '#ffffff')).toBe('#ffffff');
  });

  it('a simplified full-canvas scribble stays far below the size cap', () => {
    const p: number[] = [];
    for (let i = 0; i < 5000; i++) p.push(400 + 300 * Math.cos(i / 40), 250 + 200 * Math.sin(i / 23));
    const scene = { ...emptyScene(), shapes: [{ t: 'path', ...ink, p: simplifyPath(p) } as SketchShape] };
    expect(sceneSize(scene)).toBeLessThan(MAX_SKETCH_CHARS / 4);
  });
});
