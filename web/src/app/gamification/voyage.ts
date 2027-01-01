import type { StudentXp } from '../core/arena.models';

type RecordCard = Pick<StudentXp, 'totalXp' | 'arenasPlayed' | 'badges' | 'podiumFinishes'>;

export function voyage(x: RecordCard, ar: boolean) {
  const worlds = [
    {
      name: ar ? 'مرسى القمر' : 'Moon Harbor',
      color: '#68e8de',
      value: x.arenasPlayed,
      goal: 1,
      unit: ar ? 'مباراة' : 'game',
    },
    {
      name: ar ? 'كوكب المرجان' : 'Coral',
      color: '#ff967a',
      value: x.totalXp,
      goal: 100,
      unit: 'XP',
    },
    {
      name: ar ? 'حزام النجوم' : 'Star Belt',
      color: '#c7a1ff',
      value: x.badges.length,
      goal: 3,
      unit: ar ? 'شارات' : 'badges',
    },
    {
      name: ar ? 'قطب الجليد' : 'Frost',
      color: '#79caff',
      value: x.arenasPlayed,
      goal: 5,
      unit: ar ? 'مباريات' : 'games',
    },
    {
      name: ar ? 'قمة الشمس' : 'Solar Peak',
      color: '#ffcf62',
      value: x.podiumFinishes,
      goal: 1,
      unit: ar ? 'مرة ضمن أول ثلاثة' : 'top-three finish',
    },
    {
      name: ar ? 'سديم الفجر' : 'Aurora',
      color: '#ff97d6',
      value: x.totalXp,
      goal: 500,
      unit: 'XP',
    },
  ].map((w) => ({
    ...w,
    // A finished goal stays at "5 / 5" however far past it the student has gone.
    value: Math.min(w.value, w.goal),
    done: w.value >= w.goal,
    percent: Math.min(100, (100 * w.value) / w.goal),
  }));
  const next = worlds.findIndex((w) => !w.done);
  return {
    worlds,
    count: worlds.filter((w) => w.done).length,
    focus: next < 0 ? worlds.length - 1 : next,
  };
}
