import { GroupMastery, GroupMasteryCell, GroupMasteryStudent, GroupTopicSummary, MasteryLevel } from '../../core/mastery';

/** One heatmap row: the student's cell under every topic column (null = no results yet). */
export interface HeatRow {
  student: GroupMasteryStudent;
  cells: (GroupMasteryCell | null)[];
  /** Mean of the student's topic scores; null when they have no results at all. */
  average: number | null;
}

/** 'name', 'needs' (lowest average first) or 'topic:<id>' (weakest on that topic first). */
export type HeatSort = string;

/** Lines the students up under the topic columns, in the server's order (weakest topic first). */
export function buildRows(map: GroupMastery): HeatRow[] {
  return map.students.map((student) => {
    const byTopic = new Map(student.cells.map((c) => [c.topicId, c]));
    const cells = map.topics.map((t) => byTopic.get(t.topicId) ?? null);
    const scored = student.cells.map((c) => c.score);
    const average = scored.length ? scored.reduce((a, b) => a + b, 0) / scored.length : null;
    return { student, cells, average };
  });
}

/**
 * Sorts a copy of the rows. Students without results sink to the bottom whatever the sort,
 * since there is nothing to act on yet; ties fall back to the name.
 */
export function sortRows(rows: HeatRow[], sort: HeatSort, topics: GroupTopicSummary[], nameOf: (row: HeatRow) => string): HeatRow[] {
  const byName = (a: HeatRow, b: HeatRow) => nameOf(a).localeCompare(nameOf(b));
  const lowFirst = (key: (row: HeatRow) => number | null) => (a: HeatRow, b: HeatRow) => {
    const x = key(a);
    const y = key(b);
    if (x === null && y === null) return byName(a, b);
    if (x === null) return 1;
    if (y === null) return -1;
    return x - y || byName(a, b);
  };

  if (sort === 'needs') return [...rows].sort(lowFirst((r) => r.average));
  if (sort.startsWith('topic:')) {
    const index = topics.findIndex((t) => t.topicId === sort.slice(6));
    if (index >= 0) return [...rows].sort(lowFirst((r) => r.cells[index]?.score ?? null));
  }
  return [...rows].sort(byName);
}

/**
 * The topics worth re-teaching to the whole group: those where a fair share of the assessed
 * students are Weak or Shaky. Most struggling students first, then the lowest average.
 */
export function reteachTopics(topics: GroupTopicSummary[], max = 3): GroupTopicSummary[] {
  return topics
    .filter((t) => t.assessedCount > 0 && t.averageScore < 70 && (t.weakCount + t.shakyCount) / t.assessedCount >= 0.3)
    .sort((a, b) => b.weakCount + b.shakyCount - (a.weakCount + a.shakyCount) || a.averageScore - b.averageScore)
    .slice(0, max);
}

/** The level a score reads as on its own (averages have no evidence count, so never "Mastered"). */
export function levelOfAverage(score: number): MasteryLevel {
  if (score < 50) return 'Weak';
  if (score < 70) return 'Shaky';
  return 'Solid';
}
