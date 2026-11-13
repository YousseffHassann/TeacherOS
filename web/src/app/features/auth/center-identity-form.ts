import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  signal,
  viewChild,
  ChangeDetectionStrategy
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { BrandingApi } from '../../core/api.services';
import { accentTokens, applyAccentTokens, dominantColor, monogram } from '../../core/brand-accent';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, CenterBranding } from '../../core/models';
import { ThemeService } from '../../core/theme';
import { LessonCover } from '../lessons/lesson-cover';

const DEFAULT_ACCENT = '#2757c7';

/**
 * Portal identity editor: accent colour (picked, typed, or extracted from the logo) and a
 * bilingual tagline, next to a live mock of the student portal header and a lesson card so the
 * teacher sees the result before saving. The preview box is painted with the same token maths
 * the real portal uses, so what they see is what students get.
 */
@Component({
  selector: 'app-center-identity-form',
  imports: [FormsModule, TPipe, LessonCover],
  template: `
    @if (branding(); as b) {
      <div class="ident-form">
        <div class="fields">
          <div class="field">
            <label for="accent">{{ 'branding.accent' | t }}</label>
            <div class="color-row">
              <input
                id="accent"
                type="color"
                [value]="accent() ?? DEFAULT"
                (input)="accent.set(readColor($event))"
                [attr.aria-label]="'branding.accent' | t"
              />
              <input
                class="hex"
                dir="ltr"
                [value]="accent() ?? ''"
                [placeholder]="DEFAULT"
                (change)="onHexTyped($event)"
                maxlength="7"
              />
              <button
                type="button"
                class="btn btn-outline"
                (click)="fromLogo()"
                [disabled]="!logoSrc()"
              >
                {{ 'branding.useLogoColor' | t }}
              </button>
              <button
                type="button"
                class="btn btn-outline"
                (click)="accent.set(null)"
                [disabled]="!accent()"
              >
                {{ 'branding.defaultColor' | t }}
              </button>
            </div>
            <p class="muted hint">{{ 'branding.accentHint' | t }}</p>
          </div>

          <div class="grid">
            <div class="field">
              <label for="tagline">{{ 'branding.tagline' | t }}</label>
              <input id="tagline" [(ngModel)]="tagline" maxlength="120" />
            </div>
            <div class="field">
              <label for="taglineAr">{{ 'branding.taglineAr' | t }}</label>
              <input id="taglineAr" dir="rtl" [(ngModel)]="taglineAr" maxlength="120" />
            </div>
          </div>
          <p class="muted hint">{{ 'branding.taglineHint' | t }}</p>

          <div class="actions">
            <button type="button" class="btn" (click)="save()" [disabled]="busy()">
              {{ (busy() ? 'common.saving' : 'branding.saveIdentity') | t }}
            </button>
            @if (saved()) {
              <span class="ok">✓ {{ 'branding.identitySaved' | t }}</span>
            }
          </div>
          @if (error(); as message) {
            <div class="alert alert-danger">{{ message }}</div>
          }
        </div>

        <div class="preview" #preview>
          <div class="p-label muted">{{ 'branding.preview' | t }}</div>
          <div class="p-bar">
            <span class="p-tile" [class.plate]="!!logoSrc()">
              @if (logoSrc(); as src) {
                <img [src]="src" alt="" />
              } @else {
                <span class="p-mono">{{ mono(b) }}</span>
              }
            </span>
            <span class="p-word">
              <span class="p-name">{{ i18n.name(b.centerName, b.centerNameAr) }}</span>
              <span class="p-alt">{{ 'sportal.poweredBy' | t }}</span>
            </span>
            <span class="p-nav">
              <span class="p-link active">{{ 'sportal.home' | t }}</span>
              <span class="p-link">{{ 'sportal.myLessons' | t }}</span>
            </span>
          </div>
          @if (previewTagline(); as line) {
            <p class="p-tagline">{{ line }}</p>
          }
          <div class="p-card">
            <app-lesson-cover
              [title]="'branding.previewLesson' | t"
              seed="preview-cover"
              [kicker]="b.centerName"
            >
              <span class="p-ribbon">{{ 'lessons.newBadge' | t }}</span>
            </app-lesson-cover>
            <div class="p-body">
              <strong>{{ 'branding.previewLesson' | t }}</strong>
              <span class="p-btn">{{ 'sportal.open' | t }}</span>
            </div>
          </div>
        </div>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .ident-form {
      display: grid;
      grid-template-columns: minmax(0, 1fr) minmax(240px, 320px);
      gap: 1.5rem;
      align-items: start;
    }
    .fields {
      display: grid;
      gap: 0.5rem;
      min-width: 0;
    }
    .grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 200px), 1fr));
      gap: 0 1rem;
    }
    .color-row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.5rem;
    }
    .color-row input[type='color'] {
      width: 44px;
      height: 36px;
      padding: 2px;
      border: 1px solid var(--line);
      border-radius: 8px;
      background: var(--card);
      cursor: pointer;
    }
    .hex {
      width: 7.5rem;
      font-family: ui-monospace, monospace;
    }
    .hint {
      font-size: 0.85rem;
      margin: 0 0 0.4rem;
    }
    .actions {
      display: flex;
      align-items: center;
      gap: 0.8rem;
      flex-wrap: wrap;
      margin-top: 0.4rem;
    }
    .ok {
      color: var(--ok);
      font-weight: 600;
      font-size: 0.9rem;
    }
    .alert {
      margin: 0.4rem 0 0;
    }

    .preview {
      border: 1px solid var(--line);
      border-radius: var(--radius);
      overflow: hidden;
      background: var(--bg);
      display: grid;
      gap: 0.7rem;
      padding-bottom: 0.9rem;
    }
    .p-label {
      font-size: 0.72rem;
      font-weight: 700;
      letter-spacing: 0.06em;
      text-transform: uppercase;
      padding: 0.6rem 0.9rem 0;
    }
    :host-context(html[lang='ar']) .p-label {
      letter-spacing: 0;
      text-transform: none;
    }
    .p-bar {
      display: flex;
      align-items: center;
      gap: 0.55rem;
      background: var(--card);
      border-block: 1px solid var(--line);
      padding: 0.55rem 0.8rem;
    }
    .p-tile {
      width: 30px;
      height: 30px;
      border-radius: 9px;
      display: grid;
      place-items: center;
      background: var(--brand);
      color: var(--on-brand);
      overflow: hidden;
      flex-shrink: 0;
    }
    .p-tile.plate {
      background: #fff;
      padding: 2px;
    }
    .p-tile img {
      width: 100%;
      height: 100%;
      object-fit: contain;
    }
    .p-mono {
      font-weight: 800;
      font-size: 0.8rem;
    }
    .p-word {
      display: flex;
      flex-direction: column;
      line-height: 1.1;
      min-width: 0;
      flex: 1;
    }
    .p-name {
      font-weight: 800;
      font-size: 0.9rem;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .p-alt {
      font-size: 0.6rem;
      opacity: 0.6;
      font-weight: 600;
    }
    .p-nav {
      display: flex;
      gap: 0.25rem;
    }
    .p-link {
      font-size: 0.72rem;
      font-weight: 600;
      padding: 0.2rem 0.5rem;
      border-radius: 6px;
      color: var(--ink-soft);
    }
    .p-link.active {
      background: var(--brand-soft);
      color: var(--brand);
    }
    .p-tagline {
      margin: 0 0.9rem;
      font-size: 0.82rem;
      color: var(--ink-soft);
    }
    .p-card {
      margin: 0 0.9rem;
      border-radius: 12px;
      overflow: hidden;
      background: var(--card);
      border: 1px solid var(--line);
    }
    .p-ribbon {
      position: absolute;
      top: 0.5rem;
      inset-inline-start: 0.5rem;
      background: var(--brand);
      color: var(--on-brand);
      font-size: 0.62rem;
      font-weight: 800;
      letter-spacing: 0.05em;
      padding: 0.15rem 0.45rem;
      border-radius: 6px;
    }
    .p-body {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 0.5rem;
      padding: 0.6rem 0.75rem;
      font-size: 0.85rem;
    }
    .p-btn {
      background: var(--brand);
      color: var(--on-brand);
      font-size: 0.72rem;
      font-weight: 700;
      padding: 0.25rem 0.6rem;
      border-radius: 7px;
      white-space: nowrap;
    }
    @media (max-width: 760px) {
      .ident-form {
        grid-template-columns: 1fr;
      }
    }
  `,
})
export class CenterIdentityForm {
  /** Fresh logo (from the logo control next door) so the preview follows an upload without a refetch. */
  readonly logoDataUrl = input<string | null | undefined>(undefined);

