import { Component, inject, input, ChangeDetectionStrategy } from '@angular/core';
import { I18n, TPipe } from '../../core/i18n';
import { WhatsAppContact } from '../../core/models';

/** Tap-to-send list shown after an announcement/reminder: each row opens
 *  WhatsApp (wa.me) with the message prefilled — no WhatsApp API involved. */
@Component({
  selector: 'app-whatsapp-share',
  imports: [TPipe],
  template: `
    @if (contacts().length > 0) {
      <div class="card wa-card">
        <h2>{{ 'notif.waTitle' | t }}</h2>
        <p class="muted">{{ 'notif.waHint' | t }}</p>
        <ul class="wa-list">
          @for (contact of contacts(); track contact.link) {
            <li>
              <span>{{ i18n.name(contact.name, contact.nameAr) }} <span class="muted" dir="ltr">{{ contact.phone }}</span></span>
              <a class="btn wa-btn" [href]="contact.link" target="_blank" rel="noopener">
                {{ 'notif.waSend' | t }}
              </a>
            </li>
          }
        </ul>
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .wa-card { max-width: 640px; margin-top: 1rem; }
    .wa-card h2 { font-size: 1.02rem; margin-bottom: 0.3rem; }
    .wa-list { list-style: none; margin-top: 0.6rem; display: flex; flex-direction: column; gap: 0.45rem; }
    .wa-list li {
      display: flex; align-items: center; justify-content: space-between; gap: 0.8rem;
      padding: 0.45rem 0.2rem; border-bottom: 1px solid var(--line);
    }
    .wa-list li:last-child { border-bottom: 0; }
    .wa-btn { background: #25d366; border-color: #25d366; padding: 0.3rem 0.9rem; font-size: 0.85rem; }
  `,
})
export class WhatsAppShareList {
  protected readonly i18n = inject(I18n);
  readonly contacts = input.required<WhatsAppContact[]>();
}
