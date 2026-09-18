import {
  accentTokens,
  hashHue,
  hexToRgb,
  monogram,
  readableOn,
  rgbToHex,
  rgbToHsl,
} from './brand-accent';

describe('brand accent', () => {
  it('round-trips hex through rgb', () => {
    expect(hexToRgb('#2757c7')).toEqual({ r: 0x27, g: 0x57, b: 0xc7 });
    expect(rgbToHex({ r: 0x27, g: 0x57, b: 0xc7 })).toBe('#2757c7');
    expect(hexToRgb('2757c7')).not.toBeNull();
    expect(hexToRgb('#abc')).toBeNull();
    expect(hexToRgb('red')).toBeNull();
  });

  it('picks ink that reads on the fill', () => {
    expect(readableOn('#0b1630')).toBe('#ffffff');
    expect(readableOn('#ffe066')).toBe('#0b1630');
  });

  it('derives the whole token family, deep in light and lifted in dark', () => {
    const light = accentTokens('#ff8800', false);
    const dark = accentTokens('#ff8800', true);
    for (const name of [
      '--brand',
      '--brand-strong',
      '--brand-2',
      '--brand-soft',
      '--brand-ring',
      '--on-brand',
    ]) {
      expect(light[name]).toBeTruthy();
      expect(dark[name]).toBeTruthy();
    }
    const lightL = rgbToHsl(hexToRgb(light['--brand'])!).l;
    const darkL = rgbToHsl(hexToRgb(dark['--brand'])!).l;
    expect(lightL).toBeLessThanOrEqual(0.5);
    expect(darkL).toBeGreaterThan(0.6); // 0.62 target, minus hex rounding
    expect(darkL).toBeGreaterThan(lightL);
    expect(light['--brand-soft']).toMatch(/^rgba\(/);
    expect(accentTokens('nope', false)).toEqual({});
  });

  it('hashes a stable hue per seed', () => {
    expect(hashHue('lesson-1')).toBe(hashHue('lesson-1'));
    expect(hashHue('lesson-1')).not.toBe(hashHue('lesson-2'));
    expect(hashHue('anything')).toBeGreaterThanOrEqual(0);
    expect(hashHue('anything')).toBeLessThan(360);
  });

  it("builds a monogram in the name's own script", () => {
    expect(monogram('Nour Center')).toBe('NC');
    expect(monogram('سنتر نور')).toBe('سن');
    expect(monogram("Newton's laws — part 2")).toBe('NL');
    expect(monogram('Physics')).toBe('P');
    expect(monogram('123')).toBe('·');
  });
});
