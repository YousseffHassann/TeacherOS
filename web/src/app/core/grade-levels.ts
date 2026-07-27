import { Pipe, PipeTransform, inject } from '@angular/core';
import { I18n } from './i18n';

/** The four stages of the Egyptian school ladder. */
export type GradeStage = 'kg' | 'primary' | 'prep' | 'secondary';

export interface GradeLevelOption {
  /**
   * Stored verbatim in `Student.GradeLevel` (still a free-text column). The stored form is the
   * English label on purpose: anything that reads the value without translating it — AI prompts,
   * WhatsApp copy, spreadsheet exports — then shows something a human can read.
   */
  value: string;
  /** i18n key holding the localized label. */
  key: string;
  stage: GradeStage;
}

export interface GradeStageGroup {
  stage: GradeStage;
  /** i18n key for the `<optgroup>` heading. */
  key: string;
  options: readonly GradeLevelOption[];
}

const LEVELS: readonly GradeLevelOption[] = [
  { value: 'KG 1', key: 'grade.kg1', stage: 'kg' },
  { value: 'KG 2', key: 'grade.kg2', stage: 'kg' },
  { value: 'Primary 1', key: 'grade.p1', stage: 'primary' },
  { value: 'Primary 2', key: 'grade.p2', stage: 'primary' },
  { value: 'Primary 3', key: 'grade.p3', stage: 'primary' },
  { value: 'Primary 4', key: 'grade.p4', stage: 'primary' },
  { value: 'Primary 5', key: 'grade.p5', stage: 'primary' },
  { value: 'Primary 6', key: 'grade.p6', stage: 'primary' },
  { value: 'Preparatory 1', key: 'grade.prep1', stage: 'prep' },
  { value: 'Preparatory 2', key: 'grade.prep2', stage: 'prep' },
  { value: 'Preparatory 3', key: 'grade.prep3', stage: 'prep' },
  { value: 'Secondary 1', key: 'grade.sec1', stage: 'secondary' },
  { value: 'Secondary 2', key: 'grade.sec2', stage: 'secondary' },
  { value: 'Secondary 3', key: 'grade.sec3', stage: 'secondary' },
];

export const GRADE_LEVELS: readonly GradeLevelOption[] = LEVELS;

/** Grouped for `<optgroup>` rendering, in ladder order. */
export const GRADE_STAGES: readonly GradeStageGroup[] = [
  { stage: 'kg', key: 'grade.stage.kg', options: LEVELS.filter((l) => l.stage === 'kg') },
  { stage: 'primary', key: 'grade.stage.primary', options: LEVELS.filter((l) => l.stage === 'primary') },
  { stage: 'prep', key: 'grade.stage.prep', options: LEVELS.filter((l) => l.stage === 'prep') },
  { stage: 'secondary', key: 'grade.stage.secondary', options: LEVELS.filter((l) => l.stage === 'secondary') },
];

const BY_VALUE = new Map(LEVELS.map((l) => [l.value, l]));

/** Year 1..12 of the ladder, so "Grade 10" (or a bare "10") lands on Secondary 1. */
const LADDER: readonly string[] = [
  'Primary 1', 'Primary 2', 'Primary 3', 'Primary 4', 'Primary 5', 'Primary 6',
  'Preparatory 1', 'Preparatory 2', 'Preparatory 3',
  'Secondary 1', 'Secondary 2', 'Secondary 3',
];

const STAGE_SIZE: Record<GradeStage, number> = { kg: 2, primary: 6, prep: 3, secondary: 3 };

const STAGE_PREFIX: Record<GradeStage, string> = {
  kg: 'KG', primary: 'Primary', prep: 'Preparatory', secondary: 'Secondary',
};

/**
 * Casefold for matching: Arabic-Indic digits → Latin, diacritics and tatweel dropped, hamza
 * variants folded onto bare alef, ى→ي and ة→ه, punctuation → spaces. Lets "الصف الأوَّل الثانوي",
 * "اولى ثانوي" and "1 ثانوي" all reduce to comparable tokens.
 */
function fold(raw: string): string {
  return raw
    .toLowerCase()
    .replace(/[٠-٩]/g, (d) => String(d.charCodeAt(0) - 0x0660))
    .replace(/[۰-۹]/g, (d) => String(d.charCodeAt(0) - 0x06f0))
    .replace(/[ً-ْـ]/g, '')
    .replace(/[أإآٱ]/g, 'ا')
    .replace(/ى/g, 'ي')
    .replace(/ة/g, 'ه')
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .trim();
}

