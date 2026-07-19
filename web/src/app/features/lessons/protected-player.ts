import {
  Component,
  ElementRef,
  OnDestroy,
  computed,
  effect,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { LessonsApi } from '../../core/api.services';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';
import { LessonResourceType } from '../../core/models';
import { environment } from '../../../environments/environment';
import { PdfViewer } from './pdf-viewer';

/**
 * Protected media viewer. Defense-in-depth on top of the server-side rules:
 * - source URLs are short-lived grants fetched per view and refreshed before expiry;
 * - no download control, no picture-in-picture, context menu disabled;
 * - a moving watermark with the viewer's identity discourages screen recording.
 * Absolute prevention is impossible in a browser; the server never exposes a
 * permanent URL, so this layer only needs to deter casual capture.
 */
@Component({
  selector: 'app-protected-player',
  imports: [TPipe, PdfViewer],
  template: `
    <div class="player-wrap" (contextmenu)="$event.preventDefault()">
      @if (src(); as url) {
        @if (resourceType() === 'Video') {
          <video
            #videoEl
            [src]="url"
            controls
            controlsList="nodownload noremoteplayback"
            disablePictureInPicture
            preload="metadata"
          ></video>
          <div class="watermark" [style.top.%]="markY()" [style.inset-inline-start.%]="markX()">
            {{ watermark() }}
          </div>
        } @else if (resourceType() === 'Image') {
          <img [src]="url" [alt]="fileName()" draggable="false" />
          <div class="watermark" [style.top.%]="markY()" [style.inset-inline-start.%]="markX()">
            {{ watermark() }}
          </div>
        } @else if (resourceType() === 'Pdf' || pdfPreview()) {
          <!-- Native PDFs and Office documents rendered to PDF server-side. pdf.js instead
               of the browser viewer: no download/print toolbar. -->
          <app-pdf-viewer [src]="url" />
          <div class="watermark dark" [style.top.%]="markY()" [style.inset-inline-start.%]="markX()">
            {{ watermark() }}
          </div>
        } @else {
          <iframe [src]="safeSrc()" title="document"></iframe>
        }
        <p class="muted note">{{ 'lessons.protectedNote' | t }}</p>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  styles: `
    .player-wrap { position: relative; }
    video, img, iframe { width: 100%; max-height: 480px; border-radius: 8px; background: #000; border: 0; }
    iframe { height: 480px; background: #fff; border: 1px solid var(--line); }
    img { object-fit: contain; background: var(--raised); }
    .watermark {
      position: absolute;
      pointer-events: none;
      color: rgba(255, 255, 255, 0.45);
      text-shadow: 0 0 4px rgba(0, 0, 0, 0.5);
      font-size: 0.85rem;
      transition: top 2s linear, inset-inline-start 2s linear;
      user-select: none;
      z-index: 2;
    }
    .watermark.dark { color: rgba(20, 20, 40, 0.35); text-shadow: none; }
    .note { font-size: 0.78rem; margin-top: 0.4rem; }
  `,
})
export class ProtectedPlayer implements OnDestroy {
  readonly resourceId = input.required<string>();
  readonly resourceType = input.required<LessonResourceType>();
  /** Office document served as a server-rendered PDF — show it in the pdf.js viewer. */
  readonly pdfPreview = input(false);
  readonly fileName = input<string>('');

  private readonly api = inject(LessonsApi);
  private readonly auth = inject(AuthService);
  private readonly sanitizer = inject(DomSanitizer);
  protected readonly i18n = inject(I18n);

  private readonly videoEl = viewChild<ElementRef<HTMLVideoElement>>('videoEl');

  protected readonly src = signal<string | null>(null);
  protected readonly safeSrc = computed<SafeResourceUrl | null>(() => {
    const url = this.src();
    // The URL is built from our own API host + a server-issued path; safe to trust.
    return url ? this.sanitizer.bypassSecurityTrustResourceUrl(url) : null;
  });
  protected readonly markX = signal(5);
  protected readonly markY = signal(8);

  protected readonly watermark = computed(
    () => `${this.auth.user()?.email ?? ''} · ${new Date().toLocaleDateString()}`,
  );

  private refreshTimer?: ReturnType<typeof setTimeout>;
  private markTimer?: ReturnType<typeof setInterval>;

  constructor() {
    effect(() => {
      const id = this.resourceId();
      this.acquire(id);
    });

    // Drift the watermark so it cannot be statically cropped out.
    this.markTimer = setInterval(() => {
      this.markX.set(5 + Math.random() * 70);
      this.markY.set(8 + Math.random() * 75);
    }, 6000);
  }

  private acquire(resourceId: string): void {
    this.api.grantAccess(resourceId).subscribe((grant) => {
      const host = environment.apiUrl.replace(/\/api\/v1$/, '');

      // Preserve the playback position when a grant is renewed mid-viewing.
      const video = this.videoEl()?.nativeElement;
      const resumeAt = video?.currentTime ?? 0;
      const wasPlaying = video ? !video.paused : false;

      this.src.set(`${host}${grant.streamUrl}`);

      if (video && resumeAt > 0) {
        setTimeout(() => {
          const el = this.videoEl()?.nativeElement;
          if (el) {
            el.currentTime = resumeAt;
            if (wasPlaying) void el.play();
          }
        });
      }

      // Renew shortly before expiry so playback never stalls.
      clearTimeout(this.refreshTimer);
      this.refreshTimer = setTimeout(
        () => this.acquire(resourceId),
        Math.max(30, grant.expiresInSeconds - 60) * 1000,
      );
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.refreshTimer);
    clearInterval(this.markTimer);
  }
}
