import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { StudentPortalApi } from '../core/api.services';
import { I18n, TPipe } from '../core/i18n';
import { StudentQrCode } from '../core/models';

/** The student's own monthly entry pass — shown at the door for camera check-in. */
@Component({
  selector: 'app-portal-qr',
  imports: [DatePipe, TPipe],
  template: `
    <h1>{{ 'sportal.myPass' | t }}</h1>

    @if (noPass()) {
      <p class="muted">{{ 'sportal.onlineNoPass' | t }}</p>
    } @else if (qr(); as pass) {
      <div class="card pass-card">
        @if (!pass.paymentCurrent) {
          <div class="alert alert-warn">{{ 'sportal.passSuspended' | t }}</div>
        }
        <img [src]="'data:image/png;base64,' + pass.pngBase64" [alt]="i18n.name(pass.studentName, pass.studentNameAr)"
             [class.suspended]="!pass.paymentCurrent" />
        <div class="pass-name">{{ i18n.name(pass.studentName, pass.studentNameAr) }}</div>
        <div class="muted">
          {{ 'sportal.passValidUntil' | t }} {{ pass.validToUtc | date: 'mediumDate' }}
        </div>
        <p class="muted hint">{{ 'sportal.passHint' | t }}</p>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .pass-card {
      max-width: 420px; margin: 0 auto; text-align: center; padding: 1.6rem;
    }
    img {
      width: min(78vw, 300px); image-rendering: pixelated;
      background: #fff; border-radius: 12px; padding: 10px;
      border: 1px solid var(--line);
    }
    .pass-name { font-size: 1.15rem; font-weight: 700; margin-top: 0.7rem; }
    .hint { margin-top: 0.8rem; font-size: 0.85rem; }
    img.suspended { opacity: 0.25; filter: grayscale(1); }
  `,
})
export class PortalQrPage {
  private readonly api = inject(StudentPortalApi);
  protected readonly i18n = inject(I18n);
  protected readonly qr = signal<StudentQrCode | null>(null);
  /** Online-only students have no pass; reached only by a direct URL (the nav link is hidden). */
  protected readonly noPass = signal(false);

  constructor() {
    this.api.myQrCode().subscribe({
      next: (pass) => this.qr.set(pass),
      error: () => this.noPass.set(true),
    });
  }
}
