import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { environment } from '../../environments/environment';
import { AssistantHub } from './assistant-hub';
import { ChatHub } from './chat-hub';
import { DocumentProcessingHub } from './document-processing-hub';
import { AuthResponse, TelegramLinkCode, TelegramStatus, UserSummary } from './models';
import { TokenStore } from './token-store';
import { I18n } from './i18n';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly store = inject(TokenStore);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);
  private readonly assistantHub = inject(AssistantHub);
  private readonly documentHub = inject(DocumentProcessingHub);
  private readonly chatHub = inject(ChatHub);

  private readonly userSignal = signal<UserSummary | null>(this.store.user);

  readonly user = this.userSignal.asReadonly();
  readonly isAuthenticated = computed(() => this.userSignal() !== null);
  /** True when the account was provisioned with a temporary password and must change it. */
  readonly mustChangePassword = computed(() => this.userSignal()?.mustChangePassword === true);
  /** The current user's name in the active UI language, falling back to English. */
  readonly displayName = computed(() => {
    const user = this.userSignal();
    if (!user) return '';
    return this.i18n.lang() === 'ar' && user.fullNameAr ? user.fullNameAr : user.fullName;
  });

  login(email: string, password: string): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${environment.apiUrl}/auth/login`, { email, password })
      .pipe(tap((response) => this.persist(response)));
  }

  /** Registration awaits platform-admin approval — no session is created. */
  register(payload: {
    firstName: string;
    lastName: string;
    firstNameAr: string;
    lastNameAr: string;
    email: string;
    password: string;
    tenantName: string;
    tenantNameAr: string;
  }): Observable<{ pendingApproval: boolean }> {
    return this.http.post<{ pendingApproval: boolean }>(`${environment.apiUrl}/auth/register`, payload);
  }

  refresh(): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${environment.apiUrl}/auth/refresh`, {
        refreshToken: this.store.refreshToken,
      })
      .pipe(tap((response) => this.persist(response)));
  }

  logout(): void {
    const refreshToken = this.store.refreshToken;
    if (refreshToken) {
      // Best-effort server-side revocation; local state is cleared regardless.
      this.http.post(`${environment.apiUrl}/auth/logout`, { refreshToken }).subscribe();
    }
    this.store.clear();
    this.userSignal.set(null);
    // SignalR sockets authenticated as this user must not survive into the next
    // session — a stale connection would keep receiving the OLD user's pushes.
    void this.assistantHub.stop();
    void this.documentHub.stop();
    void this.chatHub.stop();
    void this.router.navigateByUrl('/login');
  }

  forgotPassword(email: string): Observable<void> {
    return this.http.post<void>(`${environment.apiUrl}/auth/forgot-password`, { email });
  }

  resetPassword(payload: {
    token?: string | null;
    email?: string | null;
    code?: string | null;
    newPassword: string;
  }): Observable<void> {
    return this.http.post<void>(`${environment.apiUrl}/auth/reset-password`, payload);
  }

  changePassword(currentPassword: string, newPassword: string): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${environment.apiUrl}/auth/change-password`, { currentPassword, newPassword })
      .pipe(tap((response) => this.persist(response))); // server rotates all tokens
  }

  changeEmail(newEmail: string, currentPassword: string): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${environment.apiUrl}/auth/change-email`, { newEmail, currentPassword })
      .pipe(tap((response) => this.persist(response))); // fresh tokens carry the new email
  }

  telegramStatus(): Observable<TelegramStatus> {
    return this.http.get<TelegramStatus>(`${environment.apiUrl}/auth/telegram`);
  }

  telegramLinkCode(): Observable<TelegramLinkCode> {
    return this.http.post<TelegramLinkCode>(`${environment.apiUrl}/auth/telegram/link-code`, {});
  }

  telegramUnlink(): Observable<void> {
    return this.http.delete<void>(`${environment.apiUrl}/auth/telegram`);
  }

  hasRole(...roles: string[]): boolean {
    const user = this.userSignal();
    return !!user && roles.some((role) => user.roles.includes(role));
  }

  /** Landing page by role: staff → teacher app, students → portal, parents → family view. */
  homeUrl(): string {
    if (this.hasRole('Teacher', 'CenterAdmin', 'PlatformAdmin')) return '/dashboard';
    if (this.hasRole('Student')) return '/portal';
    if (this.hasRole('Parent')) return '/family';
    return '/login';
  }

  /** Role-appropriate notification inbox — the same page, mounted under each shell. */
  notificationsUrl(): string {
    if (this.hasRole('Student')) return '/portal/notifications';
    if (this.hasRole('Parent')) return '/family/notifications';
    return '/notifications';
  }

  /** Role-appropriate chat: the staff's shared inbox, or a student's/parent's own thread. */
  messagesUrl(): string {
    if (this.hasRole('Student')) return '/portal/messages';
    if (this.hasRole('Parent')) return '/family/messages';
    return '/messages';
  }

  /** Role-appropriate account settings page (holds the change-password form). */
  settingsUrl(): string {
    if (this.hasRole('Student')) return '/portal/settings';
    if (this.hasRole('Parent')) return '/family/settings';
    return '/settings';
  }

  private persist(response: AuthResponse): void {
    this.store.save(response.accessToken, response.refreshToken, response.user);
    this.userSignal.set(response.user);
  }
}
