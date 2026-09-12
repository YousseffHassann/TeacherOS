/**
 * Colour maths for the center accent. The teacher picks ONE hex colour; the portal derives the
 * whole `--brand*` token family from it, tuned per theme, so every button, active link, ribbon
 * and generated lesson cover wears that colour without a second design pass per center.
 * Pure functions, no Angular — easy to unit test and reuse in the settings preview.
 */
export interface Rgb {
  r: number;
  g: number;
  b: number;
}

export interface Hsl {
  h: number;
  s: number;
  l: number;
}

export function hexToRgb(hex: string): Rgb | null {
  const m = /^#?([0-9a-f]{6})$/i.exec(hex.trim());
  if (!m) return null;
  const n = parseInt(m[1], 16);
  return { r: (n >> 16) & 255, g: (n >> 8) & 255, b: n & 255 };
}

export function rgbToHex({ r, g, b }: Rgb): string {
  const to = (v: number) =>
    Math.round(Math.max(0, Math.min(255, v)))
      .toString(16)
      .padStart(2, '0');
  return `#${to(r)}${to(g)}${to(b)}`;
}

export function rgbToHsl({ r, g, b }: Rgb): Hsl {
  const rn = r / 255,
    gn = g / 255,
    bn = b / 255;
  const max = Math.max(rn, gn, bn),
    min = Math.min(rn, gn, bn);
  const l = (max + min) / 2;
  if (max === min) return { h: 0, s: 0, l };
  const d = max - min;
  const s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
  let h: number;
  if (max === rn) h = ((gn - bn) / d + (gn < bn ? 6 : 0)) / 6;
  else if (max === gn) h = ((bn - rn) / d + 2) / 6;
  else h = ((rn - gn) / d + 4) / 6;
  return { h: h * 360, s, l };
}

export function hslToRgb({ h, s, l }: Hsl): Rgb {
  const hue = (((h % 360) + 360) % 360) / 360;
  if (s === 0) return { r: l * 255, g: l * 255, b: l * 255 };
  const q = l < 0.5 ? l * (1 + s) : l + s - l * s;
  const p = 2 * l - q;
  const channel = (t: number) => {
    if (t < 0) t += 1;
    if (t > 1) t -= 1;
    if (t < 1 / 6) return p + (q - p) * 6 * t;
    if (t < 1 / 2) return q;
    if (t < 2 / 3) return p + (q - p) * (2 / 3 - t) * 6;
    return p;
  };
  return { r: channel(hue + 1 / 3) * 255, g: channel(hue) * 255, b: channel(hue - 1 / 3) * 255 };
}

/** WCAG relative luminance, 0 (black) … 1 (white). */
export function relativeLuminance({ r, g, b }: Rgb): number {
  const lin = (v: number) => {
    const c = v / 255;
    return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
  };
  return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
}

/** Ink that reads on the given fill: white on dark colours, near-black on light ones. */
export function readableOn(hex: string): string {
  const rgb = hexToRgb(hex);
  if (!rgb) return '#ffffff';
  return relativeLuminance(rgb) > 0.4 ? '#0b1630' : '#ffffff';
}

function withLightness(hsl: Hsl, l: number): string {
  return rgbToHex(hslToRgb({ ...hsl, l: Math.max(0, Math.min(1, l)) }));
}

function alpha(hex: string, a: number): string {
  const rgb = hexToRgb(hex)!;
  return `rgba(${Math.round(rgb.r)}, ${Math.round(rgb.g)}, ${Math.round(rgb.b)}, ${a})`;
}

/**
 * The `--brand*` custom properties for one accent. Light theme keeps the colour deep enough to
 * carry white text on a white page; dark theme lifts it so it reads on dark surfaces — the same
 * relationship the default blue has between the two themes in styles.scss.
 */
