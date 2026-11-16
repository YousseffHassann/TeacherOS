import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';

/** Code-drawn illustration controlled by the accessible lamp switch on the login page. */
@Component({
  selector: 'app-study-lamp',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.is-off]': '!on()' },
  template: `
    <svg viewBox="0 0 440 390" fill="none" aria-hidden="true" focusable="false">
      <defs>
        <linearGradient id="lamp-metal" x1="100" y1="100" x2="260" y2="310" gradientUnits="userSpaceOnUse">
          <stop stop-color="#5979a9"/><stop offset="0.45" stop-color="#243b60"/><stop offset="1" stop-color="#101e36"/>
        </linearGradient>
        <linearGradient id="lamp-shade" x1="220" y1="85" x2="290" y2="175" gradientUnits="userSpaceOnUse">
          <stop stop-color="#6281b0"/><stop offset="0.5" stop-color="#2b456c"/><stop offset="1" stop-color="#162842"/>
        </linearGradient>
        <radialGradient id="lamp-pool"><stop stop-color="#ffd58a" stop-opacity="0.5"/><stop offset="1" stop-color="#ffd58a" stop-opacity="0"/></radialGradient>
        <linearGradient id="lamp-beam" x1="270" y1="160" x2="295" y2="320" gradientUnits="userSpaceOnUse">
          <stop stop-color="#ffe4a8" stop-opacity="0.32"/><stop offset="1" stop-color="#ffe4a8" stop-opacity="0"/>
        </linearGradient>
        <linearGradient id="lamp-book"><stop stop-color="#7999ce"/><stop offset="1" stop-color="#345585"/></linearGradient>
      </defs>
      <ellipse class="light" cx="241" cy="331" rx="187" ry="40" fill="url(#lamp-pool)"/>
      <path class="light" d="M239 159 186 323H399L285 174Z" fill="url(#lamp-beam)"/>
      <path d="M64 335H393" stroke="currentColor" opacity="0.18" stroke-linecap="round"/>
      <ellipse cx="147" cy="324" rx="64" ry="12" fill="#101e36" opacity="0.2"/>
      <path d="M88 317Q91 301 146 301Q198 301 204 317V322Q148 337 88 322Z" fill="url(#lamp-metal)"/>
      <ellipse cx="146" cy="315" rx="57" ry="12" fill="url(#lamp-shade)"/>
      <path d="M145 305 118 222 210 113" stroke="#111f36" stroke-width="12" stroke-linecap="round"/>
      <path d="M143 302 116 222 208 113" stroke="#6683ae" stroke-width="3" stroke-linecap="round"/>
      <circle cx="118" cy="222" r="12" fill="url(#lamp-metal)" stroke="#7892b8" stroke-width="2"/>
      <circle cx="118" cy="222" r="4" fill="#e7ba6c"/>
      <path d="M207 115 231 100" stroke="#293e5e" stroke-width="12" stroke-linecap="round"/>
      <path d="M218 146Q201 93 237 79Q274 66 295 169Z" fill="url(#lamp-shade)" stroke="#7892b8" stroke-opacity="0.5"/>
      <ellipse cx="256" cy="158" rx="41" ry="13" transform="rotate(17 256 158)" fill="#cfa660"/>
      <ellipse class="light" cx="256" cy="156" rx="35" ry="9" transform="rotate(17 256 156)" fill="#ffe8b2"/>
      <ellipse class="bulb" cx="256" cy="159" rx="13" ry="7" fill="#fff4d6"/>
      <g class="pull-cord" (pointerdown)="startPull($event)" (pointermove)="movePull($event)"
         (pointerup)="endPull($event)" (pointercancel)="cancelPull()" (lostpointercapture)="cancelPull()">
        <rect x="239" y="178" width="72" [attr.height]="92 + cordPull()" fill="transparent" />
        <path [attr.d]="'M275 180V' + (223 + cordPull())" stroke="#e7ba6c" stroke-width="2"/>
        <circle cx="275" [attr.cy]="227 + cordPull()" r="7" fill="#e7ba6c" stroke="#a87836" stroke-width="2"/>
      </g>
      <path d="M250 308 332 294 375 311 293 325Z" fill="url(#lamp-book)"/>
      <path d="M250 308V317L293 334V325Z" fill="#29456d"/>
      <path d="M293 325 375 311V320L293 334Z" fill="#e7e5dc"/>
      <path d="M300 328 368 316M300 331 368 319" stroke="#b4bcc9"/>
      <path d="M268 298 331 287 362 298 299 309Z" fill="#f3eee0"/>
      <path d="M268 298V303L299 315V309Z" fill="#c8c6bc"/>
      <path d="M299 309 362 298V303L299 315Z" fill="#dedcd1"/>
      <path d="M310 292 320 296V307L310 303Z" fill="#e7ba6c"/>
    </svg>
  `,
  styles: `
    :host { display: block; width: min(100%, 440px); color: var(--ink); }
    svg { display: block; width: 100%; overflow: visible; }
    .bulb { filter: drop-shadow(0 0 10px #ffda8a); }
    .pull-cord { cursor: ns-resize; touch-action: none; }
    .light, .bulb { transition: opacity 250ms ease; }
    :host(.is-off) .light, :host(.is-off) .bulb { opacity: 0; }
    @media (prefers-reduced-motion: reduce) { .light, .bulb { transition: none; } }
  `,
})
export class StudyLamp {
  readonly on = input(true);
  readonly pulled = output<void>();
  protected readonly cordPull = signal(0);
  private pointerId: number | null = null;
  private startY = 0;
  private pullPixels = 0;

  protected startPull(event: PointerEvent): void {
    if (!event.isPrimary || event.button !== 0 || this.pointerId !== null) return;
    event.preventDefault();
    this.pointerId = event.pointerId;
    this.startY = event.clientY;
    this.pullPixels = 0;
    (event.currentTarget as Element).setPointerCapture(event.pointerId);
  }

  protected movePull(event: PointerEvent): void {
    if (event.pointerId !== this.pointerId) return;
    this.updatePull(event);
  }

  protected endPull(event: PointerEvent): void {
    if (event.pointerId !== this.pointerId) return;
    this.updatePull(event);
    const shouldToggle = this.pullPixels >= 14;
    this.cancelPull();
    if (shouldToggle) this.pulled.emit();
  }

  protected cancelPull(): void {
    this.pointerId = null;
    this.pullPixels = 0;
    this.cordPull.set(0);
  }

  private updatePull(event: PointerEvent): void {
    this.pullPixels = Math.max(0, event.clientY - this.startY);
    const svg = (event.currentTarget as SVGElement).ownerSVGElement;
    const height = svg?.getBoundingClientRect().height ?? 390;
    this.cordPull.set(Math.min(65, this.pullPixels * 390 / Math.max(1, height)));
  }
}
