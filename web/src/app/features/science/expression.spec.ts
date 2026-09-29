import { compileExpression, sampleFunction } from './expression';

const at = (source: string, x: number) => compileExpression(source)(x);

describe('compileExpression', () => {
  it('respects precedence and right-associative powers', () => {
    expect(at('1 + 2 * 3', 0)).toBe(7);
    expect(at('2^3^2', 0)).toBe(512);
    expect(at('-x^2', 3)).toBe(-9);
    expect(at('(1 + 2) * 3', 0)).toBe(9);
  });

  it('understands implicit multiplication the way students write it', () => {
    expect(at('2x^2 - 3x + 1', 2)).toBe(3);
    expect(at('(x+1)(x-1)', 4)).toBe(15);
    expect(at('3sin(x)', Math.PI / 2)).toBeCloseTo(3);
    expect(at('2pi', 0)).toBeCloseTo(2 * Math.PI);
    expect(at('x(x+1)', 3)).toBe(12);
  });

  it('supports functions, constants and absolute value bars', () => {
    expect(at('sqrt(x)', 16)).toBe(4);
    expect(at('ln(e)', 0)).toBeCloseTo(1);
    expect(at('log(1000)', 0)).toBeCloseTo(3);
    expect(at('log2(8)', 0)).toBeCloseTo(3);
    expect(at('e^-x', 0)).toBe(1);
    expect(at('|x|', -5)).toBe(5);
    expect(at('2|x - 3|', 1)).toBe(4);
    expect(at('||x| - 4|', -1)).toBe(3);
  });

  it('accepts typed symbols, "y =" prefixes and Arabic-Indic digits', () => {
    expect(at('y = 2×x ÷ 4', 8)).toBe(4);
    expect(at('f(x) = √(x)', 9)).toBe(3);
    expect(at('٢x + ١', 3)).toBe(7);
    expect(at('x − 1', 3)).toBe(2);
  });

  it.each(['', '2 +', 'foo(x)', 'sin x', '(x', 'x)', 'alert(1)', 'x; y', '1 2 $'])('rejects %j', (source) => {
    expect(() => compileExpression(source)).toThrow();
  });
});

describe('sampleFunction', () => {
  it('draws a continuous function as one curve', () => {
    const curves = sampleFunction((x) => x * x, -2, 2, -5, 5);
    expect(curves).toHaveLength(1);
    expect(curves[0][0]).toEqual([-2, 4]);
  });

  it('breaks the curve at an asymptote instead of drawing a vertical streak', () => {
    const curves = sampleFunction((x) => 1 / x, -5, 5, -5, 5, 401);
    expect(curves.length).toBeGreaterThanOrEqual(2);
    for (const curve of curves) {
      const signs = new Set(curve.map(([x]) => Math.sign(x)));
      expect(signs.has(1) && signs.has(-1)).toBe(false);
    }
  });

  it('skips where the function is undefined', () => {
    const curves = sampleFunction(Math.sqrt, -4, 4, -5, 5);
    expect(curves).toHaveLength(1);
    expect(curves[0][0][0]).toBeGreaterThanOrEqual(0);
  });
});
