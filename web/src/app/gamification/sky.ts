import type { CourseEnrollment } from '../core/models';

/** Diameters in px. The floor keeps a one-student course visible next to a large one. */
export const PLANET_MAX = 96;
export const PLANET_MIN = 22;

const COLORS = ['#c7a1ff', '#68e8de', '#ffcf62', '#ff967a', '#79caff'];

/**
 * The teacher's largest courses as planets. Area follows the number of active students (so a
 * course twice the size looks twice the size), and a course with nobody in it is an outline.
 */
export function courseSky(courses: CourseEnrollment[], limit = COLORS.length) {
  const largest = [...courses].sort((a, b) => b.activeStudents - a.activeStudents).slice(0, limit);
  const max = Math.max(1, ...largest.map((c) => c.activeStudents));
  return largest.map((c, i) => ({
    id: c.courseId,
    title: c.courseTitle,
    students: c.activeStudents,
    color: COLORS[i % COLORS.length],
    empty: c.activeStudents === 0,
    size: Math.round(Math.max(PLANET_MIN, PLANET_MAX * Math.sqrt(c.activeStudents / max))),
  }));
}
