import { GroupMastery, GroupTopicSummary } from '../../core/mastery';
import { buildRows, levelOfAverage, reteachTopics, sortRows } from './mastery-view';

const topic = (topicId: string, averageScore: number, weakCount: number, shakyCount: number, assessedCount = 10): GroupTopicSummary =>
  ({ topicId, topicName: topicId, averageScore, weakCount, shakyCount, assessedCount });

const map: GroupMastery = {
  groupId: 'g', groupName: 'Saturday', courseId: 'c', courseTitle: 'Math',
  topics: [topic('ratios', 40, 2, 0, 3), topic('fractions', 90, 0, 0, 3)],
  students: [
    { studentId: 'mona', studentName: 'Mona', studentNameAr: null, cells: [
      { topicId: 'fractions', score: 100, level: 'Solid', evidenceCount: 1 },
      { topicId: 'ratios', score: 80, level: 'Solid', evidenceCount: 2 },
    ] },
    { studentId: 'ali', studentName: 'Ali', studentNameAr: null, cells: [
      { topicId: 'ratios', score: 10, level: 'Weak', evidenceCount: 2 },
    ] },
    { studentId: 'zed', studentName: 'Zed', studentNameAr: null, cells: [] },
    { studentId: 'sara', studentName: 'Sara', studentNameAr: null, cells: [
      { topicId: 'ratios', score: 30, level: 'Weak', evidenceCount: 1 },
      { topicId: 'fractions', score: 70, level: 'Solid', evidenceCount: 1 },
    ] },
  ],
};

const nameOf = (row: { student: { studentName: string } }) => row.student.studentName;

describe('mastery heatmap view', () => {
  it('lines cells up under the topic columns', () => {
    const [mona, ali, zed] = buildRows(map);
    expect(mona.cells.map((c) => c?.score)).toEqual([80, 100]);
    expect(mona.average).toBe(90);
    expect(ali.cells.map((c) => c?.score ?? null)).toEqual([10, null]);
    expect(zed.average).toBeNull();
  });

  it('sorts by need, by name and by one topic, students without results last', () => {
    const rows = buildRows(map);
    expect(sortRows(rows, 'needs', map.topics, nameOf).map(nameOf)).toEqual(['Ali', 'Sara', 'Mona', 'Zed']);
    expect(sortRows(rows, 'name', map.topics, nameOf).map(nameOf)).toEqual(['Ali', 'Mona', 'Sara', 'Zed']);
    // Ali has no fractions result, so he sinks with Zed (ties by name).
    expect(sortRows(rows, 'topic:fractions', map.topics, nameOf).map(nameOf)).toEqual(['Sara', 'Mona', 'Ali', 'Zed']);
  });

  it('picks topics a fair share of the group struggles with, most struggling first', () => {
    const picks = reteachTopics([
      topic('a', 65, 1, 1),   // 2 of 10 struggling: below the 30% share
      topic('b', 55, 2, 2),
      topic('c', 45, 3, 3),
      topic('d', 75, 5, 5),   // average already solid
      topic('e', 35, 3, 3),
    ]);
    expect(picks.map((t) => t.topicId)).toEqual(['e', 'c', 'b']);
  });

  it('reads averages as weak, shaky or solid', () => {
    expect([49, 50, 69.9, 70, 99].map(levelOfAverage)).toEqual(['Weak', 'Shaky', 'Shaky', 'Solid', 'Solid']);
  });
});
