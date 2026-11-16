import { Component, computed, inject, input, ChangeDetectionStrategy } from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { TPipe } from '../../core/i18n';

export interface EmbedTarget {
  url: string;
  /** True for known video providers — the frame gets a 16:9 player box instead of a page box. */
  video: boolean;
}

/** "1h2m30s", "2m10s", "90s" or plain "90" → seconds; null when unparseable. */
function parseStartTime(raw: string | null): number | null {
  if (!raw) return null;
  if (/^\d+$/.test(raw)) return Number(raw);
  const match = /^(?:(\d+)h)?(?:(\d+)m)?(?:(\d+)s)?$/.exec(raw);
  if (!match || (!match[1] && !match[2] && !match[3])) return null;
  return Number(match[1] ?? 0) * 3600 + Number(match[2] ?? 0) * 60 + Number(match[3] ?? 0);
}

const YOUTUBE_ID = /^[A-Za-z0-9_-]{11}$/;
const YOUTUBE_LIST = /^[A-Za-z0-9_-]{10,}$/;

function youTubeEmbed(url: URL, host: string): EmbedTarget | null {
  const segments = url.pathname.split('/').filter(Boolean);
  let id: string | null = null;
  if (host === 'youtu.be') {
    id = segments[0] ?? null;
  } else if (segments[0] === 'watch') {
    id = url.searchParams.get('v');
  } else if (['shorts', 'live', 'embed', 'v'].includes(segments[0] ?? '')) {
    id = segments[1] ?? null;
  }

  const list = url.searchParams.get('list');
  const params = new URLSearchParams({ rel: '0' });
  if (list && YOUTUBE_LIST.test(list)) params.set('list', list);

  if (id && YOUTUBE_ID.test(id)) {
    const start = parseStartTime(url.searchParams.get('t') ?? url.searchParams.get('start'));
    if (start) params.set('start', String(start));
    return { url: `https://www.youtube-nocookie.com/embed/${id}?${params}`, video: true };
  }
  // A pure playlist link still embeds as a "videoseries" player.
  if (segments[0] === 'playlist' && params.has('list')) {
    return { url: `https://www.youtube-nocookie.com/embed/videoseries?${params}`, video: true };
  }
  return null;
}

/**
 * Rewrites a pasted link into a URL that actually works inside an iframe.
 * YouTube/Vimeo/Drive share pages refuse framing, so they map to their embed
 * endpoints; anything else http(s) is framed as-is (the site may still refuse,
 * hence the open-in-new-tab fallback shown next to the frame). Exported for tests.
 */
export function toEmbedTarget(raw: string): EmbedTarget | null {
  let url: URL;
  try {
    url = new URL(raw.trim());
  } catch {
    return null;
  }
  if (url.protocol !== 'https:' && url.protocol !== 'http:') return null;
  const host = url.hostname.toLowerCase().replace(/^(www|m|music)\./, '');

  if (host === 'youtube.com' || host === 'youtube-nocookie.com' || host === 'youtu.be') {
    return youTubeEmbed(url, host) ?? { url: raw, video: false };
  }

  if (host === 'vimeo.com') {
    const [id, hash] = url.pathname.split('/').filter(Boolean);
    if (id && /^\d+$/.test(id)) {
      const suffix = hash && /^[a-f0-9]+$/i.test(hash) ? `?h=${hash}` : '';
      return { url: `https://player.vimeo.com/video/${id}${suffix}`, video: true };
    }
  }

  if (host === 'drive.google.com') {
    const match = /^\/file\/d\/([\w-]+)/.exec(url.pathname);
    if (match) return { url: `https://drive.google.com/file/d/${match[1]}/preview`, video: false };
  }

  return { url: raw, video: false };
}

/** Shows a lesson link inline. YouTube (and friends) render as a real player. */
@Component({
  selector: 'app-link-embed',
  imports: [TPipe],
  template: `
    @if (safeSrc(); as src) {
      <iframe
        [src]="src"
        [class.video]="target()!.video"
        [title]="title()"
        allow="accelerometer; autoplay; clipboard-write; encrypted-media; gyroscope; picture-in-picture; web-share"
        allowfullscreen
        referrerpolicy="strict-origin-when-cross-origin"
      ></iframe>
      @if (!target()!.video) {
        <p class="muted note">{{ 'lessons.embedFallbackHint' | t }}</p>
      }
    } @else {
      <div class="alert alert-danger">{{ 'lessons.badLink' | t }}</div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    iframe {
      display: block; width: 100%; height: 480px; border: 1px solid var(--line);
      border-radius: 8px; background: #fff;
    }
    iframe.video { aspect-ratio: 16 / 9; height: auto; border: 0; background: #000; }
    .note { font-size: 0.78rem; margin-top: 0.4rem; }
  `,
})
export class LinkEmbed {
  readonly url = input.required<string>();
  readonly title = input<string>('');

  private readonly sanitizer = inject(DomSanitizer);

  protected readonly target = computed<EmbedTarget | null>(() => toEmbedTarget(this.url()));
  protected readonly safeSrc = computed<SafeResourceUrl | null>(() => {
    const target = this.target();
    // Protocol-validated above; providers are rewritten to their official embed hosts.
    return target ? this.sanitizer.bypassSecurityTrustResourceUrl(target.url) : null;
  });
}
