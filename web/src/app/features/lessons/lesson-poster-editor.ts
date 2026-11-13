import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { LessonsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, Lesson, LessonPoster } from '../../core/models';
import { LessonCover } from './lesson-cover';

/**
 * Teacher-side poster control on the lesson page: a live preview (the generated cover until a
 * poster exists, so the teacher sees exactly what students see), a drop zone, and upload /
 * replace / remove. Big photos are downscaled in the browser before upload — a 6 MB phone
 * photo becomes a ~200 KB JPEG, far under the 3 MB server cap, with no visible loss on a card.
 */
@Component({
  selector: 'app-lesson-poster',
  imports: [TPipe, LessonCover],
  template: `
    <div class="poster-ctl">
      <div class="preview">
        <app-lesson-cover
          [posterUrl]="lesson().posterUrl"
          [title]="lesson().title"
          [seed]="lesson().id"
          [kicker]="lesson().courseTitle"
        />
      </div>
      <div class="ctl-body">
        <h3>{{ 'lessons.poster' | t }}</h3>
        <p class="muted hint">
          {{ (lesson().hasPoster ? 'lessons.posterHint' : 'lessons.posterAuto') | t }}
        </p>
        <div
          class="drop"
          [class.over]="over()"
          (dragover)="onDragOver($event)"
          (dragleave)="over.set(false)"
          (drop)="onDrop($event)"
        >
          <span class="muted">{{ 'lessons.posterDrop' | t }} {{ 'lessons.posterOr' | t }}</span>
          <button type="button" class="btn" (click)="picker.click()" [disabled]="busy()">
            {{
              (busy()
                ? 'lessons.uploading'
                : lesson().hasPoster
                  ? 'lessons.changePoster'
                  : 'lessons.uploadPoster'
              ) | t
            }}
          </button>
          @if (lesson().hasPoster) {
            <button type="button" class="btn btn-outline" (click)="remove()" [disabled]="busy()">
              {{ 'lessons.removePoster' | t }}
            </button>
          }
        </div>
        @if (error(); as message) {
          <div class="alert alert-danger">{{ message }}</div>
        }
        <input
          #picker
          class="picker"
          type="file"
          accept="image/png,image/jpeg,image/webp"
          (change)="onPicked($event)"
        />
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .poster-ctl {
      display: grid;
      grid-template-columns: minmax(200px, 300px) 1fr;
      gap: 1.2rem;
      align-items: start;
    }
    .preview {
      border-radius: 12px;
      overflow: hidden;
      box-shadow: var(--shadow-1);
    }
    .ctl-body {
      display: grid;
      gap: 0.6rem;
      min-width: 0;
    }
    .ctl-body h3 {
      margin: 0;
    }
    .hint {
      font-size: 0.85rem;
      margin: 0;
    }
    .drop {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.6rem;
      border: 2px dashed var(--line-strong);
      border-radius: 12px;
      padding: 0.9rem 1rem;
      transition:
        border-color 0.15s ease,
        background-color 0.15s ease;
    }
    .drop.over {
      border-color: var(--brand);
      background: var(--brand-soft);
    }
    .picker {
      display: none;
    }
    .alert {
      margin: 0;
    }
    @media (max-width: 640px) {
      .poster-ctl {
        grid-template-columns: 1fr;
      }
    }
  `,
})
export class LessonPosterEditor {
  readonly lesson =
    input.required<Pick<Lesson, 'id' | 'title' | 'courseTitle' | 'hasPoster' | 'posterUrl'>>();
  /** Fires with the fresh poster state so the page can update its own copy of the lesson. */
  readonly changed = output<LessonPoster>();

  private readonly api = inject(LessonsApi);
  private readonly i18n = inject(I18n);
  protected readonly busy = signal(false);
  protected readonly over = signal(false);
  protected readonly error = signal<string | null>(null);

  onPicked(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = ''; // so the same file can be picked again after an error
    if (file) void this.send(file);
  }

  onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.over.set(true);
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.over.set(false);
    const file = event.dataTransfer?.files?.[0];
    if (file) void this.send(file);
  }

  remove(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.removePoster(this.lesson().id).subscribe({
      next: (poster) => this.done(poster),
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  private async send(file: File): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    const prepared = await downscaleImage(file, 1600, 0.86);
    this.api.uploadPoster(this.lesson().id, prepared).subscribe({
      next: (poster) => this.done(poster),
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  private done(poster: LessonPoster): void {
    this.busy.set(false);
    this.changed.emit(poster);
  }

  private fail(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    this.error.set(problem?.detail ?? this.i18n.t('common.error'));
    this.busy.set(false);
  }
}

/**
 * Downscales large raster images in the browser (longest side ≤ maxWidth, JPEG at the given
 * quality). Small files pass through untouched; anything that cannot be decoded is sent as is,
 * and the server's own validation has the final say.
 */
export async function downscaleImage(file: File, maxWidth: number, quality: number): Promise<File> {
  if (!/^image\/(png|jpeg|webp)$/.test(file.type) || file.size < 600 * 1024) return file;
  try {
    const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
    const scale = Math.min(1, maxWidth / Math.max(bitmap.width, bitmap.height));
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round(bitmap.width * scale));
    canvas.height = Math.max(1, Math.round(bitmap.height * scale));
    const ctx = canvas.getContext('2d');
    if (!ctx) return file;
    ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    bitmap.close();
    const blob = await new Promise<Blob | null>((resolve) =>
      canvas.toBlob(resolve, 'image/jpeg', quality),
    );
    if (!blob || blob.size >= file.size) return file;
    return new File([blob], file.name.replace(/\.[^.]+$/, '') + '.jpg', { type: 'image/jpeg' });
  } catch {
    return file;
  }
}
