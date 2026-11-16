import { HttpErrorResponse } from '@angular/common/http';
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
import { AuthService } from '../../core/auth.service';
import { I18n, TPipe } from '../../core/i18n';
import { LiveApi } from '../../core/live.api';
import { LivePlayback } from '../../core/live.models';
import { ApiProblem } from '../../core/models';
import { attachHls } from './hls-source';
import { LinkEmbed } from './link-embed';

/**
 * Plays a running live session. Joining is the only door to the stream: the server checks the
 * lesson's access rules (and fees) and answers with either the YouTube link to embed or a
 * signed manifest URL for the protected stream.
 *
 * With [track] on (student portal) the player tells the server every 30 seconds that the
 * student is still here — while the tab is visible and, for the protected stream, the video
 * is actually playing. Attendance is earned from that, and the same answer is how the player
 * learns that the teacher ended the session.
 *
 * A protected broadcast may not have begun yet (the teacher goes live in the app first, then
 * starts their streaming software), so a stream that fails to load is retried quietly.
 */
@Component({
  selector: 'app-live-player',
  imports: [TPipe, LinkEmbed],
  template: `
    <div class="live-wrap" (contextmenu)="$event.preventDefault()">
      @if (playback(); as p) {
        @if (p.provider === 'YouTube') {
          <app-link-embed [url]="p.url" />
        } @else {
          <video
            #videoEl
            controls
            autoplay
            playsinline
            controlsList="nodownload noremoteplayback"
            disablePictureInPicture
          ></video>
          <div class="watermark" [style.top.%]="markY()" [style.inset-inline-start.%]="markX()">
            {{ watermark() }}
          </div>
          @if (waiting()) {
            <div class="waiting">{{ 'live.waiting' | t }}</div>
          }
        }
        @if (track()) {
          <p class="muted note">{{ 'live.keepOpen' | t }}</p>
        }
      } @else if (error(); as message) {
        <div class="alert alert-danger">{{ message }}</div>
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .live-wrap { position: relative; }
    video { display: block; width: 100%; aspect-ratio: 16 / 9; border-radius: 8px; background: #000; }
    .watermark {
      position: absolute; pointer-events: none; color: rgba(255, 255, 255, 0.45);
      text-shadow: 0 0 4px rgba(0, 0, 0, 0.5); font-size: 0.85rem;
      transition: top 2s linear, inset-inline-start 2s linear; user-select: none; z-index: 2;
    }
    .waiting {
      position: absolute; inset: 0 0 auto 0; aspect-ratio: 16 / 9; display: grid; place-items: center;
      color: #fff; text-align: center; padding: 1rem; pointer-events: none; z-index: 1;
    }
    .note { font-size: 0.78rem; margin-top: 0.4rem; }
  `,
})
export class LivePlayer implements OnDestroy {
  readonly sessionId = input.required<string>();
  /** Count the viewer's presence (student portal). Staff previews leave it off. */
  readonly track = input(false);

  /** The server said the session is over. */
  readonly ended = output<void>();

  private static readonly HEARTBEAT_MS = 30_000;
  private static readonly RETRY_MS = 6_000;

  private readonly api = inject(LiveApi);
  private readonly auth = inject(AuthService);
  private readonly i18n = inject(I18n);

  private readonly videoEl = viewChild<ElementRef<HTMLVideoElement>>('videoEl');

  protected readonly playback = signal<LivePlayback | null>(null);
  protected readonly error = signal<string | null>(null);
  /** The protected stream is not on air (yet, or for the moment). */
  protected readonly waiting = signal(false);
  protected readonly markX = signal(5);
  protected readonly markY = signal(8);
  protected readonly watermark = computed(
    () => `${this.auth.user()?.email ?? ''} · ${new Date().toLocaleDateString()}`,
  );

  private renewTimer?: ReturnType<typeof setTimeout>;
  private retryTimer?: ReturnType<typeof setTimeout>;
  private readonly markTimer: ReturnType<typeof setInterval>;
  private over = false;

  constructor() {
    effect(() => this.join(this.sessionId()));

    // Drift the watermark so it cannot be statically cropped out.
    this.markTimer = setInterval(() => {
      this.markX.set(5 + Math.random() * 70);
      this.markY.set(8 + Math.random() * 75);
    }, 6000);

    // Feed the protected stream into the <video>; a new manifest URL re-attaches it.
    effect((onCleanup) => {
      const p = this.playback();
      const el = this.videoEl()?.nativeElement;
      if (!p || p.provider === 'YouTube' || !el) return;

      let detach: (() => void) | undefined;
      let cancelled = false;
      const onPlaying = () => this.waiting.set(false);
      el.addEventListener('playing', onPlaying);
      void attachHls(el, p.url, { live: true, onFatal: () => this.retry() }).then((d) => {
        if (cancelled) d();
        else detach = d;
      });
      onCleanup(() => {
        cancelled = true;
        el.removeEventListener('playing', onPlaying);
        detach?.();
      });
    });

    effect((onCleanup) => {
      const id = this.sessionId();
      if (!this.track()) return;
      const timer = setInterval(() => this.beat(id), LivePlayer.HEARTBEAT_MS);
      onCleanup(() => clearInterval(timer));
    });
  }

  ngOnDestroy(): void {
    this.over = true;
    clearTimeout(this.renewTimer);
    clearTimeout(this.retryTimer);
    clearInterval(this.markTimer);
  }

  private join(sessionId: string): void {
    clearTimeout(this.renewTimer);
    clearTimeout(this.retryTimer);
    this.api.join(sessionId).subscribe({
      next: (p) => {
        if (this.over) return;
        this.error.set(null);
        this.playback.set(p);
        // A signed manifest URL expires; join again a little before it does.
        if (p.expiresInSeconds > 0)
          this.renewTimer = setTimeout(
            () => this.join(sessionId),
            Math.max(60, p.expiresInSeconds - 120) * 1000,
          );
      },
      error: (response: HttpErrorResponse) => {
        if (this.over) return;
        const problem = response.error as ApiProblem | null;
        this.playback.set(null);
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
        // 409 = the session ended between the page loading and the player joining.
        if (response.status === 409) this.finish();
      },
    });
  }

  /** The stream could not be loaded: most often the broadcast has not begun. Try again shortly. */
  private retry(): void {
    if (this.over) return;
    this.waiting.set(true);
    clearTimeout(this.retryTimer);
    this.retryTimer = setTimeout(() => this.join(this.sessionId()), LivePlayer.RETRY_MS);
  }

  private beat(sessionId: string): void {
    if (this.over || !this.playback() || document.visibilityState !== 'visible') return;
    // For the stream we play ourselves, "here" means actually playing it.
    const video = this.videoEl()?.nativeElement;
    if (video && video.paused) return;

    this.api.heartbeat(sessionId).subscribe({
      next: (beat) => {
        if (beat.status === 'Ended') this.finish();
      },
      error: () => {}, // a missed beat costs at most its own interval
    });
  }

  private finish(): void {
    if (this.over) return;
    this.over = true;
    clearTimeout(this.renewTimer);
    clearTimeout(this.retryTimer);
    this.ended.emit();
  }
}
