/**
 * A tiny, eval-free parser for single-variable functions — what the drawing pad plots.
 * Accepts what a student would type: `2x^2 - 3x + 1`, `sin(x)/x`, `|x|`, `√(x+1)`, `e^-x`,
 * implicit multiplication (`2x`, `3sin(x)`, `(x+1)(x-1)`), `×`/`÷`/`π` and Arabic-Indic digits.
 */
export type RealFunction = (x: number) => number;

const FUNCTIONS: Record<string, (v: number) => number> = {
  sin: Math.sin, cos: Math.cos, tan: Math.tan,
  asin: Math.asin, acos: Math.acos, atan: Math.atan,
  sinh: Math.sinh, cosh: Math.cosh, tanh: Math.tanh,
  sqrt: Math.sqrt, cbrt: Math.cbrt, abs: Math.abs, exp: Math.exp,
  ln: Math.log, log: Math.log10, log2: Math.log2,
  floor: Math.floor, ceil: Math.ceil, sign: Math.sign,
};

const CONSTANTS: Record<string, number> = { pi: Math.PI, e: Math.E };

type Token =
  | { kind: 'num'; value: number }
  | { kind: 'name'; value: string }
  | { kind: 'op'; value: '+' | '-' | '*' | '/' | '^' | '(' | ')' | '|' };

function normalize(source: string): string {
  return source
    .toLowerCase()
    .replace(/[٠-٩]/g, (d) => String(d.charCodeAt(0) - 0x0660))
    .replace(/[۰-۹]/g, (d) => String(d.charCodeAt(0) - 0x06f0))
    .replace(/[×·⋅]/g, '*')
    .replace(/÷/g, '/')
    .replace(/[−–]/g, '-')
    .replace(/π/g, 'pi')
    .replace(/√/g, 'sqrt')
    .replace(/\*\*/g, '^')
    .replace(/^\s*(y|f\s*\(\s*x\s*\))\s*=/, ''); // "y = …" / "f(x) = …"
}

function tokenize(source: string): Token[] {
  const tokens: Token[] = [];
  const text = normalize(source);
  let i = 0;
  while (i < text.length) {
    const ch = text[i];
    if (/\s/.test(ch)) {
      i++;
    } else if (/[0-9.]/.test(ch)) {
      const match = /^(\d+\.?\d*|\.\d+)/.exec(text.slice(i));
      if (!match) throw new Error('number');
      tokens.push({ kind: 'num', value: Number(match[0]) });
      i += match[0].length;
    } else if (/[a-z]/.test(ch)) {
      let word = /^[a-z]+/.exec(text.slice(i))![0];
      if (word.endsWith('log') && text.startsWith('2(', i + word.length)) word += '2';
      for (const name of splitName(word)) tokens.push({ kind: 'name', value: name });
      i += word.length;
    } else if ('+-*/^()|'.includes(ch)) {
      tokens.push({ kind: 'op', value: ch as Extract<Token, { kind: 'op' }>['value'] });
      i++;
    } else {
      throw new Error(`unexpected "${ch}"`);
    }
  }
  return tokens;
}

/** `xsin` → x, sin; `pix` → pi, x — letters run together when multiplication is implicit. */
function splitName(word: string): string[] {
  const names: string[] = [];
  let rest = word;
  while (rest) {
    const known = [...Object.keys(FUNCTIONS), ...Object.keys(CONSTANTS), 'x']
      .filter((name) => rest.startsWith(name))
      .sort((a, b) => b.length - a.length)[0];
    if (!known) throw new Error(`unknown "${rest}"`);
    names.push(known);
    rest = rest.slice(known.length);
  }
  return names;
}

