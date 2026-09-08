import {
  WHEEL_PALETTE,
  easeOut,
  pickIndex,
  shortLabels,
  sliceColor,
  slicePath,
  sliceUnderPointer,
  targetRotation,
} from './wheel-math';

describe('wheel math', () => {
  it('parks the announced winner under the pointer for every slice count', () => {
    for (let n = 1; n <= 40; n++) {
      for (let winner = 0; winner < n; winner++) {
        for (const bias of [-0.35, 0, 0.35]) {
          const from = (n * 37 + winner * 11) % 360;
          const to = targetRotation(from, n, winner, 5, bias);
          expect(sliceUnderPointer(to, n)).toBe(winner);
          expect(to - from).toBeGreaterThanOrEqual(5 * 360);
          expect(to - from).toBeLessThan(6 * 360);
        }
      }
    }
  });

  it('reads the slice under the pointer with clockwise rotation', () => {
    // 4 slices of 90°: slice 0 spans 0–90° clockwise from 12 o'clock.
    expect(sliceUnderPointer(0, 4)).toBe(0);
    expect(sliceUnderPointer(-45, 4)).toBe(0); // wheel turned anticlockwise by 45°: still slice 0
    expect(sliceUnderPointer(-100, 4)).toBe(1);
    expect(sliceUnderPointer(45, 4)).toBe(3); // clockwise 45° brings the last slice round
    expect(sliceUnderPointer(360 * 3 + 45, 4)).toBe(3);
    expect(sliceUnderPointer(10, 0)).toBe(-1);
  });

  it('eases from 0 to 1 monotonically and clamps outside the range', () => {
    expect(easeOut(-1)).toBe(0);
    expect(easeOut(0)).toBe(0);
    expect(easeOut(1)).toBe(1);
    expect(easeOut(2)).toBe(1);
    let last = 0;
    for (let p = 0.05; p <= 1; p += 0.05) {
      const value = easeOut(p);
      expect(value).toBeGreaterThan(last);
      last = value;
    }
  });

  it('draws a full disc for a single slice and a wedge otherwise', () => {
    expect(slicePath(0, 1, 200, 200, 190)).toContain('A 190 190 0 1 1');
    expect(slicePath(0, 4, 200, 200, 190)).toMatch(/^M 200 200 L 200 10 A 190 190 0 0 1/);
    expect(slicePath(0, 2, 200, 200, 190)).toContain('A 190 190 0 0 1'); // exactly 180° is not "large"
  });

  it('picks only valid indices', () => {
    expect(pickIndex(0)).toBe(0);
    expect(pickIndex(1)).toBe(0);
    const seen = new Set<number>();
    for (let i = 0; i < 400; i++) {
      const index = pickIndex(5);
      expect(index).toBeGreaterThanOrEqual(0);
      expect(index).toBeLessThan(5);
      seen.add(index);
    }
    expect(seen.size).toBe(5);
  });

  it('shortens names to first names, disambiguating duplicates', () => {
    expect(shortLabels(['Ahmed Ali', 'Sara Mostafa', 'Ahmed Hassan', 'Omar'], 14)).toEqual([
      'Ahmed A.',
      'Sara',
      'Ahmed H.',
      'Omar',
    ]);
    expect(shortLabels(['محمد أحمد', 'محمد سعيد'], 14)).toEqual(['محمد أ.', 'محمد س.']);
    expect(shortLabels(['Abdelrahman Mohamed'], 6)).toEqual(['Abdel…']);
    expect(shortLabels(['   '], 6)).toEqual(['']);
  });

  it('never colours the last slice like the first one', () => {
    for (let n = 2; n <= 3 * WHEEL_PALETTE.length + 2; n++) {
      expect(sliceColor(n - 1, n)).not.toBe(sliceColor(0, n));
      for (let i = 1; i < n; i++) expect(sliceColor(i, n)).not.toBe(sliceColor(i - 1, n));
    }
  });
});
