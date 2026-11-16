import {
  Component,
  ElementRef,
  OnDestroy,
  effect,
  inject,
  input,
  signal,
  ChangeDetectionStrategy
} from '@angular/core';
// Legacy build on purpose: the modern pdf.js 6 build calls ES2026 APIs such as
// Map.prototype.getOrInsertComputed natively, which iOS Safari lacks ("getOrInsertComputed
// is not a function"). The legacy bundles (main thread + worker) ship core-js polyfills.
import {
  GlobalWorkerOptions,
  getDocument,
  type PDFDocumentLoadingTask,
} from 'pdfjs-dist/legacy/build/pdf.mjs';
import { TPipe } from '../../core/i18n';

GlobalWorkerOptions.workerSrc = 'pdf.worker.min.mjs';

// Arabic (and other non-Latin) PDFs use CID-keyed fonts with predefined CMaps and
// often rely on the 14 standard fonts. Without these asset URLs pdf.js can't map the
// character codes to glyphs, so Arabic text renders as boxes/garbage while embedded
// Latin subsets still work — the "English is fine, Arabic is corrupted" symptom.
// Both directories are copied into the build by angular.json (relative, like the worker).
const CMAP_URL = 'cmaps/';
const STANDARD_FONT_DATA_URL = 'standard_fonts/';

/**
 * Canvas-based PDF rendering (pdf.js) for protected lesson files. Unlike the
 * browser's built-in <iframe> viewer, there is no download/print toolbar and
 * the underlying URL is a short-lived grant — same deterrence level as the
 * protected video player. Pages render vertically at container width.
 */
@Component({
  selector: 'app-pdf-viewer',
  imports: [TPipe],
  template: `
    <div class="pdf-host">
      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      } @else if (!pageCount()) {
        <p class="muted loading">{{ 'common.loading' | t }}</p>
      }
      <div class="pages" #pages></div>
      @if (pageCount() > 0) {
        <div class="muted page-note">{{ pageCount() }} {{ 'lessons.pdfPages' | t }}</div>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    /* Force LTR: pdf.js paints into a <canvas> whose 2D context inherits the
       element's direction. Under the app's Arabic (dir=rtl) shell the canvas would
       inherit rtl and pdf.js mis-positions glyphs, so Arabic in the PDF renders
       scrambled/disconnected while the same PDF is fine in the LTR (English) shell. */
    .pdf-host { background: var(--raised, #f4f4f6); border-radius: 8px; padding: 0.4rem; direction: ltr; }
    .pages { max-height: 480px; overflow-y: auto; display: flex; flex-direction: column; gap: 0.5rem; }
    .pages canvas { width: 100%; display: block; border-radius: 4px; box-shadow: 0 1px 4px rgba(0,0,0,0.18); direction: ltr; }
    .loading { padding: 1rem; }
    .page-note { font-size: 0.75rem; text-align: center; padding-top: 0.35rem; }
    @media print { .pages { display: none; } }
  `,
})
export class PdfViewer implements OnDestroy {
  /** Grant-bearing stream URL; re-renders when the grant is renewed. */
  readonly src = input.required<string>();

  private readonly host = inject(ElementRef<HTMLElement>);
  protected readonly pageCount = signal(0);
  protected readonly error = signal<string | null>(null);

  private loadingTask: PDFDocumentLoadingTask | null = null;
  private renderRun = 0;

  constructor() {
    effect(() => {
      const url = this.src();
      void this.render(url);
    });
  }

  private async render(url: string): Promise<void> {
    const run = ++this.renderRun;
    this.error.set(null);
    try {
      const task = getDocument({
        url,
        cMapUrl: CMAP_URL,
        cMapPacked: true,
        standardFontDataUrl: STANDARD_FONT_DATA_URL,
      });
      const doc = await task.promise;
      if (run !== this.renderRun) {
        void task.destroy();
        return;
      }
      await this.loadingTask?.destroy();
      this.loadingTask = task;

      const container = this.host.nativeElement.querySelector('.pages') as HTMLElement;
      container.innerHTML = '';
      this.pageCount.set(doc.numPages);

      const width = container.clientWidth || 640;
      const dpr = Math.min(window.devicePixelRatio || 1, 2);
      for (let i = 1; i <= doc.numPages; i++) {
        if (run !== this.renderRun) return;
        const page = await doc.getPage(i);
        const base = page.getViewport({ scale: 1 });
        const viewport = page.getViewport({ scale: (width / base.width) * dpr });
        const canvas = document.createElement('canvas');
        // Pin the canvas to LTR so its 2D context doesn't inherit the app's rtl
        // direction in Arabic mode (which corrupts pdf.js glyph placement).
        canvas.dir = 'ltr';
        canvas.width = viewport.width;
        canvas.height = viewport.height;
        container.appendChild(canvas);
        await page.render({ canvas, viewport }).promise;
      }
    } catch (e) {
      if (run === this.renderRun)
        this.error.set(e instanceof Error ? e.message : 'PDF rendering failed.');
    }
  }

  ngOnDestroy(): void {
    this.renderRun++;
    void this.loadingTask?.destroy();
  }
}
