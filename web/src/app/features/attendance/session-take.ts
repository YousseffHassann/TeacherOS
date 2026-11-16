import { ResponsiveTable } from '../../core/responsive-table';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AttendanceApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { WhatsAppShareList } from '../notifications/whatsapp-share';
import { AttendanceStatus, SessionDetail, SessionRosterEntry, WhatsAppContact } from '../../core/models';
import { QrCameraScanner } from './qr-camera';

interface RosterRow {
  studentId: string;
  fullName: string;
  fullNameAr: string | null;
  gradeLevel: string | null;
  status: AttendanceStatus | null;
  note: string | null;
  method: string | null;
  groupName?: string | null;
  enrolledInLesson?: boolean;
}

/** Fast-entry attendance grid: one tap per student, QR quick-scan (camera or USB scanner), one save for the class. */
@Component({
  selector: 'app-session-take',
  imports: [ResponsiveTable, RouterLink, DatePipe, FormsModule, TPipe, WhatsAppShareList, GradeLevelPipe, QrCameraScanner],
  template: `
    @if (detail(); as d) {
      <div class="page-head">
        <div>
          <h1>{{ d.session.courseTitle }} — {{ d.session.groupName ?? ('latt.lessonSheet' | t) }}</h1>
          @if (d.session.lessonTitle) { <p class="lesson-line">📘 {{ d.session.lessonTitle }}</p> }
          <p class="muted">{{ d.session.sessionDateUtc | date: 'medium' }}
            @if (d.session.notes) { · {{ d.session.notes }} }
            @if (d.session.endedAtUtc) {
              <span class="badge">{{ 'attendance.endedBadge' | t }}</span>
            } @else {
              <span class="badge badge-warn">{{ 'attendance.openBadge' | t }}</span>
            }
          </p>
        </div>
        @if (d.session.lessonId) {
          <a class="btn btn-outline" [routerLink]="['/lessons', d.session.lessonId]">{{ 'common.back' | t }}</a>
        } @else {
          <a class="btn btn-outline" routerLink="/attendance">{{ 'common.back' | t }}</a>
        }
      </div>

      @if (message()) {
        <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ message() }}</div>
      }

      <div class="no-print">
        <app-whatsapp-share [contacts]="whatsAppContacts()" />
      </div>

      <div class="card scan-card no-print">
        <p class="muted">{{ 'attendance.scanHint' | t }}</p>
        <app-qr-camera [paused]="checking()" (scanned)="onCameraScan($event)" />
        <form class="scan-row" (ngSubmit)="scan()">
          <input dir="ltr" [placeholder]="'attendance.scanPlaceholder' | t" [(ngModel)]="scanToken" name="scanToken" autocomplete="off" />
          <button class="btn" type="submit" [disabled]="!scanToken.trim()">{{ 'attendance.mark' | t }}</button>
        </form>
        <p class="muted fallback-label">{{ 'attendance.externalCodeHint' | t }}</p>
        <form class="scan-row" (ngSubmit)="checkExternalCode()">
          <input dir="ltr" [placeholder]="'checkin.externalCodePlaceholder' | t" [(ngModel)]="externalCode" name="externalCode" autocomplete="off" />
          <button class="btn btn-outline" type="submit" [disabled]="!externalCode.trim()">{{ 'checkin.useExternalCode' | t }}</button>
        </form>
      </div>

      <div class="card">
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'parents.student' | t }}</th>
              <th>{{ 'common.grade' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
            </tr>
          </thead>
          <tbody>
            @for (row of rows(); track row.studentId) {
              <tr>
                <td>
                  {{ i18n.name(row.fullName, row.fullNameAr) }}
                  @if (row.enrolledInLesson) { <span class="badge badge-warn" [title]="'latt.enrolledHint' | t">💳 {{ 'latt.enrolled' | t }}</span> }
                  @if (!d.session.groupId && row.groupName) { <span class="badge">{{ row.groupName }}</span> }
                  @if (row.method === 'Qr') { <span class="badge badge-ok">QR</span> }
                  @if (row.method === 'ExternalCode') { <span class="badge">{{ 'checkin.studentCode' | t }}</span> }
                  @if (row.method === 'Online') { <span class="badge badge-ok">{{ 'checkin.online' | t }}</span> }
                </td>
                <td>{{ row.gradeLevel | gradeLevel }}</td>
                <td class="status-cell">
                  @for (status of statuses; track status) {
                    <button
                      type="button"
                      class="status-btn"
                      [class.selected]="row.status === status"
                      [class.present]="status === 'Present'"
                      [class.absent]="status === 'Absent'"
                      [class.late]="status === 'Late'"
                      [class.excused]="status === 'Excused'"
                      (click)="setStatus(row, status)"
                    >
                      {{ 'att.' + status | t }}
                    </button>
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="3" class="muted">{{ 'groups.noStudents' | t }}</td></tr>
            }
          </tbody>
        </table>

        <div class="save-row no-print">
          <p class="muted end-hint">{{ (d.session.endedAtUtc ? 'attendance.endedHint' : 'attendance.openHint') | t }}</p>
          @if (!d.session.endedAtUtc) {
            <button class="btn btn-outline" [disabled]="busy()" (click)="endLesson()">{{ 'attendance.endLesson' | t }}</button>
          }
          <button class="btn" [disabled]="busy()" (click)="saveAll()">
            {{ (busy() ? 'common.saving' : 'attendance.saveMarks') | t }}
          </button>
        </div>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .lesson-line { margin: -0.3rem 0 0.2rem; font-weight: 600; }
    .scan-card { margin-bottom: 1rem; }
    .scan-row { display: flex; gap: 0.6rem; margin-top: 0.4rem; }
    .scan-row input { flex: 1; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .fallback-label { margin: 0.8rem 0 0; }
    .status-cell { display: flex; gap: 0.35rem; flex-wrap: wrap; }
    .status-btn {
      border: 1px solid var(--line); background: var(--card); border-radius: 999px;
      padding: 0.22rem 0.7rem; font-size: 0.82rem; cursor: pointer; color: var(--ink-soft);
    }
    .status-btn.selected.present { background: var(--ok-bg); color: var(--ok); border-color: var(--ok); }
    .status-btn.selected.absent { background: var(--danger-bg); color: var(--danger); border-color: var(--danger); }
    .status-btn.selected.late { background: var(--warn-bg); color: var(--warn); border-color: var(--warn); }
    .status-btn.selected.excused { background: var(--brand-soft); color: var(--brand); border-color: var(--brand); }
    .save-row { margin-top: 1rem; display: flex; justify-content: flex-end; align-items: center; gap: 0.6rem; flex-wrap: wrap; }
    .end-hint { flex: 1 1 16rem; margin: 0; font-size: 0.82rem; }
  `,
})
export class SessionTakePage {
  readonly id = input.required<string>();

