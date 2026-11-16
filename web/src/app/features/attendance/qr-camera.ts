import { Component, ElementRef, OnDestroy, inject, input, output, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import jsQR from 'jsqr';
import { I18n, TPipe } from '../../core/i18n';

/** Native detector where the browser has one (Chrome/Android); jsQR elsewhere (iOS). */
interface BarcodeDetectorLike {
  detect(source: HTMLVideoElement): Promise<{ rawValue: string }[]>;
}

/**
 * In-page camera QR reader (start/stop button + viewfinder) shared by the
 * check-in station and the session attendance grid. Emits each decoded value
 * once; the same code held in frame is ignored for 5s. Set `paused` while the
 * host is still handling the previous scan.
 */
@Component({
  selector: 'app-qr-camera',
  imports: [TPipe],
  template: `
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
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; }
    .camera-btn { margin: 0.5rem 0; }
    .viewfinder { position: relative; margin: 0.4rem 0 0.8rem; border-radius: 12px; overflow: hidden; background: #000; }
    .viewfinder video { display: block; width: 100%; max-height: 340px; object-fit: cover; }
    .viewfinder .frame {
      position: absolute; inset: 12% 18%;
      border: 2px solid rgba(255, 255, 255, 0.85); border-radius: 12px;
      box-shadow: 0 0 0 999px rgba(0, 0, 0, 0.25);
      pointer-events: none;
    }
  `,
})
export class QrCameraScanner implements OnDestroy {
  private readonly i18n = inject(I18n);

  readonly paused = input(false);
  readonly scanned = output<string>();

  private readonly videoEl = viewChild<ElementRef<HTMLVideoElement>>('cam');

  protected readonly scanning = signal(false);
  protected readonly cameraError = signal<string | null>(null);

  private stream: MediaStream | null = null;
  private scanTimer: ReturnType<typeof setInterval> | null = null;
  private detector: BarcodeDetectorLike | null = null;
  private canvas = document.createElement('canvas');
  private lastValue = '';
  private lastValueAt = 0;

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
    if (!video || video.readyState < HTMLMediaElement.HAVE_CURRENT_DATA || this.paused()) return;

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
    this.scanned.emit(value);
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

  ngOnDestroy(): void {
    this.stopCamera();
  }
}
