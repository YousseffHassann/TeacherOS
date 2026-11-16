import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnDestroy, effect, inject, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import { LiveApi } from '../../core/live.api';
import { LiveIngest, LiveProvider, LiveSession } from '../../core/live.models';
import { ApiProblem } from '../../core/models';
import { LivePlayer } from './live-player';

/**
 * The teacher's side of a live lesson, on the lesson page: go live (with a YouTube link, or
 * through the protected stream when the center has it), watch the session while it runs, end
 * it, and see what became of the recording. The page is polled rather than pushed — a count
 * of who is watching and "is my broadcast arriving" are fine a few seconds late.
 */
@Component({
  selector: 'app-live-panel',
  imports: [DatePipe, FormsModule, TPipe, LivePlayer],
  template: `
    <div class="card section">
      <h3>
        {{ 'live.title' | t }}
        @if (session()?.status === 'Live') {
          <span class="badge live-badge">● {{ 'live.nowBadge' | t }}</span>
        }
      </h3>

      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      @if (session(); as s) {
        @if (s.status === 'Live') {
          <p class="muted">
            {{ 'live.startedAt' | t }} {{ s.startedAtUtc | date: 'shortTime' }}
            · 👁 {{ s.viewerCount ?? 0 }} {{ 'live.watchingNow' | t }}
          </p>

          @if (s.provider === 'Cloudflare') {
            <div class="ingest">
              <strong>{{ 'live.ingestTitle' | t }}</strong>
              <p class="muted hint">{{ 'live.ingestHint' | t }}</p>
              @if (ingest(); as i) {
                <label class="field">
                  <span>{{ 'live.server' | t }}</span>
                  <span class="copy-row">
                    <input dir="ltr" readonly [value]="i.serverUrl" />
                    <button class="btn btn-outline btn-small" type="button" (click)="copy(i.serverUrl, 'server')">
                      {{ (copied() === 'server' ? 'live.copied' : 'live.copy') | t }}
                    </button>
                  </span>
                </label>
                <label class="field">
                  <span>{{ 'live.streamKey' | t }}</span>
                  <span class="copy-row">
                    <input dir="ltr" readonly [type]="showKey() ? 'text' : 'password'" [value]="i.streamKey" />
                    <button class="btn btn-outline btn-small" type="button" (click)="showKey.set(!showKey())">
                      {{ (showKey() ? 'live.hide' : 'live.show') | t }}
                    </button>
                    <button class="btn btn-outline btn-small" type="button" (click)="copy(i.streamKey, 'key')">
                      {{ (copied() === 'key' ? 'live.copied' : 'live.copy') | t }}
                    </button>
                  </span>
                </label>
                <p class="muted hint">{{ 'live.keyWarning' | t }}</p>
              }
              @if (s.onAir === true) {
                <p class="on-air">✓ {{ 'live.onAir' | t }}</p>
              } @else if (s.onAir === false) {
                <p class="muted">⏳ {{ 'live.offAir' | t }}</p>
              }
            </div>
          }

          <div class="actions">
            <button class="btn btn-outline" type="button" (click)="preview.set(!preview())">
              {{ (preview() ? 'live.hidePreview' : 'live.preview') | t }}
            </button>
            <button class="btn danger-btn" type="button" [disabled]="busy()" (click)="end(s)">
              {{ 'live.end' | t }}
            </button>
          </div>
          @if (preview()) {
            <div class="preview"><app-live-player [sessionId]="s.id" /></div>
          }
        } @else {
          <p class="outcome" [class.muted]="s.recordingStatus !== 'Saved'">
            @switch (s.recordingStatus) {
              @case ('Saved') { ✓ {{ 'live.recordingSaved' | t }} }
              @case ('Pending') { ⏳ {{ 'live.recordingPending' | t }} }
              @default { {{ 'live.recordingUnavailable' | t }} }
            }
            @if (s.viewerCount) {
              · {{ s.attendedCount ?? 0 }}/{{ s.viewerCount }} {{ 'live.attended' | t }}
            }
          </p>
        }
      }

      @if (loaded() && session()?.status !== 'Live') {
        @if (!published()) {
          <p class="muted hint">{{ 'live.publishFirst' | t }}</p>
        } @else {
          <p class="muted hint">{{ 'live.hint' | t }}</p>
          @if (protectedAvailable()) {
            <div class="providers">
              <label class="provider" [class.chosen]="provider() === 'Cloudflare'">
                <input type="radio" name="live-provider" [checked]="provider() === 'Cloudflare'" (change)="provider.set('Cloudflare')" />
                <span>
                  <strong>{{ 'live.providerProtected' | t }}</strong>
                  <span class="muted hint">{{ 'live.providerProtectedHint' | t }}</span>
                </span>
              </label>
              <label class="provider" [class.chosen]="provider() === 'YouTube'">
                <input type="radio" name="live-provider" [checked]="provider() === 'YouTube'" (change)="provider.set('YouTube')" />
                <span>
                  <strong>{{ 'live.providerYouTube' | t }}</strong>
                  <span class="muted hint">{{ 'live.providerYouTubeHint' | t }}</span>
                </span>
              </label>
            </div>
          } @else {
            <p class="muted hint">{{ 'live.providerYouTubeHint' | t }}</p>
          }
          <div class="start-row">
            @if (provider() === 'YouTube') {
              <input class="url-input" dir="ltr" [placeholder]="'live.youtubeUrl' | t" [(ngModel)]="youTubeUrl" />
            }
            <button class="btn" type="button"
                    [disabled]="busy() || (provider() === 'YouTube' && !youTubeUrl.trim())" (click)="start()">
              🔴 {{ (busy() ? 'live.starting' : 'live.goLive') | t }}
            </button>
          </div>
        }
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .section { margin-bottom: 1rem; }
    .hint { font-size: 0.85rem; }
    .live-badge { background: var(--danger, #c33); color: #fff; margin-inline-start: 0.4rem; }
    .ingest { border: 1px solid var(--line); border-radius: 8px; padding: 0.8rem; margin: 0.6rem 0; display: grid; gap: 0.5rem; }
    .ingest p { margin: 0; }
    .field { display: grid; gap: 0.2rem; font-size: 0.85rem; }
    .copy-row { display: flex; gap: 0.4rem; }
    .copy-row input { flex: 1; min-width: 0; border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; }
    .on-air { color: var(--ok, #1a7f37); font-weight: 600; }
    .actions { display: flex; gap: 0.5rem; flex-wrap: wrap; margin-top: 0.6rem; }
    .danger-btn { background: var(--danger, #c33); border-color: var(--danger, #c33); color: #fff; }
    .preview { margin-top: 0.8rem; }
    .outcome { margin: 0.4rem 0 0.8rem; }
    .providers { display: grid; gap: 0.5rem; margin: 0.6rem 0; }
    .provider {
      display: flex; gap: 0.6rem; align-items: flex-start; border: 1px solid var(--line);
      border-radius: 8px; padding: 0.6rem 0.8rem; cursor: pointer;
    }
    .provider.chosen { border-color: var(--brand); background: var(--brand-soft); }
    .provider span { display: grid; gap: 0.15rem; }
    .start-row { display: flex; gap: 0.5rem; flex-wrap: wrap; margin-top: 0.6rem; }
    .url-input { flex: 1; min-width: 200px; border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.7rem; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
  `,
})
export class LivePanel implements OnDestroy {
  readonly lessonId = input.required<string>();
  /** Students can only join a published lesson, so a draft cannot go live. */
  readonly published = input(false);

