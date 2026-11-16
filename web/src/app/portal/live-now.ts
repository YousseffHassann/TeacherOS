import { Component, OnDestroy, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TPipe } from '../core/i18n';
import { LiveApi } from '../core/live.api';
import { LiveNow } from '../core/live.models';

/**
 * "Live now" strip for the student's home and lessons pages: one card per lesson of theirs
 * that is being broadcast at this moment, leading straight into it. Renders nothing when
 * nothing is live; checks again every minute so a lesson that starts while the page is open
 * still shows up.
 */
@Component({
  selector: 'app-live-now',
  imports: [RouterLink, TPipe],
  template: `
    @for (live of sessions(); track live.sessionId) {
      <a class="card live" [routerLink]="['/portal/lessons', live.lessonId]">
        <span class="dot" aria-hidden="true"></span>
        <span class="text">
          <strong>{{ 'live.studentNow' | t }} — {{ live.lessonTitle }}</strong>
          <span class="muted small">{{ live.courseTitle }}</span>
        </span>
        <span class="btn">{{ 'live.studentJoin' | t }}</span>
      </a>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .live {
      display: flex; align-items: center; gap: 0.8rem; color: inherit; margin-bottom: 1rem;
      border-color: var(--danger, #c33);
    }
    .live:hover { background: var(--raised); }
    .text { display: grid; gap: 0.1rem; flex: 1; min-width: 0; }
    .small { font-size: 0.82rem; }
    .dot {
      width: 0.75rem; height: 0.75rem; border-radius: 50%; background: var(--danger, #c33); flex-shrink: 0;
      animation: live-pulse 1.4s ease-in-out infinite;
    }
    @keyframes live-pulse { 50% { opacity: 0.35; } }
    @media (prefers-reduced-motion: reduce) { .dot { animation: none; } }
  `,
})
export class LiveNowStrip implements OnDestroy {
  private static readonly REFRESH_MS = 60_000;

  private readonly api = inject(LiveApi);
  protected readonly sessions = signal<LiveNow[]>([]);
  private readonly timer: ReturnType<typeof setInterval>;

  constructor() {
    this.load();
    this.timer = setInterval(() => {
      if (document.visibilityState === 'visible') this.load();
    }, LiveNowStrip.REFRESH_MS);
  }

  ngOnDestroy(): void {
    clearInterval(this.timer);
  }

  private load(): void {
    // Purely additive to the page: if the check fails, the page simply shows no strip.
    this.api.mine().subscribe({ next: (list) => this.sessions.set(list), error: () => {} });
  }
}
