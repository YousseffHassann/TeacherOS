import { Component, computed, inject, ChangeDetectionStrategy } from '@angular/core';
import { AppInstall } from '../../core/install';
import { TPipe } from '../../core/i18n';
import { PushNotifications } from '../../core/push';

/**
 * "This device" card: install Muthabr to the home screen, and turn its notifications on or
 * off. Both are per-device, not per-account, which is why it sits apart from the Telegram
 * and WhatsApp links. Renders nothing where there is nothing to offer (a desktop browser
 * with the app already set up, or a server without push keys).
 */
@Component({
  selector: 'app-device-notifications',
  imports: [TPipe],
  template: `
    @if (showInstall() || push.state() !== 'unavailable') {
      <div class="card device">
        @if (showInstall()) {
          <section>
            <h2>{{ 'device.installTitle' | t }}</h2>
            <p class="muted">{{ 'device.installHint' | t }}</p>
            @if (install.canPrompt()) {
              <button class="btn" type="button" (click)="install.install()">{{ 'device.installButton' | t }}</button>
            } @else {
              <p class="steps">{{ 'device.installIos' | t }}</p>
            }
          </section>
        }

        @switch (push.state()) {
          @case ('needs-install') {
            <section>
              <h2>{{ 'device.pushTitle' | t }}</h2>
              <p class="muted">{{ 'device.pushIos' | t }}</p>
            </section>
          }
          @case ('off') {
            <section>
              <h2>{{ 'device.pushTitle' | t }}</h2>
              <p class="muted">{{ 'device.pushHint' | t }}</p>
              @if (push.failed()) {
                <div class="alert alert-danger">{{ 'device.pushFailed' | t }}</div>
              }
              <button class="btn" type="button" (click)="push.enable()" [disabled]="push.busy()">
                {{ 'device.pushEnable' | t }}
              </button>
            </section>
          }
          @case ('on') {
            <section class="row">
              <span>✅ {{ 'device.pushOn' | t }}</span>
              <button class="btn btn-outline" type="button" (click)="push.disable()" [disabled]="push.busy()">
                {{ 'device.pushDisable' | t }}
              </button>
            </section>
          }
          @case ('blocked') {
            <section>
              <h2>{{ 'device.pushTitle' | t }}</h2>
              <div class="alert alert-warn">{{ 'device.pushBlocked' | t }}</div>
            </section>
          }
        }
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .device { margin-bottom: 1rem; display: grid; gap: 1rem; }
    h2 { font-size: 1.05rem; margin-bottom: 0.4rem; }
    p { margin-bottom: 0.6rem; }
    .steps { font-weight: 600; margin-bottom: 0; }
    .alert { margin-bottom: 0.6rem; }
    .row { display: flex; align-items: center; justify-content: space-between; gap: 0.75rem; flex-wrap: wrap; }
    .row .btn { padding: 0.3rem 0.8rem; font-size: 0.85rem; }
    section + section { border-top: 1px solid var(--line); padding-top: 1rem; }
  `,
})
export class DeviceNotifications {
  protected readonly install = inject(AppInstall);
  protected readonly push = inject(PushNotifications);

  protected readonly showInstall = computed(
    () => this.install.canPrompt() || this.install.needsManualSteps(),
  );
}
