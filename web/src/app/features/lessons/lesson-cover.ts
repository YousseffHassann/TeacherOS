import { Component, computed, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { absoluteApiUrl } from '../../core/api-host';
import { hashHue, monogram } from '../../core/brand-accent';

/**
 * A lesson's cover: the uploaded poster when there is one, otherwise a generated cover so no
 * card is ever a bare rectangle. The generated cover is a gradient from the center's accent
 * colour to a hue hashed from the lesson id (stable across reloads, different per lesson), with
 * the title's monogram — students recognise "their" lessons by shape and colour long before
 * they read the title. `locked` blurs and greys the image and adds a lock: the teaser for
 * what comes next. Content projected inside lands on top (ribbons, progress bars).
 */
@Component({
  selector: 'app-lesson-cover',
  template: `
    <div
      class="cover"
      [class.locked]="locked()"
      [style.--hue]="hue()"
      [style.aspect-ratio]="ratio()"
    >
      @if (src(); as url) {
        <img [src]="url" alt="" loading="lazy" decoding="async" (error)="failed.set(true)" />
      } @else {
        <div class="auto">
          <span class="ring r1"></span>
          <span class="ring r2"></span>
          <span class="mono" [class.long]="mono().length > 2">{{ mono() }}</span>
          @if (kicker()) {
            <span class="kicker">{{ kicker() }}</span>
          }
        </div>
      }
      @if (locked()) {
        <span class="lock" aria-hidden="true">🔒</span>
      }
      <ng-content />
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host {
      display: block;
      border-radius: inherit;
    }
    .cover {
      position: relative;
      aspect-ratio: 16 / 9;
      overflow: hidden;
      border-radius: inherit;
      background: var(--raised);
      isolation: isolate;
    }
    img {
      display: block;
      width: 100%;
      height: 100%;
      object-fit: cover;
    }
    .auto {
      position: absolute;
      inset: 0;
      display: grid;
      place-items: center;
      background: linear-gradient(135deg, var(--brand) 0%, hsl(var(--hue) 58% 44%) 100%);
      color: var(--on-brand);
    }
    .ring {
      position: absolute;
      border-radius: 50%;
      border: 2px solid rgba(255, 255, 255, 0.16);
      pointer-events: none;
    }
    .r1 {
      width: 62%;
      aspect-ratio: 1;
      inset-inline-end: -18%;
      top: -28%;
    }
    .r2 {
      width: 34%;
      aspect-ratio: 1;
      inset-inline-start: -8%;
      bottom: -18%;
      border-width: 3px;
    }
    .mono {
      font-size: clamp(1.6rem, 20cqw, 3.4rem);
      font-weight: 800;
      letter-spacing: 0.02em;
      color: #fff;
      text-shadow: 0 2px 10px rgba(0, 0, 0, 0.25);
      line-height: 1;
    }
    .mono.long {
      font-size: clamp(1.2rem, 14cqw, 2.4rem);
    }
    .kicker {
      position: absolute;
      bottom: 0.6rem;
      inset-inline-start: 0.75rem;
      font-size: 0.72rem;
      font-weight: 700;
      letter-spacing: 0.06em;
      text-transform: uppercase;
      color: rgba(255, 255, 255, 0.85);
      max-width: calc(100% - 1.5rem);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    :host-context(html[lang='ar']) .kicker {
      letter-spacing: 0;
      text-transform: none;
    }
    .locked img,
    .locked .auto {
      filter: blur(5px) grayscale(0.55) brightness(0.8);
      transform: scale(1.06);
    }
    .lock {
      position: absolute;
      inset: 0;
      display: grid;
      place-items: center;
      font-size: 2rem;
      background: rgba(10, 16, 32, 0.28);
      pointer-events: none;
    }
    .cover {
      container-type: inline-size;
    }
  `,
})
export class LessonCover {
  /** API-relative signed poster URL; null/undefined draws the generated cover. */
  readonly posterUrl = input<string | null | undefined>(null);
  readonly title = input.required<string>();
  /** What the generated colour is hashed from — the lesson id, so it survives renames. */
  readonly seed = input<string | null>(null);
  /** Small caption on generated covers (the course title). */
  readonly kicker = input<string | null | undefined>(null);
  readonly locked = input(false);
  /** CSS aspect ratio; cards use the 16:9 default, the lesson-page banner a wide 3:1. */
  readonly ratio = input('16 / 9');

  /** A poster that fails to load (expired link, file gone) falls back to the generated cover. */
  protected readonly failed = signal(false);
  protected readonly src = computed(() =>
    this.failed() ? null : absoluteApiUrl(this.posterUrl()),
  );
  protected readonly hue = computed(() => hashHue(this.seed() ?? this.title()));
  protected readonly mono = computed(() => monogram(this.title()));
}
