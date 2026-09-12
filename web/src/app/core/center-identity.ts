import { Injectable, computed, inject, signal } from '@angular/core';
import { absoluteApiUrl } from './api-host';
import { PortalBrandingApi } from './api.services';
import { accentTokens, applyAccentTokens } from './brand-accent';
import { PortalBranding } from './models';
import { ThemeService } from './theme';

/**
 * The center identity the portals wear, loaded once per shell and shared by every portal page:
 * the header badge, the home hero and the generated lesson covers all read the same signal.
 * The accent colour is turned into `--brand*` tokens and painted onto the shell element, so the
 * whole portal — buttons, active links, covers — follows the teacher's colour in both themes.
 */
@Injectable({ providedIn: 'root' })
export class CenterIdentity {
  private readonly api = inject(PortalBrandingApi);
  private readonly theme = inject(ThemeService);

  readonly branding = signal<PortalBranding | null>(null);
  /** True once the request settled (with or without a result) — lets the header avoid a flash. */
  readonly settled = signal(false);

  /** Absolute logo URL for an `<img>`, or null when the center has no logo. */
  readonly logoSrc = computed(() => absoluteApiUrl(this.branding()?.logoUrl));

  /** `--brand*` overrides for the current theme; empty when the center keeps the default. */
  readonly tokens = computed(() => {
    const accent = this.branding()?.accentColor;
    return accent ? accentTokens(accent, this.theme.theme() === 'dark') : {};
  });

  /** (Re)loads the identity — every shell calls it, so a new sign-in never wears the last center's look. */
  refresh(): void {
    this.api.get().subscribe({
      next: (b) => {
        this.branding.set(b);
        this.settled.set(true);
      },
      error: () => {
        this.branding.set(null);
        this.settled.set(true);
      },
    });
  }

  /** Paints the current tokens onto an element (a shell host), clearing the ones no longer set. */
  applyTo(el: HTMLElement, tokens: Record<string, string>): void {
    applyAccentTokens(el, tokens);
  }
}
