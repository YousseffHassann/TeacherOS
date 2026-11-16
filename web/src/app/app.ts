import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { AppUpdate } from './core/app-update';
import { DialogHost } from './core/dialog';
import { AppInstall } from './core/install';
import { PushNotifications } from './core/push';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, DialogHost],
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './app.scss'
})
export class App {
  protected readonly title = signal('Muthabr | مثابر');

  constructor() {
    // The installable-app plumbing lives for the whole session, whichever shell is showing.
    inject(AppInstall); // has to be listening before the browser offers its install prompt
    inject(AppUpdate).start();
    inject(PushNotifications).start();
  }
}
