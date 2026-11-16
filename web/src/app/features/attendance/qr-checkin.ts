import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { AttendanceApi } from '../../core/api.services';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { AttendanceSession, QrCheckinResult, QrSessionCheckinResult } from '../../core/models';
import { QrCameraScanner } from './qr-camera';

/**
 * QR scan station. Two modes:
 * - session mode: scans mark the student Present in the selected attendance session;
 * - identity mode: scans only resolve/verify the student.
 * Input paths: phone/tablet camera (in-page viewfinder) or a USB scanner
 * typing into the text field.
 */
@Component({
  selector: 'app-qr-checkin',
  imports: [FormsModule, DatePipe, TPipe, GradeLevelPipe, QrCameraScanner],
  template: `
    <div class="page-head">
      <h1>{{ 'checkin.title' | t }}</h1>
    </div>

    <div class="card checkin-card">
      <p class="muted">{{ 'checkin.hint' | t }}</p>

      <div class="mode-row">
        <select [(ngModel)]="sessionId">
          <option value="">{{ 'checkin.identityMode' | t }}</option>
          @for (session of sessions(); track session.id) {
            <option [value]="session.id">
              {{ session.courseTitle }} — {{ session.groupName ?? session.lessonTitle }} ({{ session.sessionDateUtc | date: 'shortDate' }})
            </option>
          }
        </select>
        @if (!sessionId) {
          <div class="alert alert-warn identity-note">{{ 'checkin.identityOnlyNote' | t }}</div>
        }
      </div>

      <app-qr-camera [paused]="busy()" (scanned)="onCameraScan($event)" />

      <form (ngSubmit)="check()" class="row">
        <input
          type="text"
          name="token"
          dir="ltr"
          [(ngModel)]="token"
          [placeholder]="'attendance.scanPlaceholder' | t"
          autocomplete="off"
        />
        <button class="btn" type="submit" [disabled]="!token.trim() || busy()">
          {{ (busy() ? 'checkin.checking' : 'checkin.check') | t }}
        </button>
      </form>

      @if (sessionId) {
        <div class="divider"><span>{{ 'checkin.forgotQr' | t }}</span></div>
        <form (ngSubmit)="checkExternalCode()" class="row external-code-row">
          <input
            type="text"
            name="externalCode"
            dir="ltr"
            [(ngModel)]="externalCode"
            [placeholder]="'checkin.externalCodePlaceholder' | t"
            autocomplete="off"
          />
          <button class="btn btn-outline" type="submit" [disabled]="!externalCode.trim() || busy()">
            {{ (busy() ? 'checkin.checking' : 'checkin.useExternalCode') | t }}
          </button>
        </form>
      }

      @if (result(); as r) {
        @if (r.isValid) {
          <div class="alert alert-ok result">
            ✓ <strong>{{ i18n.name(r.studentName, r.studentNameAr) }}</strong>
            @if (r.gradeLevel) { <span> — {{ r.gradeLevel | gradeLevel }}</span> }
            <div class="muted">{{ (r.marked ? 'checkin.markedInSession' : 'checkin.success') | t }}</div>
          </div>
        } @else {
          <div class="alert alert-danger result">✗ {{ r.reason }}</div>
        }
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .checkin-card { max-width: 560px; }
    .mode-row { margin: 0.8rem 0 0.4rem; }
    .mode-row select { width: 100%; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .identity-note { margin-top: 0.5rem; font-size: 0.85rem; }
    .row { display: flex; gap: 0.6rem; margin: 0.6rem 0 0.9rem; }
    .row input { flex: 1; border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.75rem; font-size: 0.95rem; }
    .divider { display: flex; align-items: center; gap: 0.7rem; color: var(--ink-soft); font-size: 0.85rem; }
    .divider::before, .divider::after { content: ''; height: 1px; background: var(--line); flex: 1; }
    .external-code-row { margin-bottom: 0.9rem; }
    .result { margin-top: 0.5rem; }
  `,
})
export class QrCheckinPage {
  private readonly api = inject(AttendanceApi);
  protected readonly i18n = inject(I18n);

  protected token = '';
  protected externalCode = '';
  protected sessionId = '';
  protected readonly busy = signal(false);
  protected readonly sessions = signal<AttendanceSession[]>([]);
  protected readonly result = signal<
    (QrCheckinResult & { marked?: boolean }) | (QrSessionCheckinResult & { gradeLevel?: string | null }) | null
  >(null);

  constructor() {
    this.api.sessions(1, 10).subscribe((r) => {
      this.sessions.set(r.items);
      // Teachers at the door expect scans to count: preselect today's session
      // when one exists (most recent first); identity-only stays one click away.
      const today = new Date().toDateString();
      const todaysSession = r.items.find(
        (s) => new Date(s.sessionDateUtc).toDateString() === today,
      );
      if (todaysSession && !this.sessionId) this.sessionId = todaysSession.id;
    });
  }

  onCameraScan(value: string): void {
    this.token = value;
    this.check();
  }

  check(): void {
    const token = this.token.trim();
    if (!token) return;
    this.busy.set(true);

    const request: Observable<QrCheckinResult | QrSessionCheckinResult> = this.sessionId
      ? this.api.qrSessionCheckin(this.sessionId, token)
      : this.api.qrCheckin(token);

    request.subscribe({
      next: (result) => {
        this.result.set(result);
        this.busy.set(false);
        this.token = '';
      },
      error: (response) => {
        this.result.set(response.error ?? { isValid: false, reason: 'Check-in failed.' });
        this.busy.set(false);
        this.token = '';
      },
    });
  }

  checkExternalCode(): void {
    const externalCode = this.externalCode.trim();
    if (!externalCode || !this.sessionId) return;
    this.busy.set(true);

    this.api.externalCodeCheckin(this.sessionId, externalCode).subscribe({
      next: (result) => {
        this.result.set(result);
        this.busy.set(false);
        this.externalCode = '';
      },
      error: (response) => {
        this.result.set(response.error ?? { isValid: false, reason: this.i18n.t('checkin.failed') });
        this.busy.set(false);
        this.externalCode = '';
      },
    });
  }
}
