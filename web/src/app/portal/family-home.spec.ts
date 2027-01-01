import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { I18n } from '../core/i18n';
import { ChildOverview } from '../core/models';
import { FamilyHomePage } from './family-home';

const child = (o: Partial<ChildOverview> = {}): ChildOverview => ({
  studentId: 's1',
  fullName: 'Sara Test',
  fullNameAr: null,
  gradeLevel: null,
  attendance: { totalSessions: 10, present: 7, late: 1, absent: 2, excused: 0, attendanceRate: 80 },
  missingAssignments: 0,
  averageGradePercent: 84,
  latestGrades: [],
  overduePayments: 0,
  outstandingBalance: 0,
  canPayOnline: true,
  ...o,
});

describe('Parent dashboard', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(I18n).lang.set('en');
    http = TestBed.inject(HttpTestingController);
  });

  async function render(children: ChildOverview[]) {
    const fixture = TestBed.createComponent(FamilyHomePage);
    fixture.detectChanges();
    http.expectOne((r) => r.url.endsWith('/parent-portal/dashboard')).flush({ parentName: 'Mona', children });
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('says so when a child needs nothing', async () => {
    const { el } = await render([child()]);
    expect(el.querySelector('.all-clear')).not.toBeNull();
    expect(el.querySelectorAll('.need').length).toBe(0);
  });

  it('puts fees and missing homework first, with a way to pay', async () => {
    const { el } = await render([child({ outstandingBalance: 450, overduePayments: 1, missingAssignments: 2 })]);
    expect(el.querySelectorAll('.need').length).toBe(2);
    expect(el.querySelector('.all-clear')).toBeNull();
    expect(el.querySelector('a[href="/family/pay/s1"]')).not.toBeNull();
  });

  it('shows the fees but no pay button when the center takes no online payments', async () => {
    const { el } = await render([child({ outstandingBalance: 450, overduePayments: 1, canPayOnline: false })]);
    expect(el.querySelector('.need')?.textContent).toContain('450');
    expect(el.querySelector('a[href="/family/pay/s1"]')).toBeNull();
  });

  it('draws no bar for work that is not graded yet', async () => {
    const grade = { sourceType: 'Exam' as const, title: 'Quiz', dateUtc: null, maxScore: 10 };
    const { el } = await render([
      child({ latestGrades: [{ ...grade, sourceId: 'a', score: 6 }, { ...grade, sourceId: 'b', score: null }] }),
    ]);
    expect(el.querySelectorAll('.grades li').length).toBe(2);
    expect(el.querySelectorAll('.g-bar').length).toBe(1);
  });

  it('keeps the rest of the card when the Arena figures cannot be loaded', async () => {
    const { fixture, el } = await render([child()]);
    http
      .expectOne((r) => r.url.endsWith('/arena/xp/students/s1'))
      .flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('h2')?.textContent).toContain('Sara Test');
    expect(el.querySelector('.journey')).toBeNull();
    expect(el.textContent).toContain('80%');
  });
});
