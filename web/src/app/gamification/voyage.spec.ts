import { describe, expect, it } from 'vitest';
import { voyage } from './voyage';

const start = { totalXp: 0, arenasPlayed: 0, podiumFinishes: 0, badges: [] };

describe('Star map', () => {
  it('starts at the first goal', () => {
    expect(voyage(start, false)).toMatchObject({ focus: 0, count: 0 });
  });
  it('credits XP independently and caps progress', () => {
    const m = voyage({ ...start, totalXp: 250 }, false);
    expect(m.count).toBe(1);
    expect(m.worlds[1].percent).toBe(100);
    expect(m.worlds[5].percent).toBe(50);
  });
  it('never counts past a goal', () => {
    const m = voyage({ ...start, totalXp: 900, arenasPlayed: 3 }, false);
    expect(m.worlds.map((w) => `${w.value}/${w.goal}`)).toEqual([
      '1/1',
      '100/100',
      '0/3',
      '3/5',
      '0/1',
      '500/500',
    ]);
    expect(m.worlds.map((w) => w.done)).toEqual([true, true, false, false, false, true]);
  });
  it('keeps a valid destination after every unlock in Arabic', () => {
    const codes = ['rookie', 'veteran', 'podium'] as const;
    const m = voyage(
      {
        totalXp: 500,
        arenasPlayed: 5,
        podiumFinishes: 1,
        badges: codes.map((code) => ({ code, count: 1, firstEarnedUtc: '' })),
      },
      true,
    );
    expect(m.count).toBe(6);
    expect(m.worlds[m.focus].done).toBe(true);
    expect(m.worlds[0].name).not.toBe('Moon Harbor');
  });
});