  protected readonly DEFAULT = DEFAULT_ACCENT;
  private readonly api = inject(BrandingApi);
  private readonly theme = inject(ThemeService);
  protected readonly i18n = inject(I18n);
  private readonly previewBox = viewChild<ElementRef<HTMLElement>>('preview');

  protected readonly branding = signal<CenterBranding | null>(null);
  protected readonly accent = signal<string | null>(null);
  protected readonly tagline = signal('');
  protected readonly taglineAr = signal('');
  protected readonly busy = signal(false);
  protected readonly saved = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly logoSrc = computed(() =>
    this.logoDataUrl() !== undefined ? this.logoDataUrl() : this.branding()?.logoDataUrl,
  );
  protected readonly previewTagline = computed(() => {
    const en = this.tagline().trim(),
      ar = this.taglineAr().trim();
    return this.i18n.lang() === 'ar' ? ar || en : en || ar;
  });

  constructor() {
    this.api.get().subscribe((b) => {
      this.branding.set(b);
      this.accent.set(b.accentColor);
      this.tagline.set(b.tagline ?? '');
      this.taglineAr.set(b.taglineAr ?? '');
    });
    // Paint the preview with the exact tokens the portal derives from this colour.
    effect(() => {
      const box = this.previewBox()?.nativeElement;
      if (!box) return;
      const hex = this.accent();
      applyAccentTokens(box, hex ? accentTokens(hex, this.theme.theme() === 'dark') : {});
    });
  }

