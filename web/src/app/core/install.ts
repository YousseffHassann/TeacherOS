import { Injectable, computed, signal } from '@angular/core';

/** Chrome's install-prompt event; not in TypeScript's DOM typings. */
interface BeforeInstallPromptEvent extends Event {
  prompt(): Promise<unknown>;
}

/** Running from a home-screen icon in its own window, not in a browser tab. */
export function isStandaloneApp(): boolean {
  return (
    window.matchMedia?.('(display-mode: standalone)').matches === true ||
    (navigator as { standalone?: boolean }).standalone === true
  );
}

/** iPhone, iPod, or iPad — including iPadOS, which reports itself as a Mac with a touch screen. */
export function isIosDevice(): boolean {
  return (
    /iPad|iPhone|iPod/.test(navigator.userAgent) ||
    (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1)
  );
}

/**
 * Putting Muthabr on the home screen. Chrome, Edge and Samsung Internet hand the page an
 * install prompt it can open from its own button; iOS has no such thing and the person has
 * to use Share → Add to Home Screen, so there the UI can only explain.
 *
 * Created at startup because the prompt event fires once, early, and is lost if nobody is
 * listening. It is deliberately not cancelled: the browser's own install hint keeps showing.
 */
@Injectable({ providedIn: 'root' })
export class AppInstall {
  private readonly promptEvent = signal<BeforeInstallPromptEvent | null>(null);

  readonly installed = signal(isStandaloneApp());
  readonly canPrompt = computed(() => !this.installed() && this.promptEvent() !== null);
  /** iOS in a browser tab: show the manual steps. */
  readonly needsManualSteps = computed(() => !this.installed() && isIosDevice());

  constructor() {
    window.addEventListener('beforeinstallprompt', (event) =>
      this.promptEvent.set(event as BeforeInstallPromptEvent),
    );
    window.addEventListener('appinstalled', () => {
      this.promptEvent.set(null);
      this.installed.set(true);
    });
  }

  async install(): Promise<void> {
    const event = this.promptEvent();
    if (!event) return;
    this.promptEvent.set(null); // the browser allows one use per event
    try {
      await event.prompt();
    } catch {
      // Dismissed, or the browser withdrew the offer. Its own menu entry still works.
    }
  }
}
