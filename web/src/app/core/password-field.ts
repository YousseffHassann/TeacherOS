import { Component, computed, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { TPipe } from './i18n';

/**
 * Overlays a reveal toggle on a password input.
 *
 * The wrapper owns the visibility state only — the caller binds the input's
 * `type`, so this composes with reactive forms, `ngModel` and plain inputs
 * alike without ever touching the value:
 *
 * ```html
 * <app-password-field #pw>
 *   <input [type]="pw.type()" formControlName="password" autocomplete="current-password" />
 * </app-password-field>
 * ```
 */
@Component({
  selector: 'app-password-field',
  imports: [TPipe],
  // The class is what lets the global `input` rule out-specify `.field input`
  // and `.portal-row input` — see the `app-password-field` block in styles.scss.
  host: { class: 'pw-wrap' },
  template: `
    <ng-content />
    <!-- The label carries the state ("Hide password" ⇒ currently shown), so no
         aria-pressed — it would announce alongside a name that already flipped. -->
    <button type="button" class="pw-toggle" (click)="shown.set(!shown())"
            [attr.aria-label]="label() | t" [title]="label() | t">
      @if (shown()) {
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor"
             stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
          <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94"/>
          <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19"/>
          <path d="M14.12 14.12a3 3 0 1 1-4.24-4.24"/>
          <path d="M1 1l22 22"/>
        </svg>
      } @else {
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor"
             stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
          <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/>
          <circle cx="12" cy="12" r="3"/>
        </svg>
      }
    </button>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    /* Passwords are always typed left-to-right, so every projected input carries
       dir="ltr". Pinning the wrapper to match keeps the button's inset-inline-end
       and the input's padding-inline-end on the same physical side under RTL. */
    :host { position: relative; display: block; direction: ltr; }
    .pw-toggle {
      position: absolute;
      inset-inline-end: 0.35rem;
      top: 50%;
      transform: translateY(-50%);
      display: grid;
      place-items: center;
      width: 2rem;
      height: 2rem;
      padding: 0;
      border: 0;
      border-radius: 7px;
      background: none;
      color: var(--ink-soft);
      cursor: pointer;
      transition: color 0.15s ease, background-color 0.15s ease;
    }
    .pw-toggle:hover { color: var(--brand); background: var(--brand-soft); }
    .pw-toggle:focus-visible {
      outline: none;
      color: var(--brand);
      box-shadow: 0 0 0 3px var(--brand-ring);
    }
  `,
})
export class PasswordField {
  /** Translation keys for the toggle's label; override for non-password secrets. */
  readonly showLabel = input('auth.showPassword');
  readonly hideLabel = input('auth.hidePassword');

  protected readonly shown = signal(false);
  protected readonly label = computed(() => (this.shown() ? this.hideLabel() : this.showLabel()));

  /** Bind to the projected input's `[type]`. */
  readonly type = computed<'text' | 'password'>(() => (this.shown() ? 'text' : 'password'));
}
