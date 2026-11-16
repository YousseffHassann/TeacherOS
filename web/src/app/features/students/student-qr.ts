import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { StudentsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { StudentQrCode } from '../../core/models';

@Component({
  selector: 'app-student-qr',
  imports: [RouterLink, DatePipe, TPipe],
  template: `
    <div class="page-head no-print">
      <h1>{{ 'qr.title' | t }}</h1>
      <a class="btn btn-outline" routerLink="/students">{{ 'common.back' | t }}</a>
    </div>

    @if (qr(); as code) {
      <div class="card qr-card">
        <h2>{{ i18n.name(code.studentName, code.studentNameAr) }}</h2>
        @if (!code.paymentCurrent) {
          <div class="alert alert-warn">{{ 'qr.paymentSuspended' | t }}</div>
        }
        <p class="muted">
          {{ 'qr.valid' | t }} {{ code.validFromUtc | date: 'mediumDate' }} –
          {{ code.validToUtc | date: 'mediumDate' }} {{ 'qr.renews' | t }}
        </p>
        <img [src]="imageSrc()" alt="Student QR code" class="qr-img" />
        <p class="muted period">{{ 'qr.period' | t }} {{ code.periodYear }}-{{ code.periodMonth.toString().padStart(2, '0') }}</p>

        <div class="actions no-print">
          <button class="btn" (click)="print()">{{ 'qr.print' | t }}</button>
          <button class="btn btn-danger" (click)="regenerate()" [disabled]="busy()">
            {{ (busy() ? 'qr.regenerating' : 'qr.regen') | t }}
          </button>
        </div>
        <p class="muted hint no-print">{{ 'qr.hint' | t }}</p>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .qr-card { max-width: 420px; text-align: center; }
    .qr-img { width: min(260px, 100%); height: auto; aspect-ratio: 1; image-rendering: pixelated; margin: 0.5rem auto; display: block; }
    .actions { display: flex; flex-wrap: wrap; gap: 0.6rem; justify-content: center; margin-top: 0.5rem; }
    .period { font-size: 0.85rem; }
    .hint { font-size: 0.8rem; margin-top: 0.8rem; }
  `,
})
export class StudentQrPage {
  readonly id = input.required<string>();

  private readonly api = inject(StudentsApi);
  protected readonly i18n = inject(I18n);

  protected readonly qr = signal<StudentQrCode | null>(null);
  protected readonly busy = signal(false);
  protected readonly imageSrc = computed(() => `data:image/png;base64,${this.qr()?.pngBase64 ?? ''}`);

  constructor() {
    effect(() => {
      const studentId = this.id();
      this.api.qrCode(studentId).subscribe((code) => this.qr.set(code));
    });
  }

  regenerate(): void {
    this.busy.set(true);
    this.api.regenerateQrCode(this.id()).subscribe({
      next: (code) => {
        this.qr.set(code);
        this.busy.set(false);
      },
      error: () => this.busy.set(false),
    });
  }

  print(): void {
    window.print();
  }
}
