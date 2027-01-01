import { describe, expect, it } from 'vitest';
import { PLANET_MAX, PLANET_MIN, courseSky } from './sky';

const course = (courseId: string, activeStudents: number) => ({
  courseId,
  courseTitle: courseId,
  activeStudents,
});

describe('Course sky', () => {
  it('has no planets without courses', () => {
    expect(courseSky([])).toEqual([]);
  });
  it('scales area, not diameter, with the number of students', () => {
    const [big, quarter] = courseSky([course('a', 40), course('b', 10)]);
    expect(big.size).toBe(PLANET_MAX);
    expect(quarter.size).toBe(PLANET_MAX / 2);
  });
  it('keeps the five largest, largest first, whatever order they arrive in', () => {
    const sky = courseSky([3, 9, 1, 7, 5, 8].map((n) => course(`c${n}`, n)));
    expect(sky.map((p) => p.students)).toEqual([9, 8, 7, 5, 3]);
  });
  it('outlines empty courses and never draws one too small to see', () => {
    const sky = courseSky([course('big', 900), course('one', 1), course('none', 0)]);
    expect(sky.map((p) => p.empty)).toEqual([false, false, true]);
    expect(sky[1].size).toBe(PLANET_MIN);
  });
  it('handles a center whose courses are all empty', () => {
    expect(courseSky([course('a', 0)])[0]).toMatchObject({ empty: true, size: PLANET_MIN });
  });
});
