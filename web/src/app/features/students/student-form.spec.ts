import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { GRADE_LEVELS } from '../../core/grade-levels';
import { I18n } from '../../core/i18n';
import { StudentFormPage } from './student-form';

describe('StudentFormPage grade dropdown', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [StudentFormPage],
      providers: [
        provideZonelessChangeDetection(),
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify({ ignoreCancelled: true }));

  const STUDENT_ID = 'de305d54-75b4-431b-adb2-eb6b9e546014';

  /** Create mode: only the parent list loads. */
  function render() {
    const fixture = TestBed.createComponent(StudentFormPage);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).match(() => true).forEach((r) => r.flush({ items: [], totalCount: 0 }));
    fixture.detectChanges();
    return fixture;
  }

  /** Edit mode: answer every side panel's request, and the student itself with `gradeLevel`. */
  function renderExisting(gradeLevel: string) {
    const fixture = TestBed.createComponent(StudentFormPage);
    fixture.componentRef.setInput('id', STUDENT_ID);
    fixture.detectChanges();

    for (const request of TestBed.inject(HttpTestingController).match(() => true)) {
      const url = request.request.url;
      if (url.endsWith(`/students/${STUDENT_ID}`)) {
        request.flush({ firstName: 'Nour', lastName: 'Ali', gradeLevel, isActive: true });
      } else if (url.endsWith(`/students/${STUDENT_ID}/parents`) || url.endsWith('/plans')) {
        request.flush([]);
      } else if (url.endsWith('/parents')) {
        request.flush({ items: [], totalCount: 0 });
      } else if (url.endsWith('/status')) {
        request.flush({ status: 'NoPlan', expectedTotal: 0, paidTotal: 0, balance: 0, subscriptions: [] });
      } else if (url.endsWith('/groups')) {
        request.flush({ items: [], totalCount: 0 });
      } else {
        request.flush({});
      }
    }
    fixture.detectChanges();
    return fixture;
  }

  it('offers every ladder grade, grouped by stage', () => {
    const select: HTMLSelectElement = render().nativeElement.querySelector('#gradeLevel');

    expect(select.tagName).toBe('SELECT');
    expect(select.querySelectorAll('optgroup').length).toBe(4);
    // One placeholder plus the whole ladder.
    expect(select.options.length).toBe(GRADE_LEVELS.length + 1);
    expect(select.options[0].textContent?.trim()).toBe('Select a grade…');
    expect([...select.options].map((o) => o.textContent?.trim())).toContain('Secondary 3');
  });

  it('keeps a grade it cannot place selectable instead of dropping it', () => {
    const select: HTMLSelectElement =
      renderExisting('Evening group B').nativeElement.querySelector('#gradeLevel');

    expect(select.options.length).toBe(GRADE_LEVELS.length + 2);
    expect(select.selectedOptions[0].textContent?.trim()).toBe('Evening group B');
  });

  it('places recognizable legacy text on the ladder', () => {
    const select: HTMLSelectElement =
      renderExisting('أولى ثانوي').nativeElement.querySelector('#gradeLevel');

    expect(select.options.length).toBe(GRADE_LEVELS.length + 1);
    expect(select.selectedOptions[0].textContent?.trim()).toBe('Secondary 1');
  });

  it('labels the options in Arabic when the UI is Arabic', () => {
    TestBed.inject(I18n).setLang('ar');
    const select: HTMLSelectElement = render().nativeElement.querySelector('#gradeLevel');

    const labels = [...select.options].map((o) => o.textContent?.trim());
    expect(labels).toContain('الصف الأول الثانوي');
    expect(labels).toContain('الصف السادس الابتدائي');
    expect([...select.querySelectorAll('optgroup')].map((g) => g.getAttribute('label')))
      .toEqual(['رياض الأطفال', 'المرحلة الابتدائية', 'المرحلة الإعدادية', 'المرحلة الثانوية']);
  });
});
