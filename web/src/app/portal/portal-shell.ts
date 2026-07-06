import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { I18n, TPipe } from '../core/i18n';
import { NotificationBell } from '../core/notification-bell';

/** Student portal layout: lighter chrome than the teacher app, same i18n/RTL. */
@Component({
  selector: 'app-portal-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TPipe, NotificationBell],
  template: `
    <div class="pshell">
      <header class="topbar no-print">
        <div class="logo">Teacher<span>OS</span></div>
        <nav>
          <a routerLink="/portal" [routerLinkActiveOptions]="{ exact: true }" routerLinkActive="active">{{ 'sportal.home' | t }}</a>
          <a routerLink="/portal/lessons" routerLinkActive="active">{{ 'sportal.myLessons' | t }}</a>
          <a routerLink="/portal/assignments" routerLinkActive="active">{{ 'sportal.myAssignments' | t }}</a>
          <a routerLink="/portal/exams" routerLinkActive="active">{{ 'sportal.myExams' | t }}</a>
          <a routerLink="/portal/grades" routerLinkActive="active">{{ 'sportal.myGrades' | t }}</a>
        </nav>
        <div class="user-area">
          <app-notification-bell />
          <button class="lang" (click)="i18n.toggle()">{{ i18n.lang() === 'en' ? 'العربية' : 'English' }}</button>
          <span class="user-name">{{ auth.user()?.fullName }}</span>
          <button class="btn btn-outline" (click)="auth.logout()">{{ 'nav.signout' | t }}</button>
        </div>
      </header>
      <main class="content">
        <router-outlet />
      </main>
    </div>
  `,
  styles: `
    .pshell { min-height: 100dvh; }
    .topbar {
      display: flex; align-items: center; gap: 1.2rem;
      background: #101a30; color: #cbd5e8; padding: 0.7rem 1.4rem;
      flex-wrap: wrap;
    }
    .logo { font-size: 1.15rem; font-weight: 800; color: #fff; }
    .logo span { color: #7ea4f5; }
    nav { display: flex; gap: 0.3rem; flex: 1; flex-wrap: wrap; }
    nav a { color: #cbd5e8; padding: 0.4rem 0.8rem; border-radius: 8px; font-weight: 550; font-size: 0.93rem; }
    nav a:hover { background: rgba(255,255,255,0.07); }
    nav a.active { background: #2f6fed; color: #fff; }
    .user-area { display: flex; align-items: center; gap: 0.7rem; }
    .user-name { font-weight: 600; color: #fff; font-size: 0.9rem; }
    .lang { background: rgba(255,255,255,0.08); border: 0; color: #cbd5e8; border-radius: 8px; padding: 0.35rem 0.7rem; cursor: pointer; font-weight: 600; }
    .user-area .btn { color: #cbd5e8; border-color: #44526f; padding: 0.3rem 0.8rem; font-size: 0.85rem; }
    .content { padding: 1.5rem clamp(1rem, 4vw, 2.5rem); max-width: 950px; margin: 0 auto; }
  `,
})
export class PortalShell {
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18n);
}
