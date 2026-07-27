import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { GRADE_LEVELS, GRADE_STAGES, GradeLevelPipe, isKnownGradeLevel, normalizeGradeLevel } from './grade-levels';
import { I18n } from './i18n';

describe('grade levels', () => {
  it('covers the Egyptian ladder exactly once per option', () => {
    const values = GRADE_LEVELS.map((l) => l.value);
    expect(new Set(values).size).toBe(values.length);
    expect(GRADE_STAGES.flatMap((s) => s.options).length).toBe(GRADE_LEVELS.length);
    expect(values).toContain('Primary 6');
    expect(values).toContain('Preparatory 3');
    expect(values).toContain('Secondary 3');
  });

  it('keeps every catalog value canonical under normalization', () => {
    for (const level of GRADE_LEVELS) {
      expect(normalizeGradeLevel(level.value)).toBe(level.value);
      expect(isKnownGradeLevel(level.value)).toBe(true);
    }
  });

  it('recognizes Arabic spellings', () => {
    expect(normalizeGradeLevel('الصف الأول الثانوي')).toBe('Secondary 1');
    expect(normalizeGradeLevel('الصف الثالث الثانوي')).toBe('Secondary 3');
    expect(normalizeGradeLevel('الصف الثاني الإعدادي')).toBe('Preparatory 2');
    expect(normalizeGradeLevel('الصف السادس الابتدائي')).toBe('Primary 6');
    expect(normalizeGradeLevel('أولى ثانوي')).toBe('Secondary 1');
    expect(normalizeGradeLevel('٣ ثانوي')).toBe('Secondary 3');
    expect(normalizeGradeLevel('الروضة الثانية')).toBe('KG 2');
  });

  it('recognizes English spellings and shorthand', () => {
    expect(normalizeGradeLevel('secondary 1')).toBe('Secondary 1');
    expect(normalizeGradeLevel('  Prep 3 ')).toBe('Preparatory 3');
    expect(normalizeGradeLevel('sec2')).toBe('Secondary 2');
    expect(normalizeGradeLevel('p4')).toBe('Primary 4');
    expect(normalizeGradeLevel('KG1')).toBe('KG 1');
    expect(normalizeGradeLevel('First primary')).toBe('Primary 1');
  });

  it('maps a plain school year onto the ladder', () => {
    expect(normalizeGradeLevel('Grade 1')).toBe('Primary 1');
    expect(normalizeGradeLevel('grade 8')).toBe('Preparatory 2');
    expect(normalizeGradeLevel('Grade 10')).toBe('Secondary 1');
    expect(normalizeGradeLevel('12')).toBe('Secondary 3');
  });

  it('leaves anything it cannot place untouched', () => {
    expect(normalizeGradeLevel('  Nour Center group B ')).toBe('Nour Center group B');
    expect(normalizeGradeLevel('Grade 14')).toBe('Grade 14');
    expect(normalizeGradeLevel('Primary 9')).toBe('Primary 9');
    expect(normalizeGradeLevel('')).toBeNull();
    expect(normalizeGradeLevel('   ')).toBeNull();
    expect(normalizeGradeLevel(null)).toBeNull();
    expect(isKnownGradeLevel('Grade 14')).toBe(false);
  });
});

describe('GradeLevelPipe', () => {
  let pipe: GradeLevelPipe;
  let i18n: I18n;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });
    i18n = TestBed.inject(I18n);
    pipe = TestBed.runInInjectionContext(() => new GradeLevelPipe());
  });

  it('renders the label for the active language', () => {
    i18n.setLang('en');
    expect(pipe.transform('Secondary 1')).toBe('Secondary 1');
    i18n.setLang('ar');
    expect(pipe.transform('Secondary 1')).toBe('الصف الأول الثانوي');
    expect(pipe.transform('Primary 3')).toBe('الصف الثالث الابتدائي');
  });

  it('translates legacy free text it can place', () => {
    i18n.setLang('ar');
    expect(pipe.transform('Grade 10')).toBe('الصف الأول الثانوي');
    i18n.setLang('en');
    expect(pipe.transform('الصف الثاني الإعدادي')).toBe('Preparatory 2');
  });

  it('passes unrecognized text through and falls back when empty', () => {
    expect(pipe.transform('Group B — evening')).toBe('Group B — evening');
    expect(pipe.transform(null)).toBe('—');
    expect(pipe.transform('  ')).toBe('—');
    expect(pipe.transform(null, '')).toBe('');
  });
});
