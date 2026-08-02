import { Component, ElementRef, OnDestroy, inject, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import jsQR from 'jsqr';
import { AttendanceApi } from '../../core/api.services';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';
import { AttendanceSession, QrCheckinResult, QrSessionCheckinResult } from '../../core/models';

/** Native detector where the browser has one (Chrome/Android); jsQR elsewhere (iOS). */
interface BarcodeDetectorLike {
  detect(source: HTMLVideoElement): Promise<{ rawValue: string }[]>;
}

/**
 * QR scan station. Two modes:
 * - session mode: scans mark the student Present in the selected attendance session;
 * - identity mode: scans only resolve/verify the student.
 * Input paths: phone/tablet camera (in-page viewfinder) or a USB scanner
 * typing into the text field.
 */
@Component({
  selector: 'app-qr-checkin',
  imports: [FormsModule, DatePipe, TPipe, GradeLevelPipe],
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
        @if (!sessionId) {
          <div class="alert alert-warn identity-note">{{ 'checkin.identityOnlyNote' | t }}</div>
        }
      </div>

      <button type="button" class="btn camera-btn" [class.btn-outline]="scanning()" (click)="toggleCamera()">
        {{ (scanning() ? 'checkin.stopCamera' : 'checkin.startCamera') | t }} 📷
      </button>
      @if (cameraError()) {
        <div class="alert alert-danger">{{ cameraError() }}</div>
      }
      @if (scanning()) {
        <div class="viewfinder">
          <video #cam playsinline muted></video>
          <div class="frame" aria-hidden="true"></div>
        </div>
      }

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
  styles: `
    .checkin-card { max-width: 560px; }
    .mode-row { margin: 0.8rem 0 0.4rem; }
    .mode-row select { width: 100%; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .identity-note { margin-top: 0.5rem; font-size: 0.85rem; }
    .camera-btn { margin: 0.5rem 0; }
    .viewfinder { position: relative; margin: 0.4rem 0 0.8rem; border-radius: 12px; overflow: hidden; background: #000; }
    .viewfinder video { display: block; width: 100%; max-height: 340px; object-fit: cover; }
    .viewfinder .frame {
      position: absolute; inset: 12% 18%;
      border: 2px solid rgba(255, 255, 255, 0.85); border-radius: 12px;
      box-shadow: 0 0 0 999px rgba(0, 0, 0, 0.25);
      pointer-events: none;
    }
    .row { display: flex; gap: 0.6rem; margin: 0.6rem 0 0.9rem; }
    .row input { flex: 1; border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.75rem; font-size: 0.95rem; }
    .divider { display: flex; align-items: center; gap: 0.7rem; color: var(--ink-soft); font-size: 0.85rem; }
    .divider::before, .divider::after { content: ''; height: 1px; background: var(--line); flex: 1; }
    .external-code-row { margin-bottom: 0.9rem; }
    .result { margin-top: 0.5rem; }
  `,
})
export class QrCheckinPage implements OnDestroy {
  private readonly api = inject(AttendanceApi);
  protected readonly i18n = inject(I18n);

  private readonly videoEl = viewChild<ElementRef<HTMLVideoElement>>('cam');

  protected token = '';
  protected externalCode = '';
  protected sessionId = '';
  protected readonly busy = signal(false);
  protected readonly scanning = signal(false);
  protected readonly cameraError = signal<string | null>(null);
  protected readonly sessions = signal<AttendanceSession[]>([]);
  protected readonly result = signal<
    (QrCheckinResult & { marked?: boolean }) | (QrSessionCheckinResult & { gradeLevel?: string | null }) | null
  >(null);

  private stream: MediaStream | null = null;
  private scanTimer: ReturnType<typeof setInterval> | null = null;
  private detector: BarcodeDetectorLike | null = null;
  private canvas = document.createElement('canvas');
  private lastValue = '';
  private lastValueAt = 0;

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

  async toggleCamera(): Promise<void> {
    if (this.scanning()) {
      this.stopCamera();
      return;
    }
    this.cameraError.set(null);
    try {
      this.stream = await navigator.mediaDevices.getUserMedia({
        video: { facingMode: 'environment', width: { ideal: 1280 } },
        audio: false,
      });
    } catch {
      this.cameraError.set(this.i18n.t('checkin.cameraDenied'));
      return;
    }

    const Detector = (window as unknown as { BarcodeDetector?: new (o: object) => BarcodeDetectorLike })
      .BarcodeDetector;
    this.detector = Detector ? new Detector({ formats: ['qr_code'] }) : null;

    this.scanning.set(true);
    // The <video> renders on the next tick once scanning() flips.
    setTimeout(() => {
      const video = this.videoEl()?.nativeElement;
      if (!video || !this.stream) return;
      video.srcObject = this.stream;
      void video.play();
      this.scanTimer = setInterval(() => void this.decodeFrame(), 300);
    });
  }

  private stopCamera(): void {
    if (this.scanTimer) clearInterval(this.scanTimer);
    this.scanTimer = null;
    this.stream?.getTracks().forEach((track) => track.stop());
    this.stream = null;
    this.scanning.set(false);
  }

  private async decodeFrame(): Promise<void> {
    const video = this.videoEl()?.nativeElement;
    if (!video || video.readyState < HTMLMediaElement.HAVE_CURRENT_DATA || this.busy()) return;

    let value: string | null = null;
    if (this.detector) {
      try {
        const codes = await this.detector.detect(video);
        value = codes[0]?.rawValue ?? null;
      } catch {
        this.detector = null;
      }
    }
    // jsQR whenever the native detector is absent OR came up empty — on some
    // desktops BarcodeDetector constructs fine but never actually decodes.
    if (value === null) {
      const w = (this.canvas.width = video.videoWidth);
      const h = (this.canvas.height = video.videoHeight);
      if (!w || !h) return;
      const ctx = this.canvas.getContext('2d', { willReadFrequently: true })!;
      ctx.drawImage(video, 0, 0, w, h);
      value = jsQR(ctx.getImageData(0, 0, w, h).data, w, h)?.data ?? null;
    }
    if (!value) return;

    // Same badge held up to the camera fires many frames — act once per 5s per code.
    const now = Date.now();
    if (value === this.lastValue && now - this.lastValueAt < 5000) return;
    this.lastValue = value;
    this.lastValueAt = now;

    this.beep();
    this.token = value;
    this.check();
  }

  /** Short confirmation blip so the teacher doesn't need to look at the screen. */
  private beep(): void {
    try {
      const audio = new AudioContext();
      const osc = audio.createOscillator();
      const gain = audio.createGain();
      osc.frequency.value = 880;
      gain.gain.setValueAtTime(0.15, audio.currentTime);
      gain.gain.exponentialRampToValueAtTime(0.001, audio.currentTime + 0.18);
      osc.connect(gain).connect(audio.destination);
      osc.start();
      osc.stop(audio.currentTime + 0.2);
      osc.onended = () => void audio.close();
      navigator.vibrate?.(80);
    } catch {
      /* audio is best-effort */
    }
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

  ngOnDestroy(): void {
    this.stopCamera();
  }
}
