import {
  Component,
  ElementRef,
  OnDestroy,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  viewChild,
  ChangeDetectionStrategy
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { LessonsApi } from '../../core/api.services';
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, LessonResourceType, ResourceWatch, WatchRange } from '../../core/models';
import { environment } from '../../../environments/environment';
import { attachHls } from './hls-source';
import { PdfViewer } from './pdf-viewer';

/**
 * Protected media viewer. Defense-in-depth on top of the server-side rules:
 * - source URLs are short-lived grants fetched per view and refreshed before expiry;
 * - no download control, no picture-in-picture, context menu disabled;
 * - a moving watermark with the viewer's identity discourages screen recording.
 * Absolute prevention is impossible in a browser; the server never exposes a
 * permanent URL, so this layer only needs to deter casual capture.
 *
 * With [trackWatch] on (student portal), the player also records which intervals of a
 * video were actually played — seeking ahead is not "watching" — and reports them to the
 * server periodically, so completion means the student covered the whole video. The first
 * report (on metadata) returns the stored state and resumes from the last position.
 *
 * A saved live-lesson recording is a video like any other here, except that its grant is a
 * signed HLS manifest at the streaming provider instead of a file on our API — everything
 * above (watermark, renewal, watch tracking) works on it unchanged.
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
            [attr.src]="hls() ? null : url"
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
      } @else if (error(); as message) {
        <div class="alert alert-danger">{{ message }}</div>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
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
  /** Record and report which parts of a video the viewer actually plays (student portal). */
  readonly trackWatch = input(false);

  /** Emits the server-side watch state after each progress report. */
  readonly watchChange = output<ResourceWatch>();

  private readonly api = inject(LessonsApi);
  private readonly auth = inject(AuthService);
  private readonly sanitizer = inject(DomSanitizer);
  protected readonly i18n = inject(I18n);

  private readonly videoEl = viewChild<ElementRef<HTMLVideoElement>>('videoEl');

  protected readonly src = signal<string | null>(null);
  /** The current source is an HLS manifest (a provider-hosted recording), fed through attachHls. */
  protected readonly hls = signal(false);
  /** A refused grant (view limit spent, locked lesson) — shown in place of the player. */
  protected readonly error = signal<string | null>(null);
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
  // Where an HLS source should pick up after a grant renewal swapped its manifest URL.
  private hlsResumeAt = 0;
  private hlsResumePlaying = false;

  // --- Watch tracking state (one viewing session of one video) ---
  private static readonly REPORT_EVERY_MS = 20_000;
  private played: WatchRange[] = [];
  private segStart: number | null = null;
  private lastTime = 0;
  private duration = 0;
  private baselined = false;
  private resumed = false;
  private lastReportedTotal = -1;
  private lastReportedPos = -1;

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

    effect((onCleanup) => {
      const url = this.src();
      const el = this.videoEl()?.nativeElement;
      if (!url || !el || !this.hls()) return;

      let detach: (() => void) | undefined;
      let cancelled = false;
      const resumePlaying = this.hlsResumePlaying;
      void attachHls(el, url, { startAt: this.hlsResumeAt }).then((d) => {
        if (cancelled) {
          d();
          return;
        }
        detach = d;
        if (resumePlaying) void el.play();
      });
      onCleanup(() => {
        cancelled = true;
        detach?.();
      });
    });

    effect((onCleanup) => {
      const id = this.resourceId();
      const el = this.videoEl()?.nativeElement;
      if (!el || !this.trackWatch()) return;
      this.resetTracking();

      const onLoaded = () => this.onMetadata(el, id);
      const onTime = () => this.onTimeUpdate(el);
      const onBreak = () => this.closeSegment();
      const onEnded = () => {
        this.closeSegment();
        this.report(el, id);
      };
      el.addEventListener('loadedmetadata', onLoaded);
      el.addEventListener('timeupdate', onTime);
      el.addEventListener('pause', onBreak);
      el.addEventListener('seeking', onBreak);
      el.addEventListener('ended', onEnded);
      if (el.readyState >= HTMLMediaElement.HAVE_METADATA) onLoaded();

      const reportTimer = setInterval(() => {
        if (this.segStart !== null || this.played.length > 0) this.report(el, id);
      }, ProtectedPlayer.REPORT_EVERY_MS);

      onCleanup(() => {
        clearInterval(reportTimer);
        el.removeEventListener('loadedmetadata', onLoaded);
        el.removeEventListener('timeupdate', onTime);
        el.removeEventListener('pause', onBreak);
        el.removeEventListener('seeking', onBreak);
        el.removeEventListener('ended', onEnded);
        // Flush what was played before the element or resource goes away.
        this.closeSegment();
        this.report(el, id);
      });
    });
  }

  private acquire(resourceId: string): void {
    this.error.set(null);
    this.api.grantAccess(resourceId).subscribe({
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
      },
      next: (grant) => {
        const host = environment.apiUrl.replace(/\/api\/v1$/, '');

        // Preserve the playback position when a grant is renewed mid-viewing.
        const video = this.videoEl()?.nativeElement;
        const resumeAt = video?.currentTime ?? 0;
        const wasPlaying = video ? !video.paused : false;

        this.hls.set(grant.hls === true);
        if (grant.hls) {
          // An absolute, signed manifest URL at the streaming provider; the HLS effect
          // re-attaches it and resumes where the previous grant left off.
          this.hlsResumeAt = resumeAt;
          this.hlsResumePlaying = wasPlaying;
          this.src.set(grant.streamUrl);
        } else {
          // ngsw-bypass: video seeks with Range requests and documents load in an <iframe>;
          // both go straight to the network, never through the app's service worker.
          this.src.set(`${host}${grant.streamUrl}&ngsw-bypass=true`);
        }

        if (!grant.hls && video && resumeAt > 0) {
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
      },
    });
  }

  ngOnDestroy(): void {
    clearTimeout(this.refreshTimer);
    clearInterval(this.markTimer);
  }

  // --- Watch tracking ---

  private resetTracking(): void {
    this.played = [];
    this.segStart = null;
    this.lastTime = 0;
    this.duration = 0;
    this.baselined = false;
    this.resumed = false;
    this.lastReportedTotal = -1;
    this.lastReportedPos = -1;
  }

  /** First metadata: register the viewing (empty report) and resume from the stored position. */
  private onMetadata(el: HTMLVideoElement, id: string): void {
    if (Number.isFinite(el.duration) && el.duration > 0) this.duration = el.duration;
    if (this.baselined || !this.duration) return; // grant renewals reload metadata — once is enough
    this.baselined = true;
    this.api
      .reportWatch(id, { durationSeconds: this.duration, positionSeconds: el.currentTime, ranges: [] })
      .subscribe((watch) => {
        if (!watch) return;
        if (
          !this.resumed &&
          el.currentTime < 1 &&
          watch.lastPositionSeconds > 5 &&
          watch.lastPositionSeconds < this.duration - 10 &&
          !watch.completed
        ) {
          el.currentTime = watch.lastPositionSeconds;
        }
        this.resumed = true;
        this.watchChange.emit(watch);
      });
  }

  private onTimeUpdate(el: HTMLVideoElement): void {
    if (el.seeking) return;
    const t = el.currentTime;
    if (el.paused) {
      this.lastTime = t;
      return;
    }
    if (this.segStart === null) {
      this.segStart = t;
    } else if (t < this.lastTime - 0.5 || t - this.lastTime > 3) {
      // A jump the 'seeking' event missed: close the segment at the last steady time.
      this.pushSegment(this.segStart, this.lastTime);
      this.segStart = t;
    }
    this.lastTime = t;
  }

  private closeSegment(): void {
    if (this.segStart !== null) {
      this.pushSegment(this.segStart, this.lastTime);
      this.segStart = null;
    }
  }

  private pushSegment(start: number, end: number): void {
    if (end - start > 0.2) this.played.push({ start, end });
  }

  /** This session's played intervals, merged, including the still-open segment. */
  private sessionRanges(): WatchRange[] {
    const open: WatchRange[] =
      this.segStart !== null && this.lastTime - this.segStart > 0.2
        ? [{ start: this.segStart, end: this.lastTime }]
        : [];
    const sorted = [...this.played, ...open].sort((a, b) => a.start - b.start);
    const merged: WatchRange[] = [];
    for (const range of sorted) {
      const last = merged[merged.length - 1];
      if (last && range.start <= last.end + 0.5) {
        if (range.end > last.end) last.end = range.end;
      } else {
        merged.push({ ...range });
      }
    }
    return merged;
  }

  private report(el: HTMLVideoElement, id: string): void {
    if (!this.duration) return;
    // Keep the closed list compact so long sessions never grow the payload unbounded.
    const open = this.segStart;
    this.closeSegment();
    this.played = this.sessionRanges();
    if (open !== null) this.segStart = this.lastTime;
    if (this.played.length === 0) return;

    // Nothing new since the last report (e.g. paused with the tab open): stay quiet.
    const total = this.played.reduce((sum, r) => sum + (r.end - r.start), 0);
    if (Math.abs(total - this.lastReportedTotal) < 0.5 && Math.abs(el.currentTime - this.lastReportedPos) < 1)
      return;
    this.lastReportedTotal = total;
    this.lastReportedPos = el.currentTime;

    this.api
      .reportWatch(id, {
        durationSeconds: this.duration,
        positionSeconds: el.currentTime,
        ranges: this.played,
      })
      .subscribe((watch) => {
        if (watch) this.watchChange.emit(watch);
      });
  }
}
