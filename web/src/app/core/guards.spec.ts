import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { authGuard, inboxGuard } from './guards';

describe('inboxGuard', () => {
  function signInAs(role: string): void {
    localStorage.setItem('teacheros.access', 'access');
    localStorage.setItem('teacheros.refresh', 'refresh');
    localStorage.setItem(
      'teacheros.user',
      JSON.stringify({ id: 'u1', fullName: 'Nour Ali', roles: [role] }),
    );
  }

  /** Follows a tapped notification's address through the guards to where it ends up. */
  async function landingOf(url: string): Promise<string> {
    const router = TestBed.inject(Router);
    await router.navigateByUrl(url);
    return router.url;
  }

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideRouter([
          { path: 'inbox', canActivate: [authGuard, inboxGuard], children: [] },
          { path: 'login', children: [] },
          { path: 'notifications', children: [] },
          { path: 'portal/notifications', children: [] },
          { path: 'portal/lessons/:id', children: [] },
          { path: 'lessons/:id', children: [] },
          { path: 'family/notifications', children: [] },
          { path: 'messages', children: [] },
          { path: 'portal/messages', children: [] },
          { path: 'family/messages', children: [] },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
  });

  it('forwards a tap to the inbox under the account’s own shell', async () => {
    signInAs('Parent');

    expect(await landingOf('/inbox')).toBe('/family/notifications');
  });

  it('takes a student straight into the lesson a live-lesson alert names', async () => {
    signInAs('Student');

    expect(await landingOf('/inbox?lesson=7c1f')).toBe('/portal/lessons/7c1f');
  });

  it('keeps a parent in their inbox for the same alert — they have no lesson page', async () => {
    signInAs('Parent');

    expect(await landingOf('/inbox?lesson=7c1f')).toBe('/family/notifications');
  });

  it('opens the discussion a comment alert is about on the student’s lesson page', async () => {
    signInAs('Student');

    expect(await landingOf('/inbox?comments=7c1f')).toBe('/portal/lessons/7c1f#comments');
  });

  it('opens the same discussion on the staff lesson page for a teacher', async () => {
    signInAs('Teacher');

    expect(await landingOf('/inbox?comments=7c1f')).toBe('/lessons/7c1f#comments');
  });

  it('keeps a parent in their inbox for a comment alert — they have no lesson page', async () => {
    signInAs('Parent');

    expect(await landingOf('/inbox?comments=7c1f')).toBe('/family/notifications');
  });

  it('opens the very thread a chat alert is about in the staff’s shared inbox', async () => {
    signInAs('Teacher');

    expect(await landingOf('/inbox?chat=c42')).toBe('/messages?conversation=c42');
  });

  it('opens a student’s own chat for a chat alert — it is their only thread', async () => {
    signInAs('Student');

    expect(await landingOf('/inbox?chat=c42')).toBe('/portal/messages');
  });

  it('opens a parent’s own chat for a chat alert', async () => {
    signInAs('Parent');

    expect(await landingOf('/inbox?chat=c42')).toBe('/family/messages');
  });

  it('remembers the lesson across the sign-in of someone who was signed out', async () => {
    expect(await landingOf('/inbox?lesson=7c1f')).toBe(
      '/login?returnUrl=%2Finbox%3Flesson%3D7c1f',
    );
  });
});
