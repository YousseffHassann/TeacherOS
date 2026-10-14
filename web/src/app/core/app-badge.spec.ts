import { provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AppBadge } from './app-badge';
import { AuthService } from './auth.service';
import { ChatUnread } from './chat-unread';
import { NotificationUnread } from './notification-unread';

describe('AppBadge', () => {
  const user = signal<{ id: string } | null>({ id: 'u1' });
  const chat = signal(0);
  const notifications = signal(0);
  let setAppBadge: ReturnType<typeof vi.fn>;
  let clearAppBadge: ReturnType<typeof vi.fn>;

  /** An installed app's navigator (the test DOM has no Badging API of its own). */
  function installed(): void {
    setAppBadge = vi.fn(async () => undefined);
    clearAppBadge = vi.fn(async () => undefined);
    Object.assign(navigator, { setAppBadge, clearAppBadge });
  }

  beforeEach(() => {
    user.set({ id: 'u1' });
    chat.set(0);
    notifications.set(0);
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        { provide: AuthService, useValue: { user } },
        { provide: ChatUnread, useValue: { count: chat } },
        { provide: NotificationUnread, useValue: { count: notifications } },
      ],
    });
  });

  afterEach(() => {
    const badging = navigator as unknown as Record<string, unknown>;
    delete badging['setAppBadge'];
    delete badging['clearAppBadge'];
  });

  it('shows unread notifications plus unread chat messages on the icon, and follows them', () => {
    installed();
    chat.set(2);
    notifications.set(3);
    TestBed.inject(AppBadge).start();
    TestBed.tick();
    expect(setAppBadge).toHaveBeenLastCalledWith(5);

    chat.set(0); // the thread was read
    TestBed.tick();
    expect(setAppBadge).toHaveBeenLastCalledWith(3);

    notifications.set(0);
    TestBed.tick();
    expect(clearAppBadge).toHaveBeenCalled();
  });

  it('clears the icon at sign-out, so the next person on the phone never sees the count', () => {
    installed();
    chat.set(4);
    TestBed.inject(AppBadge).start();
    TestBed.tick();

    user.set(null);
    TestBed.tick();
    expect(clearAppBadge).toHaveBeenCalled();
  });

  it('does nothing where there is no app icon to badge', () => {
    chat.set(4);
    expect(() => {
      TestBed.inject(AppBadge).start();
      TestBed.tick();
    }).not.toThrow();
  });
});
