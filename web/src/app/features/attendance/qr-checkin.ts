import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { AttendanceApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { AttendanceSession, QrCheckinResult, QrSessionCheckinResult } from '../../core/models';

/**
 * QR scan station. Two modes:
 * - session mode: scans mark the student Present in the selected attendance session;
 * - identity mode: scans only resolve/verify the student.
 */
@Component({
  selector: 'app-qr-checkin',
  imports: [FormsModule, DatePipe, TPipe],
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
              {{ session.courseTitle }} — {{ session.groupName }} ({{ session.sessionDateUtc | date: 'shortDate' }})
            </option>
          }
        </select>
      </div>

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

      @if (result(); as r) {
        @if (r.isValid) {
          <div class="alert alert-ok result">
            ✓ <strong>{{ r.studentName }}</strong>
            @if (r.gradeLevel) { <span> — {{ r.gradeLevel }}</span> }
            <div class="muted">{{ (r.marked ? 'checkin.markedInSession' : 'checkin.success') | t }}</div>
          </div>
        } @else {
          <div class="alert alert-danger result">✗ {{ r.reason }}</div>
        }
      }
    </div>
  `,
  styles: `
    .checkin-card { max-width: 560px; }
    .mode-row { margin: 0.8rem 0 0.4rem; }
    .mode-row select { width: 100%; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .row { display: flex; gap: 0.6rem; margin: 0.6rem 0 0.9rem; }
    .row input { flex: 1; border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.75rem; font-size: 0.95rem; }
    .result { margin-top: 0.5rem; }
  `,
})
export class QrCheckinPage {
  private readonly api = inject(AttendanceApi);

  protected token = '';
  protected sessionId = '';
  protected readonly busy = signal(false);
  protected readonly sessions = signal<AttendanceSession[]>([]);
  protected readonly result = signal<
    (QrCheckinResult & { marked?: boolean }) | (QrSessionCheckinResult & { gradeLevel?: string | null }) | null
  >(null);

  constructor() {
    this.api.sessions(1, 10).subscribe((r) => this.sessions.set(r.items));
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
}
