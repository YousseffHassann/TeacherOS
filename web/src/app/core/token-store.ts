import { Injectable } from '@angular/core';
import { UserSummary } from './models';

const ACCESS_KEY = 'teacheros.access';
const REFRESH_KEY = 'teacheros.refresh';
const USER_KEY = 'teacheros.user';

/** Single owner of token persistence so storage keys never leak across the app. */
@Injectable({ providedIn: 'root' })
export class TokenStore {
  get accessToken(): string | null {
    return localStorage.getItem(ACCESS_KEY);
  }

  get refreshToken(): string | null {
    return localStorage.getItem(REFRESH_KEY);
  }

  get user(): UserSummary | null {
    const raw = localStorage.getItem(USER_KEY);
    // Self-heal: a stale bundle once stored the literal "undefined", which made
    // JSON.parse throw during DI construction and broke the whole app at boot.
    if (!raw || raw === 'undefined' || raw === 'null') return null;
    try {
      return JSON.parse(raw) as UserSummary;
    } catch {
      this.clear();
      return null;
    }
  }

  save(accessToken: string, refreshToken: string, user: UserSummary): void {
    if (!accessToken || !refreshToken || !user) return; // never poison storage
    localStorage.setItem(ACCESS_KEY, accessToken);
    localStorage.setItem(REFRESH_KEY, refreshToken);
    localStorage.setItem(USER_KEY, JSON.stringify(user));
  }

  clear(): void {
    localStorage.removeItem(ACCESS_KEY);
    localStorage.removeItem(REFRESH_KEY);
    localStorage.removeItem(USER_KEY);
  }
}
