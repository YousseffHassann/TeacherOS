import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { chatDay, chatListStamp, chatTime, initialOf } from './chat-format';
import { I18n } from './i18n';

describe('chat dates', () => {
  // Local times, so the day boundaries match the reader's clock in any time zone.
  const now = new Date(2026, 9, 14, 13, 40);
  const at = (daysBack: number, hour = 9, minute = 5) =>
    new Date(2026, 9, 14 - daysBack, hour, minute).toISOString();
  let i18n: I18n;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });
    i18n = TestBed.inject(I18n);
  });

  it('names the day like a messenger: today, yesterday, a weekday, then the date', () => {
    i18n.lang.set('en');
    expect(chatDay(at(0), i18n, now)).toBe('Today');
    expect(chatDay(at(1), i18n, now)).toBe('Yesterday');
    expect(chatDay(at(3), i18n, now)).toBe('Sunday');
    expect(chatDay(at(30), i18n, now)).toBe('September 14');
    expect(chatDay(new Date(2025, 11, 31).toISOString(), i18n, now)).toBe('December 31, 2025');
  });

  it('writes Arabic dates in Arabic, keeping Latin digits so nothing reads scrambled', () => {
    i18n.lang.set('ar');
    expect(chatDay(at(0), i18n, now)).toBe('اليوم');
    expect(chatDay(at(1), i18n, now)).toBe('أمس');
    expect(chatTime(at(0, 13, 31), i18n)).toMatch(/^1:31\s?م$/);
    expect(chatListStamp(at(30), i18n, now)).toMatch(/^14 /);
  });

  it('stamps an inbox row with a time today and a short date before that', () => {
    i18n.lang.set('en');
    expect(chatListStamp(at(0, 13, 31), i18n, now)).toBe('1:31 PM');
    expect(chatListStamp(at(1), i18n, now)).toBe('Yesterday');
    expect(chatListStamp(at(30), i18n, now)).toBe('Sep 14');
  });

  it('takes an avatar letter from either script', () => {
    expect(initialOf(' nahed essam')).toBe('N');
    expect(initialOf('محمد علاء')).toBe('م');
    expect(initialOf('')).toBe('?');
  });
});