  private readonly api = inject(AttendanceApi);
  protected readonly i18n = inject(I18n);
  private readonly dialog = inject(DialogService);

  protected readonly detail = signal<SessionDetail | null>(null);
  protected readonly rows = signal<RosterRow[]>([]);
  protected readonly busy = signal(false);
  /** A QR check-in is in flight — the camera holds off decoding until it lands. */
  protected readonly checking = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);
  protected readonly whatsAppContacts = signal<WhatsAppContact[]>([]);
  protected scanToken = '';
  protected externalCode = '';

  protected readonly statuses: AttendanceStatus[] = ['Present', 'Absent', 'Late', 'Excused'];

  constructor() {
    effect(() => this.reload(this.id()));
  }

  setStatus(row: RosterRow, status: AttendanceStatus): void {
    this.rows.update((rows) =>
      rows.map((r) => (r.studentId === row.studentId ? { ...r, status, method: 'Manual' } : r)),
    );
  }

  saveAll(): void {
    const marked = this.rows().filter((r) => r.status !== null);
    if (marked.length === 0) return;
    this.busy.set(true);
    this.api
      .mark(this.id(), marked.map((r) => ({ studentId: r.studentId, status: r.status!, note: r.note })))
      .subscribe({
        next: (detail) => {
          this.apply(detail);
          this.notify('attendance.saved', false);
        },
        error: () => this.notify('common.error', true),
      });
  }

  /** Saves the taps not saved yet, then closes the sheet: whoever is still unmarked is absent. */
  async endLesson(): Promise<void> {
    const unmarked = this.rows().filter((r) => r.status === null).length;
    const confirmed = await this.dialog.confirm({
      title: this.i18n.t('attendance.endTitle'),
      message: unmarked
        ? this.i18n.t('attendance.endConfirm').replace('{n}', String(unmarked))
        : this.i18n.t('attendance.endConfirmNone'),
      confirmText: this.i18n.t('attendance.endLesson'),
      danger: unmarked > 0,
    });
    if (!confirmed) return;
    this.busy.set(true);
    const marked = this.rows().filter((r) => r.status !== null);
    this.api
      .end(this.id(), marked.map((r) => ({ studentId: r.studentId, status: r.status!, note: r.note })))
      .subscribe({
        next: (detail) => {
          this.apply(detail);
          this.notify('attendance.ended', false);
        },
        error: () => this.notify('common.error', true),
      });
  }

  onCameraScan(value: string): void {
    this.scanToken = value;
    this.scan();
  }

  scan(): void {
    const token = this.scanToken.trim();
    if (!token) return;
    this.checking.set(true);
    this.api.qrSessionCheckin(this.id(), token).subscribe({
      next: (result) => {
        this.scanToken = '';
        this.checking.set(false);
        // A refused scan (overdue payment, wrong group, expired pass) still comes
        // back as HTTP 200 — success feedback must follow isValid, not the status.
        if (result.isValid) {
          this.notifyRaw(`✓ ${this.i18n.name(result.studentName, result.studentNameAr)}`, false);
          this.markCheckedIn(result.studentId, 'Qr');
        } else {
          const name = this.i18n.name(result.studentName, result.studentNameAr);
          this.notifyRaw(`✗ ${result.reason ?? ''}${name ? ' — ' + name : ''}`, true);
        }
      },
      error: (response) => {
        this.scanToken = '';
        this.checking.set(false);
        this.notifyRaw(response.error?.reason ?? 'Check-in failed.', true);
      },
    });
  }

  checkExternalCode(): void {
    const code = this.externalCode.trim();
    if (!code) return;
    this.api.externalCodeCheckin(this.id(), code).subscribe({
      next: (result) => {
        this.externalCode = '';
        if (result.isValid) {
          this.notifyRaw(`✓ ${this.i18n.name(result.studentName, result.studentNameAr)}`, false);
          this.markCheckedIn(result.studentId, 'ExternalCode');
        } else {
          this.notifyRaw(`✗ ${result.reason ?? ''}`, true);
        }
      },
      error: (response) => {
        this.externalCode = '';
        this.notifyRaw(response.error?.reason ?? this.i18n.t('checkin.failed'), true);
      },
    });
  }

  /**
   * The server just recorded this student Present — patch their row in place
   * rather than reloading, so unsaved taps on other rows survive a run of scans.
   */
  private markCheckedIn(studentId: string | null, method: string): void {
    if (!this.rows().some((r) => r.studentId === studentId)) {
      this.reload(this.id());
      return;
    }
    this.rows.update((rows) =>
      rows.map((r): RosterRow => (r.studentId === studentId ? { ...r, status: 'Present', method } : r)),
    );
  }

  private reload(sessionId: string): void {
    this.api.session(sessionId).subscribe((detail) => this.apply(detail));
  }

  private apply(detail: SessionDetail): void {
    this.detail.set(detail);
    // Only the save response carries contacts (for newly absent students);
    // plain reloads keep whatever list is already showing.
    if (detail.whatsAppContacts !== undefined && detail.whatsAppContacts !== null)
      this.whatsAppContacts.set(detail.whatsAppContacts);
    this.rows.set(detail.roster.map((entry: SessionRosterEntry) => ({ ...entry })));
    this.busy.set(false);
  }

  private notify(key: string, error: boolean): void {
    this.notifyRaw(this.i18n.t(key), error);
  }

  private notifyRaw(text: string, error: boolean): void {
    this.message.set(text);
    this.isError.set(error);
    this.busy.set(false);
  }
}
