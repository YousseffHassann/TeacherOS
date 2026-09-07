/*
 * Pure geometry for the Wheel of Fate (random student picker). Kept free of
 * Angular so the landing math can be unit-tested: a wheel that "randomly" never
 * lands on the slice it announces is the least funny bug imaginable.
 *
 * Conventions: slice 0 starts at 12 o'clock and slices run clockwise; a positive
 * `rotation` turns the wheel clockwise (CSS `rotate()` semantics). The pointer is
 * fixed at 12 o'clock, so the slice it indicates is the one whose wheel-frame
 * range contains `-rotation`.
 */

/** Degrees covered by one slice of an n-slice wheel. */
export function sliceAngle(n: number): number {
  return n > 0 ? 360 / n : 360;
}

/** Index of the slice under the 12 o'clock pointer for a wheel rotated `rotation` degrees. */
export function sliceUnderPointer(rotation: number, n: number): number {
  if (n <= 0) return -1;
  const angle = ((-rotation % 360) + 360) % 360;
  return Math.min(n - 1, Math.floor(angle / sliceAngle(n)));
}

/**
 * Final rotation that parks slice `winner` under the pointer after at least `minTurns`
 * full turns beyond `from`. `bias` in (-0.5, 0.5) shifts the landing point inside the
 * slice (0 = dead centre) so consecutive spins don't all stop at the same spot.
 */
export function targetRotation(from: number, n: number, winner: number, minTurns: number, bias = 0): number {
  const landing = (winner + 0.5 + bias) * sliceAngle(n);
  let theta = -landing; // (-theta) mod 360 must equal `landing`
  const minimum = from + minTurns * 360;
  theta += Math.ceil((minimum - theta) / 360) * 360;
  return theta;
}

/** Ease-out with a long tail: the wheel crawls past the last few names before stopping. */
export function easeOut(p: number): number {
  const q = 1 - Math.min(1, Math.max(0, p));
  return 1 - q * q * q * q;
}

/** Point on a circle, with 0° at 12 o'clock running clockwise. */
export function polar(cx: number, cy: number, r: number, deg: number): [number, number] {
  const rad = ((deg - 90) * Math.PI) / 180;
  return [cx + r * Math.cos(rad), cy + r * Math.sin(rad)];
}

/** SVG path for slice `index` of an n-slice wheel (a full disc when n = 1). */
export function slicePath(index: number, n: number, cx: number, cy: number, r: number): string {
  if (n <= 1) {
    return `M ${cx - r} ${cy} A ${r} ${r} 0 1 1 ${cx + r} ${cy} A ${r} ${r} 0 1 1 ${cx - r} ${cy} Z`;
  }
  const seg = sliceAngle(n);
  const [x1, y1] = polar(cx, cy, r, index * seg);
  const [x2, y2] = polar(cx, cy, r, (index + 1) * seg);
  const large = seg > 180 ? 1 : 0;
  return `M ${cx} ${cy} L ${x1} ${y1} A ${r} ${r} 0 ${large} 1 ${x2} ${y2} Z`;
}

/** Uniform random index in [0, n) — crypto-backed so the class can't accuse the wheel of bias. */
export function pickIndex(n: number): number {
  if (n <= 1) return 0;
  const buf = new Uint32Array(1);
  const limit = Math.floor(0x100000000 / n) * n; // reject the tail to stay uniform
  let value: number;
  do {
    crypto.getRandomValues(buf);
    value = buf[0];
  } while (value >= limit);
  return value % n;
}

/**
 * Short labels that fit on a slice: the first name, plus the next name's initial when
 * two students share a first name. Longer than `maxChars` gets an ellipsis.
 */
export function shortLabels(names: string[], maxChars: number): string[] {
  const parts = names.map((name) => name.trim().split(/\s+/).filter(Boolean));
  const firstCounts = new Map<string, number>();
  for (const p of parts) firstCounts.set(p[0] ?? '', (firstCounts.get(p[0] ?? '') ?? 0) + 1);
  return parts.map((p) => {
    const first = p[0] ?? '';
    const label = (firstCounts.get(first) ?? 0) > 1 && p[1] ? `${first} ${p[1][0]}.` : first;
    return label.length > maxChars ? `${label.slice(0, Math.max(1, maxChars - 1))}…` : label;
  });
}

/** Colours cycle through a fixed palette; the wrap-around never puts two equal slices side by side. */
export const WHEEL_PALETTE = ['#2757c7', '#e0525f', '#e8951f', '#2aa876', '#8b5cf6', '#0ea5c9', '#ec4899', '#f97316'] as const;

export function sliceColor(index: number, n: number): string {
  const L = WHEEL_PALETTE.length;
  if (n > 1 && index === n - 1 && n % L === 1) return WHEEL_PALETTE[1];
  return WHEEL_PALETTE[index % L];
}