  protected mono(b: CenterBranding): string {
    return monogram(this.i18n.name(b.centerName, b.centerNameAr));
  }

  protected readColor(event: Event): string {
    return (event.target as HTMLInputElement).value.toLowerCase();
  }

  protected onHexTyped(event: Event): void {
    const input = event.target as HTMLInputElement;
    const m = /^#?([0-9a-f]{6})$/i.exec(input.value.trim());
    if (m) this.accent.set(`#${m[1].toLowerCase()}`);
    else if (input.value.trim() === '') this.accent.set(null);
    else input.value = this.accent() ?? '';
  }

  /** Reads the logo's dominant colour off a canvas — a one-click brand match. */
  protected fromLogo(): void {
    const src = this.logoSrc();
    if (!src) return;
    const img = new Image();
    img.onload = () => {
      const hex = dominantColor(img);
      if (hex) this.accent.set(hex);
      else this.error.set(this.i18n.t('common.error'));
    };
    img.src = src;
  }

  protected save(): void {
    this.busy.set(true);
    this.error.set(null);
    this.saved.set(false);
    this.api
      .updateIdentity({
        accentColor: this.accent(),
        tagline: this.tagline() || null,
        taglineAr: this.taglineAr() || null,
      })
      .subscribe({
        next: (b) => {
          this.branding.set(b);
          this.accent.set(b.accentColor);
          this.busy.set(false);
          this.saved.set(true);
          setTimeout(() => this.saved.set(false), 4000);
        },
        error: (response: HttpErrorResponse) => {
          const problem = response.error as ApiProblem | null;
          this.error.set(problem?.detail ?? this.i18n.t('common.error'));
          this.busy.set(false);
        },
      });
  }
}
