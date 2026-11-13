import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { GroupsApi, StudentsApi } from '../../core/api.services';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { CenterBranding, Group, StudentQrCardSheet } from '../../core/models';
import { CenterLogo } from './center-logo';

/**
 * Bulk QR pass print: every active center student's card for the current month on one
 * sheet, each carrying the center logo + name and the Muthabr mark. The toolbar (group
 * filter, logo upload, print button) is hidden when printing; cards flow 2 × 4 per A4 page.
 */
@Component({
  selector: 'app-student-qr-cards',
  imports: [RouterLink, FormsModule, TPipe, GradeLevelPipe, CenterLogo],
  template: `
    <div class="page-head no-print">
      <h1>{{ 'qrCards.title' | t }}</h1>
      <div class="head-actions">
        <a class="btn btn-outline" routerLink="/students">{{ 'common.back' | t }}</a>
        <button class="btn" (click)="print()" [disabled]="!sheet()?.cards?.length">
          {{ 'qrCards.print' | t }}
        </button>
      </div>
    </div>

    <div class="card toolbar no-print">
      <app-center-logo (changed)="onBrandingChanged($event)" />
      <div class="filters">
        <label for="group">{{ 'qrCards.group' | t }}</label>
        <select id="group" [ngModel]="groupId()" (ngModelChange)="onGroupChange($event)">
          <option value="">{{ 'qrCards.allStudents' | t }}</option>
          @for (g of groups(); track g.id) {
            <option [value]="g.id">{{ g.name }} · {{ g.courseTitle }}</option>
          }
        </select>
        @if (sheet(); as s) {
          <span class="muted">
            {{ s.cards.length }} {{ 'qrCards.count' | t }} · {{ 'qr.period' | t }} {{ periodLabel() }}
          </span>
        }
      </div>
      <p class="muted hint">{{ 'qrCards.hint' | t }}</p>
      @if (error()) {
        <div class="alert alert-danger">{{ 'qrCards.loadError' | t }}</div>
      }
    </div>

    @if (sheet(); as s) {
      @if (s.cards.length === 0) {
        <p class="muted no-print">{{ 'qrCards.empty' | t }}</p>
      }
      <div class="sheet">
        @for (c of s.cards; track c.studentId) {
          <article class="qr-card">
            <header class="card-head">
              @if (s.logoDataUrl) {
                <img class="center-logo" [src]="s.logoDataUrl" alt="" />
              }
              <div class="center-names">
                <div class="center-name">{{ i18n.name(s.centerName, s.centerNameAr) }}</div>
                @if (altName(s.centerName, s.centerNameAr); as alt) {
                  <div class="center-alt">{{ alt }}</div>
                }
              </div>
            </header>
            <div class="card-body">
              <img class="qr" [src]="'data:image/png;base64,' + c.pngBase64" alt="QR" />
              <div class="details">
                <div class="student-name">{{ i18n.name(c.studentName, c.studentNameAr) }}</div>
                @if (altName(c.studentName, c.studentNameAr); as alt) {
                  <div class="student-alt">{{ alt }}</div>
                }
                @if (c.gradeLevel) {
                  <div class="grade">{{ c.gradeLevel | gradeLevel }}</div>
                }
                <div class="period">{{ 'qrCards.validFor' | t }} {{ periodLabel() }}</div>
              </div>
            </div>
            <footer class="card-foot">
              <span class="brand">
                <svg viewBox="0 0 48 48" aria-hidden="true">
                  <defs>
                    <linearGradient id="qr-brand-g" x1="0" y1="0" x2="1" y2="1">
                      <stop offset="0" stop-color="#4A74DC" /><stop offset="1" stop-color="#1E46A8" />
                    </linearGradient>
                  </defs>
                  <rect width="48" height="48" rx="13" fill="url(#qr-brand-g)" />
                  <circle cx="24" cy="21.5" r="6.5" fill="#fff" />
                  <path d="M24 7.5v3.2M12.6 12.2l2.3 2.3M35.4 12.2l-2.3 2.3M8 21.5h3.2M36.8 21.5H40"
                        fill="none" stroke="#fff" stroke-width="2.8" stroke-linecap="round" />
                  <path d="M24 40c-4-3-10-3.6-15-2V24c5-1.6 11-1 15 2z" fill="#fff" />
                  <path d="M24 40c4-3 10-3.6 15-2V24c-5-1.6-11-1-15 2z" fill="#fff" opacity="0.72" />
                </svg>
                {{ 'app.name' | t }}
              </span>
              <span>{{ 'qrCards.scanHint' | t }}</span>
            </footer>
          </article>
        }
      </div>
    } @else if (!error()) {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .head-actions { display: flex; gap: 0.6rem; flex-wrap: wrap; }
    .toolbar { display: grid; gap: 0.9rem; margin-bottom: 1.2rem; }
    .filters { display: flex; flex-wrap: wrap; align-items: center; gap: 0.6rem; }
    .filters select {
      border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.6rem;
      font: inherit; min-width: 200px;
    }
    .hint { font-size: 0.85rem; margin: 0; }

    /* Cards are physical objects: fixed millimetre size, always dark-on-white whatever the theme. */
    .sheet {
      display: grid; grid-template-columns: repeat(2, 1fr); gap: 6mm;
      max-width: 190mm; margin: 0 auto;
    }
    .qr-card {
      box-sizing: border-box; height: 56mm; padding: 3.5mm 4mm;
      display: flex; flex-direction: column; gap: 2mm; overflow: hidden;
      background: #fff; color: #111; border: 0.4mm solid #444; border-radius: 3mm;
      break-inside: avoid; page-break-inside: avoid;
      -webkit-print-color-adjust: exact; print-color-adjust: exact;
    }
    .card-head {
      display: flex; align-items: center; gap: 3mm; min-height: 11mm;
      padding-bottom: 1.5mm; border-bottom: 0.3mm solid #ccc;
    }
    .center-logo { height: 10mm; width: auto; max-width: 28mm; object-fit: contain; flex-shrink: 0; }
    .center-names { min-width: 0; overflow-wrap: anywhere; }
    .center-name { font-weight: 800; font-size: 11pt; line-height: 1.15; }
    .center-alt { font-size: 8pt; color: #555; }
    .card-body { display: flex; align-items: center; gap: 4mm; flex: 1; min-height: 0; }
    .qr { width: 30mm; height: 30mm; image-rendering: pixelated; flex-shrink: 0; }
    .details { flex: 1; min-width: 0; display: grid; gap: 1mm; overflow-wrap: anywhere; }
    .student-name { font-weight: 800; font-size: 12pt; line-height: 1.15; }
    .student-alt { font-size: 9pt; color: #333; }
    .grade { font-size: 9pt; }
    .period { font-size: 8pt; color: #555; }
    .card-foot {
      display: flex; justify-content: space-between; align-items: center; gap: 2mm;
      font-size: 7pt; color: #666; padding-top: 1.2mm; border-top: 0.3mm solid #ddd;
    }
    .brand { display: inline-flex; align-items: center; gap: 1.2mm; font-weight: 700; color: #2757C7; }
    .brand svg { width: 4mm; height: 4mm; }

    @media (max-width: 640px) {
      .sheet { grid-template-columns: 1fr; }
    }
    @media print {
      .sheet { max-width: none; gap: 5mm; }
    }
    @page { size: A4 portrait; margin: 10mm; }
  `,
})
export class StudentQrCardsPage {
  private readonly api = inject(StudentsApi);
  private readonly groupsApi = inject(GroupsApi);
  protected readonly i18n = inject(I18n);

