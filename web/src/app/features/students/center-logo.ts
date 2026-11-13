import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { Observable } from 'rxjs';
import { BrandingApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, CenterBranding } from '../../core/models';

/**
 * The center's logo as printed on student QR cards: preview + upload / replace / remove.
 * Self-contained so it can sit on the card sheet (change the logo right where the cards
 * are) and in Account settings alike.
 */
@Component({
  selector: 'app-center-logo',
  imports: [TPipe],
  template: `
    @if (branding(); as b) {
      <div class="logo-ctl">
        <div class="preview" [class.empty]="!b.logoDataUrl">
          @if (b.logoDataUrl) {
            <img [src]="b.logoDataUrl" alt="" />
          } @else {
            <span>{{ 'branding.noLogo' | t }}</span>
          }
        </div>
        <div class="ctl-body">
          <div class="center-name">{{ i18n.name(b.centerName, b.centerNameAr) }}</div>
          <p class="muted hint">{{ 'branding.logoHint' | t }}</p>
          <div class="ctl-actions">
            <button type="button" class="btn" (click)="picker.click()" [disabled]="busy()">
              {{ (busy() ? 'branding.uploading' : (b.hasLogo ? 'branding.changeLogo' : 'branding.uploadLogo')) | t }}
            </button>
            @if (b.hasLogo) {
              <button type="button" class="btn btn-outline" (click)="remove()" [disabled]="busy()">
                {{ 'branding.removeLogo' | t }}
              </button>
            }
          </div>
          @if (error(); as message) {
            <div class="alert alert-danger">{{ message }}</div>
          }
        </div>
        <input #picker class="picker" type="file" accept="image/png,image/jpeg,image/webp"
               (change)="onPicked($event)" />
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .logo-ctl { display: flex; gap: 1rem; align-items: flex-start; }
    .preview {
      width: 96px; height: 96px; flex-shrink: 0; display: grid; place-items: center;
      background: #fff; border: 1px solid var(--line); border-radius: 12px; padding: 6px; overflow: hidden;
    }
    .preview img { max-width: 100%; max-height: 100%; object-fit: contain; }
    .preview.empty { color: #888; font-size: 0.8rem; text-align: center; }
    .ctl-body { flex: 1; min-width: 0; display: grid; gap: 0.4rem; }
    .center-name { font-weight: 700; }
    .hint { font-size: 0.85rem; margin: 0; }
    .ctl-actions { display: flex; flex-wrap: wrap; gap: 0.5rem; }
    .picker { display: none; }
    .alert { margin: 0; }
  `,
})
export class CenterLogo {
  private readonly api = inject(BrandingApi);
  protected readonly i18n = inject(I18n);

  /** Fires with the fresh branding after an upload or removal, so a host can re-render cards. */
  readonly changed = output<CenterBranding>();

  protected readonly branding = signal<CenterBranding | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.get().subscribe((b) => this.branding.set(b));
  }

  onPicked(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = ''; // so the same file can be picked again after an error
    if (!file) return;
    this.run(this.api.uploadLogo(file));
  }

  remove(): void {
    this.run(this.api.removeLogo());
  }

  private run(request: Observable<CenterBranding>): void {
    this.busy.set(true);
    this.error.set(null);
    request.subscribe({
      next: (b) => {
        this.branding.set(b);
        this.busy.set(false);
        this.changed.emit(b);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
        this.busy.set(false);
      },
    });
  }
}
