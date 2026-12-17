import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ThemeService } from '../core/theme';
import { ThemeSwitch } from './theme-switch';

describe('ThemeSwitch', () => {
  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [ThemeSwitch],
      providers: [provideZonelessChangeDetection()],
    }).compileComponents();
  });

  it('toggles the shared ThemeService on click', () => {
    const theme = TestBed.inject(ThemeService);
    theme.set('light');
    const fixture = TestBed.createComponent(ThemeSwitch);
    fixture.detectChanges();

    const button = fixture.nativeElement.querySelector('button') as HTMLButtonElement;
    expect(button.classList.contains('is-light')).toBe(true);
    button.click();
    fixture.detectChanges();
    expect(theme.theme()).toBe('dark');
    expect(button.classList.contains('is-light')).toBe(false);
    expect(button.getAttribute('aria-pressed')).toBe('true');
  });

  it('gives every instance unique SVG pattern ids', () => {
    const a = TestBed.createComponent(ThemeSwitch);
    const b = TestBed.createComponent(ThemeSwitch);
    a.detectChanges();
    b.detectChanges();
    const ids = [a, b].flatMap((f) =>
      Array.from(f.nativeElement.querySelectorAll('pattern') as NodeListOf<SVGPatternElement>).map(
        (p) => p.id,
      ),
    );
    expect(new Set(ids).size).toBe(ids.length);
  });
});