  protected readonly sheet = signal<StudentQrCardSheet | null>(null);
  protected readonly groups = signal<Group[]>([]);
  protected readonly groupId = signal('');
  protected readonly error = signal(false);

  /** "September 2026" / "سبتمبر 2026" for the sheet's validity month. */
  protected readonly periodLabel = computed(() => {
    const s = this.sheet();
    if (!s) return '';
    const locale = this.i18n.lang() === 'ar' ? 'ar-EG-u-nu-latn' : 'en-GB';
    return new Date(Date.UTC(s.periodYear, s.periodMonth - 1, 1)).toLocaleDateString(locale, {
      month: 'long',
      year: 'numeric',
      timeZone: 'UTC',
    });
  });

  constructor() {
    this.load();
    this.groupsApi
      .list(1, 100)
      .subscribe((r) => this.groups.set(r.items.filter((g) => g.isActive)));
  }

  onGroupChange(id: string): void {
    this.groupId.set(id);
    this.load();
  }

  /** Re-render the cards with the new logo/name — nothing needs re-minting. */
  onBrandingChanged(b: CenterBranding): void {
    const s = this.sheet();
    if (s) {
      this.sheet.set({
        ...s,
        logoDataUrl: b.logoDataUrl,
        centerName: b.centerName,
        centerNameAr: b.centerNameAr,
      });
    }
  }

  /** The other-language name, when there is one and it differs, so the card reads in both scripts. */
  protected altName(en: string, ar: string | null): string | null {
    const arTrimmed = ar?.trim();
    if (!arTrimmed || arTrimmed === en) return null;
    return this.i18n.isRtl() ? en : arTrimmed;
  }

  print(): void {
    window.print();
  }

  private load(): void {
    this.error.set(false);
    this.sheet.set(null);
    this.api.qrCards(this.groupId() || undefined).subscribe({
      next: (s) => this.sheet.set(s),
      error: () => this.error.set(true),
    });
  }
}
