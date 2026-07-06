import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { LicenseApi } from '../core/api.services';
import { AuthService } from '../core/auth.service';
import { I18n, TPipe } from '../core/i18n';
import { LicenseStatus } from '../core/models';
import { NotificationBell } from '../core/notification-bell';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, DatePipe, TPipe, NotificationBell],
  template: `
    <div class="shell">
      <aside class="sidebar no-print">
        <div class="logo">Teacher<span>OS</span></div>
        <nav>
          <a routerLink="/dashboard" routerLinkActive="active">{{ 'nav.dashboard' | t }}</a>
          <a routerLink="/students" routerLinkActive="active">{{ 'nav.students' | t }}</a>
          <a routerLink="/parents" routerLinkActive="active">{{ 'nav.parents' | t }}</a>
          <a routerLink="/courses" routerLinkActive="active">{{ 'nav.courses' | t }}</a>
          <a routerLink="/groups" routerLinkActive="active">{{ 'nav.groups' | t }}</a>
          <a routerLink="/lessons" routerLinkActive="active">{{ 'nav.lessons' | t }}</a>
          <a routerLink="/assignments" routerLinkActive="active">{{ 'nav.assignments' | t }}</a>
          <a routerLink="/exams" routerLinkActive="active">{{ 'nav.exams' | t }}</a>
          <a routerLink="/attendance" routerLinkActive="active">{{ 'nav.attendance' | t }}</a>
          <a routerLink="/checkin" routerLinkActive="active">{{ 'nav.checkin' | t }}</a>
          <a routerLink="/payments" routerLinkActive="active">{{ 'nav.payments' | t }}</a>
          <a routerLink="/reports" routerLinkActive="active">{{ 'nav.reports' | t }}</a>
          <a routerLink="/announce" routerLinkActive="active">{{ 'notif.announce' | t }}</a>
          <a routerLink="/ai-tools" routerLinkActive="active">{{ 'nav.ai' | t }} ✨</a>
        </nav>
        <div class="sidebar-footer">
          <div class="footer-row">
            <button class="lang-toggle" (click)="i18n.toggle()">
              {{ i18n.lang() === 'en' ? 'العربية' : 'English' }}
            </button>
            <app-notification-bell />
          </div>
          <div class="user-name">{{ auth.user()?.fullName }}</div>
          <div class="user-roles muted">{{ auth.user()?.roles?.join(', ') }}</div>
          <button class="btn btn-outline" (click)="auth.logout()">{{ 'nav.signout' | t }}</button>
        </div>
      </aside>

      <main class="content">
        @if (license(); as lic) {
          @if (!lic.isValid) {
            <div class="alert alert-danger no-print">
              {{ 'license.problem' | t }} {{ lic.failureReason }} {{ 'license.rejecting' | t }}
            </div>
          } @else if (lic.daysRemaining <= 14) {
            <div class="alert alert-warn no-print">
              {{ 'license.expires' | t }} {{ lic.expiresAtUtc | date: 'mediumDate' }}
              ({{ lic.daysRemaining }} {{ 'license.daysLeft' | t }}
            </div>
          }
        }
        <router-outlet />
      </main>
    </div>
  `,
  styles: `
    .shell { display: flex; min-height: 100dvh; }
    .sidebar {
      width: 230px;
      background: #101a30;
      color: #cbd5e8;
      display: flex;
      flex-direction: column;
      padding: 1.25rem 1rem;
      gap: 1.5rem;
      flex-shrink: 0;
    }
    .logo { font-size: 1.3rem; font-weight: 800; color: #fff; }
    .logo span { color: #7ea4f5; }
    nav { display: flex; flex-direction: column; gap: 0.25rem; flex: 1; }
    nav a {
      color: #cbd5e8;
      padding: 0.55rem 0.75rem;
      border-radius: 8px;
      font-weight: 550;
    }
    nav a:hover { background: rgba(255, 255, 255, 0.07); }
    nav a.active { background: #2f6fed; color: #fff; }
    .sidebar-footer { border-top: 1px solid rgba(255,255,255,0.12); padding-top: 1rem; display: grid; gap: 0.35rem; }
    .footer-row { display: flex; gap: 0.5rem; align-items: center; margin-bottom: 0.4rem; }
    .lang-toggle {
      flex: 1;
      background: rgba(255,255,255,0.08);
      border: 0; color: #cbd5e8; border-radius: 8px;
      padding: 0.4rem; cursor: pointer; font-weight: 600; font-size: 0.9rem;
    }
    .lang-toggle:hover { background: rgba(255,255,255,0.15); }
    .user-name { font-weight: 650; color: #fff; }
    .user-roles { font-size: 0.8rem; color: #93a2c0; }
    .sidebar-footer .btn { margin-top: 0.4rem; color: #cbd5e8; border-color: #44526f; }
    .content { flex: 1; padding: 1.5rem 2rem; max-width: 1100px; }
    @media (max-width: 720px) {
      .shell { flex-direction: column; }
      .sidebar { width: 100%; flex-direction: row; align-items: center; overflow-x: auto; }
      nav { flex-direction: row; }
      .sidebar-footer { border: 0; padding: 0; margin-inline-start: auto; }
      .user-roles, .user-name { display: none; }
      .content { padding: 1rem; }
    }
  `,
})
export class ShellLayout {
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);
  private readonly licenseApi = inject(LicenseApi);

  protected readonly license = signal<LicenseStatus | null>(null);

  constructor() {
    this.licenseApi.status().subscribe((status) => this.license.set(status));
  }
}
