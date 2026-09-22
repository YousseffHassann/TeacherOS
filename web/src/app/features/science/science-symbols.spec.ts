import { SYMBOL_GROUPS, insertSymbol } from './science-symbols';

describe('insertSymbol', () => {
  it('opens a formula around a symbol typed into plain text, caret inside the closing $', () => {
    const result = insertSymbol('Angle ', 6, 6, { label: 'α', tex: '\\alpha ' });
    expect(result.text).toBe('Angle $\\alpha $');
    expect(result.caret).toBe(result.text.length - 1);
  });

  it('extends the same formula on the next key instead of opening another', () => {
    const first = insertSymbol('', 0, 0, { label: 'α', tex: '\\alpha ' });
    const second = insertSymbol(first.text, first.caret, first.caret, { label: 'β', tex: '\\beta ' });
    expect(second.text).toBe('$\\alpha \\beta $');
  });

  it('puts the caret at the marker', () => {
    const result = insertSymbol('', 0, 0, { label: 'a/b', tex: '\\frac{‸}{}' });
    expect(result.text).toBe('$\\frac{}{}$');
    expect(result.text.slice(0, result.caret)).toBe('$\\frac{');
  });

  it('wraps the selection: select "x+1", press √', () => {
    const result = insertSymbol('$x+1$', 1, 4, { label: '√', tex: '\\sqrt{‸}' });
    expect(result.text).toBe('$\\sqrt{x+1}$');
  });

  it('inserts plain-text keys without delimiters', () => {
    expect(insertSymbol('NaCl ', 5, 5, { label: '(aq)', text: '(aq)' }).text).toBe('NaCl (aq)');
  });

  it('clamps a stale selection', () => {
    expect(insertSymbol('ab', 99, 120, { label: '♂', text: '♂' })).toEqual({ text: 'ab♂', caret: 3 });
  });
});

describe('SYMBOL_GROUPS', () => {
  it('every key inserts something and has at most one caret marker', () => {
    for (const group of SYMBOL_GROUPS) {
      expect(group.keys.length).toBeGreaterThan(0);
      for (const key of group.keys) {
        const snippet = key.tex ?? key.text;
        expect(snippet, `${group.id}/${key.label}`).toBeTruthy();
        expect(snippet!.split('‸').length, `${group.id}/${key.label}`).toBeLessThanOrEqual(2);
      }
    }
  });

  it('labels are unique within a group (they are the @for track key)', () => {
    for (const group of SYMBOL_GROUPS) {
      const labels = group.keys.map((key) => key.label);
      expect(new Set(labels).size, group.id).toBe(labels.length);
    }
  });
});
