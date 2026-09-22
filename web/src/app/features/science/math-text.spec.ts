import { caretInsideMath, splitMath } from './math-text';

describe('splitMath', () => {
  it('separates inline formulas from the text around them', () => {
    expect(splitMath('Solve $x^2 = 4$ for x.')).toEqual([
      { text: 'Solve ', math: false, display: false },
      { text: 'x^2 = 4', math: true, display: false },
      { text: ' for x.', math: false, display: false },
    ]);
  });

  it('treats $$…$$ as a display formula, even across lines', () => {
    const [before, formula] = splitMath('Area:\n$$\\int_0^1 x\\,dx$$');
    expect(before.text).toBe('Area:\n');
    expect(formula).toEqual({ text: '\\int_0^1 x\\,dx', math: true, display: true });
  });

  it('leaves prices alone', () => {
    expect(splitMath('It costs $5 and $10 today.')).toEqual([
      { text: 'It costs $5 and $10 today.', math: false, display: false },
    ]);
  });

  it('keeps a lone or unclosed dollar sign as text', () => {
    expect(splitMath('Earn $ fast: $x^2')).toEqual([{ text: 'Earn $ fast: $x^2', math: false, display: false }]);
  });

  it('reads \\$ as a literal dollar sign', () => {
    expect(splitMath('Pay \\$3 for $n$ apples')).toEqual([
      { text: 'Pay $3 for ', math: false, display: false },
      { text: 'n', math: true, display: false },
      { text: ' apples', math: false, display: false },
    ]);
  });

  it('handles chemistry and Arabic text together', () => {
    const segments = splitMath('وازن المعادلة $\\ce{H2 + O2 -> H2O}$ ثم احسب');
    expect(segments.map((s) => s.math)).toEqual([false, true, false]);
    expect(segments[1].text).toBe('\\ce{H2 + O2 -> H2O}');
  });

  it('is empty for empty input', () => {
    expect(splitMath(null)).toEqual([]);
    expect(splitMath('')).toEqual([]);
  });
});

describe('caretInsideMath', () => {
  it('knows whether a palette symbol needs its own delimiters', () => {
    const text = 'a $x + $ b';
    expect(caretInsideMath(text, 1)).toBe(false);
    expect(caretInsideMath(text, 6)).toBe(true);
    expect(caretInsideMath(text, text.length)).toBe(false);
  });

  it('ignores escaped dollars', () => {
    expect(caretInsideMath('\\$5 ', 4)).toBe(false);
  });
});