/** Folded spellings that resolve straight to a canonical value, including common shorthand. */
const ALIASES = new Map<string, string>();
for (const level of LEVELS) ALIASES.set(fold(level.value), level.value);
for (let year = 1; year <= 12; year++) {
  ALIASES.set(`g${year}`, LADDER[year - 1]);
  ALIASES.set(`grade ${year}`, LADDER[year - 1]);
}
for (let n = 1; n <= 6; n++) ALIASES.set(`p${n}`, `Primary ${n}`);
for (let n = 1; n <= 3; n++) ALIASES.set(`prep${n}`, `Preparatory ${n}`);
for (let n = 1; n <= 3; n++) {
  ALIASES.set(`sec${n}`, `Secondary ${n}`);
  ALIASES.set(`s${n}`, `Secondary ${n}`);
}
for (let n = 1; n <= 2; n++) ALIASES.set(`kg${n}`, `KG ${n}`);

/** Ordinal words, folded and without the definite article. */
const ORDINALS = new Map<string, number>([
  ['first', 1], ['second', 2], ['third', 3], ['fourth', 4], ['fifth', 5], ['sixth', 6],
  ['اول', 1], ['اولي', 1], ['ثاني', 2], ['ثانيه', 2], ['ثالث', 3], ['ثالثه', 3],
  ['رابع', 4], ['رابعه', 4], ['خامس', 5], ['خامسه', 5], ['سادس', 6], ['سادسه', 6],
]);

/** Words that carry no information once the stage and the number are known. */
const FILLER = new Set([
  'the', 'grade', 'class', 'year', 'level', 'stage', 'school',
  'صف', 'سنه', 'مرحله', 'فرقه', 'مستوي', 'دراسي', 'دراسيه', 'اطفال', 'ه',
]);

function stageOf(word: string): GradeStage | null {
  if (/^kg$|kindergarten|روض|رياض/.test(word)) return 'kg';
  if (/primary|ابتدائ/.test(word)) return 'primary';
  if (/prep|middle|اعداد/.test(word)) return 'prep';
  if (/secondary|^high$|ثانو/.test(word)) return 'secondary';
  return null;
}

function optionFor(stage: GradeStage, number: number): GradeLevelOption | null {
  if (number < 1 || number > STAGE_SIZE[stage]) return null;
  return BY_VALUE.get(`${STAGE_PREFIX[stage]} ${number}`) ?? null;
}

/** True when the value is exactly one of the catalog's stored forms. */
export function isKnownGradeLevel(value: string | null | undefined): boolean {
  return value != null && BY_VALUE.has(value);
}

export function gradeLevelOption(value: string | null | undefined): GradeLevelOption | null {
  return value == null ? null : (BY_VALUE.get(value) ?? null);
}

/**
 * Map free text — legacy rows, imported spreadsheets, whatever a teacher typed — onto a catalog
 * value. Anything that cannot be recognized with confidence is returned trimmed but otherwise
 * untouched, so no existing data is silently rewritten into the wrong grade.
 */
export function normalizeGradeLevel(raw: string | null | undefined): string | null {
  const trimmed = raw?.trim();
  if (!trimmed) return null;

  const folded = fold(trimmed);
  if (!folded) return trimmed;

  const alias = ALIASES.get(folded);
  if (alias) return alias;

  let stage: GradeStage | null = null;
  let number: number | null = null;

  for (const token of folded.split(' ')) {
    // Arabic glues the article on: "الثانوي", "الاول".
    const word = token.length > 2 && token.startsWith('ال') ? token.slice(2) : token;

    const tokenStage = stageOf(word);
    if (tokenStage) {
      stage ??= tokenStage;
      continue;
    }
    if (/^\d+$/.test(word)) {
      number ??= Number(word);
      continue;
    }
    const ordinal = ORDINALS.get(word);
    if (ordinal !== undefined) {
      number ??= ordinal;
      continue;
    }
    if (FILLER.has(word)) continue;

    // An unrecognized word means this is something else entirely ("Nour Center list") — keep it.
    return trimmed;
  }

  if (number === null) return trimmed;
  // A named stage wins: "Primary 9" is a typo, not year 9 of the ladder, so leave it alone.
  if (stage) return optionFor(stage, number)?.value ?? trimmed;
  return ladderValue(number) ?? trimmed;
}

function ladderValue(year: number): string | null {
  return year >= 1 && year <= LADDER.length ? LADDER[year - 1] : null;
}

/**
 * `{{ student.gradeLevel | gradeLevel }}` — renders a catalog grade in the active language and
 * passes anything unrecognized straight through. Impure so the label follows the language toggle,
 * matching {@link TPipe}.
 */
@Pipe({ name: 'gradeLevel', pure: false })
export class GradeLevelPipe implements PipeTransform {
  private readonly i18n = inject(I18n);

  transform(value: string | null | undefined, fallback = '—'): string {
    const normalized = normalizeGradeLevel(value);
    if (!normalized) return fallback;
    const option = BY_VALUE.get(normalized);
    return option ? this.i18n.t(option.key) : normalized;
  }
}
