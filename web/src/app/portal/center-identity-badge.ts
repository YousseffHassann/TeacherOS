import { Component, inject, input, ChangeDetectionStrategy } from '@angular/core';
import { Brand } from '../core/brand';
import { monogram } from '../core/brand-accent';
import { CenterIdentity } from '../core/center-identity';
import { I18n, TPipe } from '../core/i18n';
import { PortalBranding } from '../core/models';

/**
 * The center's own lockup in the portal chrome: the logo on a white plate (or a monogram tile
 * in the accent colour when there is no logo), the center name in the current language, and a
 * whisper of "on Muthabr" underneath. Falls back to the Muthabr mark only when no identity
 * could be loaded at all — the student should always see their teacher first.
 */
@Component({
  selector: 'app-center-identity',
  imports: [TPipe, Brand],
  template: `
    @if (identity.branding(); as b) {
      <span class="ident" [class.lg]="size() === 'lg'">
        <span class="tile" [class.plate]="!!identity.logoSrc()">
          @if (identity.logoSrc(); as src) {
            <img [src]="src" alt="" />
          } @else {
            <span class="mono">{{ mono(b) }}</span>
          }
        </span>
        <span class="word">
          <span class="name">{{ i18n.name(b.centerName, b.centerNameAr) }}</span>
          <span class="alt">{{ 'sportal.poweredBy' | t }}</span>
        </span>
      </span>
    } @else if (identity.settled()) {
      <app-brand size="sm" />
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host {
      display: inline-block;
      line-height: 1;
    }
    .ident {
      display: inline-flex;
      align-items: center;
      gap: 0.6rem;
      --tile: 34px;
    }
    .lg {
      --tile: 64px;
      gap: 0.9rem;
    }
    .tile {
      width: var(--tile);
      height: var(--tile);
      flex-shrink: 0;
      border-radius: 11px;
      overflow: hidden;
      display: grid;
      place-items: center;
      background: var(--brand);
      color: var(--on-brand);
      box-shadow: 0 1px 2px rgba(20, 30, 60, 0.18);
    }
    .lg .tile {
      border-radius: 16px;
    }
    .tile.plate {
      background: #fff;
      padding: 3px;
    }
    .tile img {
      width: 100%;
      height: 100%;
      object-fit: contain;
    }
    .mono {
      font-weight: 800;
      font-size: calc(var(--tile) * 0.42);
      letter-spacing: 0.02em;
    }
    .word {
      display: flex;
      flex-direction: column;
      line-height: 1.1;
      min-width: 0;
    }
    .name {
      font-weight: 800;
      font-size: 1.05rem;
      color: inherit;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
      max-width: 42vw;
    }
    .lg .name {
      font-size: 1.5rem;
      white-space: normal;
      max-width: none;
    }
    .alt {
      font-size: 0.66rem;
      font-weight: 600;
      opacity: 0.6;
      white-space: nowrap;
    }
    .lg .alt {
      font-size: 0.78rem;
    }
  `,
})
export class CenterIdentityBadge {
  /** `sm` for top bars, `lg` for the home hero. */
  readonly size = input<'sm' | 'lg'>('sm');
  protected readonly identity = inject(CenterIdentity);
  protected readonly i18n = inject(I18n);

  protected mono(b: PortalBranding): string {
    return monogram(this.i18n.name(b.centerName, b.centerNameAr));
  }
}