/** Compiles an expression in `x`. Throws on anything it does not understand. */
export function compileExpression(source: string): RealFunction {
  const tokens = tokenize(source);
  if (tokens.length === 0) throw new Error('empty');
  let pos = 0;
  // An opening `|` starts an absolute value; inside one, the next bare `|` closes it.
  let absDepth = 0;

  const peek = () => tokens[pos];
  const isOp = (value: string): boolean => {
    const token = peek();
    return !!token && token.kind === 'op' && token.value === value;
  };
  const expect = (value: string) => {
    if (!isOp(value)) throw new Error(`expected "${value}"`);
    pos++;
  };

  const startsFactor = (): boolean => {
    const token = peek();
    if (!token) return false;
    if (token.kind !== 'op') return true;
    return token.value === '(' || (token.value === '|' && absDepth === 0);
  };

  function expression(): RealFunction {
    let left = term();
    while (isOp('+') || isOp('-')) {
      const minus = tokens[pos++].value === '-';
      const a = left;
      const b = term();
      left = minus ? (x) => a(x) - b(x) : (x) => a(x) + b(x);
    }
    return left;
  }

  function term(): RealFunction {
    let left = unary();
    for (;;) {
      if (isOp('*') || isOp('/')) {
        const divide = tokens[pos++].value === '/';
        const a = left;
        const b = unary();
        left = divide ? (x) => a(x) / b(x) : (x) => a(x) * b(x);
      } else if (startsFactor()) {
        const a = left;
        const b = power(); // implicit multiplication: 2x, 3sin(x), (x+1)(x-1)
        left = (x) => a(x) * b(x);
      } else {
        return left;
      }
    }
  }

  function unary(): RealFunction {
    if (isOp('-')) {
      pos++;
      const inner = unary();
      return (x) => -inner(x);
    }
    if (isOp('+')) {
      pos++;
      return unary();
    }
    return power();
  }

  function power(): RealFunction {
    const base = atom();
    if (!isOp('^')) return base;
    pos++;
    const exponent = unary(); // right-associative, and allows e^-x
    return (x) => Math.pow(base(x), exponent(x));
  }

  function atom(): RealFunction {
    const token = tokens[pos++];
    if (!token) throw new Error('unexpected end');
    if (token.kind === 'num') return () => token.value;
    if (token.kind === 'name') {
      if (token.value === 'x') return (x) => x;
      if (token.value in CONSTANTS) {
        const value = CONSTANTS[token.value];
        return () => value;
      }
      const fn = FUNCTIONS[token.value];
      expect('(');
      const savedDepth = absDepth;
      absDepth = 0;
      const arg = expression();
      absDepth = savedDepth;
      expect(')');
      return (x) => fn(arg(x));
    }
    if (token.value === '(') {
      const savedDepth = absDepth;
      absDepth = 0;
      const inner = expression();
      absDepth = savedDepth;
      expect(')');
      return inner;
    }
    if (token.value === '|') {
      absDepth++;
      const inner = expression();
      absDepth--;
      expect('|');
      return (x) => Math.abs(inner(x));
    }
    throw new Error(`unexpected "${token.value}"`);
  }

  const compiled = expression();
  if (pos < tokens.length) throw new Error('unexpected trailing input');
  return compiled;
}

/**
 * Samples `fn` across [xMin, xMax] into polylines of [x, y] pairs, breaking the
 * curve where it is undefined (√ of a negative, ln 0) or jumps across an asymptote (tan, 1/x),
 * so the plot never draws a vertical streak that is not part of the function.
 */
export function sampleFunction(
  fn: RealFunction, xMin: number, xMax: number, yMin: number, yMax: number, steps = 400,
): [number, number][][] {
  const curves: [number, number][][] = [];
  let current: [number, number][] = [];
  const height = yMax - yMin;
  const flush = () => {
    if (current.length > 1) curves.push(current);
    current = [];
  };

  let previous: number | null = null;
  for (let i = 0; i <= steps; i++) {
    const x = xMin + ((xMax - xMin) * i) / steps;
    const y = fn(x);
    const visible = Number.isFinite(y) && y >= yMin - height && y <= yMax + height;
    if (!visible) {
      flush();
      previous = null;
      continue;
    }
    // A leap of more than the whole viewport between two neighbouring samples is an asymptote.
    if (previous !== null && Math.abs(y - previous) > height) flush();
    current.push([x, y]);
    previous = y;
  }
  flush();
  return curves;
}