  /** The lesson's materials changed: a recording was just saved to them. */
  readonly materialsChanged = output<void>();

  private static readonly POLL_MS = 10_000;

  private readonly api = inject(LiveApi);
  private readonly i18n = inject(I18n);
  private readonly dialog = inject(DialogService);

  protected readonly session = signal<LiveSession | null>(null);
  protected readonly loaded = signal(false);
  protected readonly protectedAvailable = signal(false);
  protected readonly provider = signal<LiveProvider>('YouTube');
  protected readonly ingest = signal<LiveIngest | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly preview = signal(false);
  protected readonly showKey = signal(false);
  protected readonly copied = signal<'server' | 'key' | null>(null);
  protected youTubeUrl = '';

  private pollTimer?: ReturnType<typeof setTimeout>;
  private destroyed = false;

  constructor() {
    this.api.options().subscribe((options) => {
      this.protectedAvailable.set(options.protectedAvailable);
      // A center that has the protected stream most likely wants it.
      if (options.protectedAvailable) this.provider.set('Cloudflare');
    });
    effect(() => this.refresh(this.lessonId()));
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    clearTimeout(this.pollTimer);
  }

  start(): void {
    const provider = this.provider();
    this.run(this.api.start(this.lessonId(), provider, provider === 'YouTube' ? this.youTubeUrl.trim() : null), () => {
      this.youTubeUrl = '';
    });
  }

  async end(session: LiveSession): Promise<void> {
    const confirmed = await this.dialog.confirm({
      message: this.i18n.t('live.endConfirm'),
      confirmText: this.i18n.t('live.end'),
      danger: true,
    });
    if (confirmed) this.run(this.api.end(session.id));
  }

  copy(text: string, what: 'server' | 'key'): void {
    void navigator.clipboard?.writeText(text).then(() => {
      this.copied.set(what);
      setTimeout(() => this.copied.set(null), 2000);
    });
  }

  private run(request: Observable<LiveSession>, onSuccess?: () => void): void {
    this.busy.set(true);
    this.error.set(null);
    request.subscribe({
      next: (session) => {
        this.busy.set(false);
        onSuccess?.();
        this.apply(session);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
        this.busy.set(false);
      },
    });
  }

  private refresh(lessonId: string): void {
    clearTimeout(this.pollTimer);
    this.api.forLesson(lessonId).subscribe({
      next: (session) => {
        this.loaded.set(true);
        this.apply(session);
      },
      error: () => this.loaded.set(true),
    });
  }

  /** Takes in the session's latest state and decides whether it is worth asking again. */
  private apply(session: LiveSession | null): void {
    if (this.destroyed) return;
    const before = this.session();
    this.session.set(session);

    // The recording reached the materials — at the end (YouTube) or once the provider had it.
    if (session?.recordingStatus === 'Saved' && before?.id === session.id && before.recordingStatus !== 'Saved')
      this.materialsChanged.emit();

    if (session?.status === 'Live') {
      if (session.provider === 'Cloudflare' && !this.ingest())
        this.api.ingest(session.id).subscribe({ next: (i) => this.ingest.set(i), error: () => {} });
    } else {
      this.ingest.set(null);
      this.preview.set(false);
      this.showKey.set(false);
    }

    clearTimeout(this.pollTimer);
    if (session?.status === 'Live' || session?.recordingStatus === 'Pending')
      this.pollTimer = setTimeout(() => this.refresh(this.lessonId()), LivePanel.POLL_MS);
  }
}