export function accentTokens(hex: string, dark: boolean): Record<string, string> {
  const rgb = hexToRgb(hex);
  if (!rgb) return {};
  const hsl = rgbToHsl(rgb);
  // Greys have no usable hue: give them a touch of saturation so tints still read as a colour.
  const base: Hsl = { ...hsl, s: Math.max(hsl.s, 0.12) };

  const brand = dark
    ? withLightness(base, Math.min(0.8, Math.max(0.62, base.l)))
    : withLightness(base, Math.min(0.5, Math.max(0.28, base.l)));
  const brandHsl = rgbToHsl(hexToRgb(brand)!);
  const strong = withLightness(brandHsl, dark ? brandHsl.l + 0.08 : brandHsl.l - 0.08);
  const partner = withLightness(brandHsl, dark ? brandHsl.l + 0.05 : brandHsl.l + 0.12);

  return {
    '--brand': brand,
    '--brand-strong': strong,
    '--brand-2': partner,
    '--brand-soft': alpha(brand, dark ? 0.14 : 0.1),
    '--brand-ring': alpha(brand, dark ? 0.35 : 0.28),
    '--on-brand': readableOn(brand),
    '--side-accent': brand,
    '--chart-1': brand,
    '--chart-1-soft': alpha(brand, dark ? 0.14 : 0.1),
  };
}

/** Deterministic hue (0–359) from a string — the same lesson always gets the same generated cover. */
export function hashHue(seed: string): number {
  let h = 2166136261;
  for (let i = 0; i < seed.length; i++) {
    h ^= seed.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return Math.abs(h) % 360;
}

/**
 * A short monogram for a name: initials of the first two words, in the name's own script
 * ("Nour Center" → "NC", "سنتر نور" → "سن"). Digits and punctuation are skipped.
 */
export function monogram(name: string): string {
  const words = name
    .split(/[\s\-–—_/·|]+/)
    .map((w) => w.replace(/^[^\p{L}\p{N}]+/u, ''))
    .filter((w) => /\p{L}/u.test(w));
  const letters = words.slice(0, 2).map((w) => [...w][0]);
  if (letters.length === 0) return '·';
  return letters.join('').toUpperCase();
}

/**
 * The dominant *saturated* colour of an image, for "pick from logo". Samples a 48×48
 * downscale, ignores transparent, greyish and near-white/near-black pixels (backgrounds and
 * outlines), buckets the rest by hue and returns the average colour of the fullest bucket.
 * Null when nothing colourful is left (a black-and-white logo).
 */
export function dominantColor(img: HTMLImageElement): string | null {
  const size = 48;
  const canvas = document.createElement('canvas');
  canvas.width = size;
  canvas.height = size;
  const ctx = canvas.getContext('2d', { willReadFrequently: true });
  if (!ctx) return null;
  try {
    ctx.drawImage(img, 0, 0, size, size);
    const { data } = ctx.getImageData(0, 0, size, size);
    const bins = new Map<number, { r: number; g: number; b: number; w: number }>();
    for (let i = 0; i < data.length; i += 4) {
      if (data[i + 3] < 128) continue;
      const rgb = { r: data[i], g: data[i + 1], b: data[i + 2] };
      const { h, s, l } = rgbToHsl(rgb);
      if (s < 0.25 || l < 0.15 || l > 0.85) continue;
      const bin = Math.floor(h / 15);
      const acc = bins.get(bin) ?? { r: 0, g: 0, b: 0, w: 0 };
      const w = s; // vivid pixels count more than washed-out ones
      acc.r += rgb.r * w;
      acc.g += rgb.g * w;
      acc.b += rgb.b * w;
      acc.w += w;
      bins.set(bin, acc);
    }
    let best: { r: number; g: number; b: number; w: number } | null = null;
    for (const acc of bins.values()) if (!best || acc.w > best.w) best = acc;
    if (!best || best.w === 0) return null;
    return rgbToHex({ r: best.r / best.w, g: best.g / best.w, b: best.b / best.w });
  } catch {
    return null; // tainted canvas or an image that never decoded
  }
}

/** Every custom property `accentTokens` may emit, so a paint can also clear stale ones. */
export const ACCENT_TOKEN_NAMES = [
  '--brand',
  '--brand-strong',
  '--brand-2',
  '--brand-soft',
  '--brand-ring',
  '--on-brand',
  '--side-accent',
  '--chart-1',
  '--chart-1-soft',
] as const;

/** Paints accent tokens onto an element (a shell host, a preview box), clearing the ones no longer set. */
export function applyAccentTokens(el: HTMLElement, tokens: Record<string, string>): void {
  for (const name of ACCENT_TOKEN_NAMES) {
    if (tokens[name]) el.style.setProperty(name, tokens[name]);
    else el.style.removeProperty(name);
  }
}
