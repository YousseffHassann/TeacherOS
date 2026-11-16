import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, model, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { Observable, firstValueFrom } from 'rxjs';
import { mediaUrl } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { AnswerPhoto, ApiProblem } from '../../core/models';
import { preparePhoto } from './photo-shrink';
import { SketchDialog } from './sketch-dialog';

/**
 * The photos attached to an answer — pages of handwritten working, a diagram drawn on paper.
 * Read-only it is a strip of thumbnails that open full size (the teacher's review, the
 * student's own); `editable` adds what the question builder gives the teacher: add a picture
 * (or take one, on a phone), draw a figure, remove one. Each picture is uploaded as soon as it
 * is picked, through the `uploader` the page supplies, so a slow connection never holds up
 * the final submit.
 */
@Component({
  selector: 'app-answer-photos',
  imports: [TPipe, SketchDialog],
  template: `
    @if (photos().length) {
      <div class="thumbs">
        @for (photo of photos(); track photo.id) {
          <div class="thumb">
            <a [href]="mediaUrl(photo.url)" target="_blank" rel="noopener" [title]="'science.openPhoto' | t">
              <img [src]="mediaUrl(photo.url)" [alt]="'science.answerPhoto' | t" draggable="false" />
            </a>
            @if (editable()) {
              <button type="button" class="btn btn-outline btn-small danger remove" [disabled]="busy()"
                      [attr.aria-label]="'science.removePhoto' | t" (click)="remove(photo)">×</button>
            }
          </div>
        }
      </div>
    }
    @if (editable()) {
      <div class="actions">
        @if (photos().length < max()) {
          @if (hasCamera) {
            <label class="btn btn-outline btn-small" [class.off]="busy()">
              📷 {{ 'science.takePhoto' | t }}
              <input type="file" hidden accept="image/*" capture="environment" [disabled]="busy()"
                     (change)="onPicked($event)" />
            </label>
          }
          <label class="btn btn-outline btn-small" [class.off]="busy()">
            🖼️ {{ 'science.addPhoto' | t }}
            <input type="file" hidden multiple accept="image/*" [disabled]="busy()" (change)="onPicked($event)" />
          </label>
          @if (allowDrawing()) {
            <button type="button" class="btn btn-outline btn-small" [disabled]="busy()" (click)="drawing.set(true)">
              ✏️ {{ 'science.drawFigure' | t }}
            </button>
          }
        }
        <span class="muted count">
          {{ busy() ? ('science.photoUploading' | t) : photos().length + ' / ' + max() }}
        </span>
      </div>
      @if (error(); as message) {
        <div class="alert alert-danger">{{ message }}</div>
      }
    }
    @if (drawing()) {
      <app-sketch-dialog (saved)="drawing.set(false); add([$event])" (closed)="drawing.set(false)" />
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: grid; gap: 0.45rem; min-width: 0; }
    .thumbs { display: flex; flex-wrap: wrap; gap: 0.5rem; }
    .thumb { position: relative; }
    .thumb img { display: block; max-height: 160px; max-width: min(240px, 100%); object-fit: contain;
                 border: 1px solid var(--line); border-radius: 8px; background: var(--card); }
    .remove { position: absolute; inset-block-start: 0.25rem; inset-inline-end: 0.25rem; background: var(--card); }
    .actions { display: flex; flex-wrap: wrap; gap: 0.5rem; align-items: center; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    label.btn { cursor: pointer; }
    label.btn.off { opacity: 0.55; cursor: not-allowed; }
    .danger { color: var(--danger); border-color: var(--danger); }
    .count { font-size: 0.82rem; }
    .alert { margin: 0; }
  `,
})
export class AnswerPhotos {
  readonly photos = model<AnswerPhoto[]>([]);
  readonly editable = input(false);
  readonly max = input(4);
  /** Off where the question already has its own drawing pad. */
  readonly allowDrawing = input(true);
  /** How a picture reaches the server, and how one is taken back. Both are needed when editable. */
  readonly uploader = input<((file: File) => Observable<AnswerPhoto>) | null>(null);
  readonly remover = input<((photo: AnswerPhoto) => Observable<unknown>) | null>(null);
  /** True while a picture is on its way up or down — the page holds its submit until then. */
  readonly busyChange = output<boolean>();

  private readonly i18n = inject(I18n);
  protected readonly mediaUrl = mediaUrl;
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly drawing = signal(false);
  /** Phones and tablets get a button that opens the camera directly. */
  protected readonly hasCamera = typeof matchMedia === 'function' && matchMedia('(pointer: coarse)').matches;

  protected onPicked(event: Event): void {
    const field = event.target as HTMLInputElement;
    const files = Array.from(field.files ?? []);
    field.value = ''; // so picking the same file again still fires a change
    void this.add(files);
  }

  /** Uploads the pictures one after another (the server keeps the count), stopping at the first failure. */
  protected async add(files: File[]): Promise<void> {
    const upload = this.uploader();
    if (!upload || this.busy() || files.length === 0) return;
    const room = this.max() - this.photos().length;
    this.setBusy(true);
    this.error.set(files.length > room ? this.i18n.t('science.photoLimit').replace('{n}', String(this.max())) : null);
    try {
      for (const file of files.slice(0, room)) {
        const ready = await preparePhoto(file).catch(() => null);
        if (!ready) {
          this.error.set(this.i18n.t('science.photoNotImage'));
          break;
        }
        const photo = await firstValueFrom(upload(ready));
        this.photos.update((list) => [...list, photo]);
      }
    } catch (response) {
      this.error.set(this.failure(response));
    } finally {
      this.setBusy(false);
    }
  }

  protected async remove(photo: AnswerPhoto): Promise<void> {
    const remove = this.remover();
    if (!remove || this.busy()) return;
    this.setBusy(true);
    this.error.set(null);
    try {
      await firstValueFrom(remove(photo), { defaultValue: null });
      this.photos.update((list) => list.filter((p) => p.id !== photo.id));
    } catch (response) {
      this.error.set(this.failure(response));
    } finally {
      this.setBusy(false);
    }
  }

  private setBusy(busy: boolean): void {
    this.busy.set(busy);
    this.busyChange.emit(busy);
  }

  private failure(response: unknown): string {
    const problem = response instanceof HttpErrorResponse ? (response.error as ApiProblem | null) : null;
    return problem?.detail ?? this.i18n.t('science.photoUploadFailed');
  }
}
