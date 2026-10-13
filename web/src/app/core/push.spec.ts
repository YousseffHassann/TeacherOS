import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { SwPush } from '@angular/service-worker';
import { Subject, defer, of } from 'rxjs';
import { AuthService } from './auth.service';
import { PushNotifications, subscribedWith } from './push';

/** base64url of the three bytes 1, 2, 3 — stands in for the server's VAPID public key. */
const SERVER_KEY = 'AQID';
const SERVER_KEY_BYTES = new Uint8Array([1, 2, 3]).buffer;
const ENDPOINT = 'https://fcm.googleapis.com/fcm/send/this-device';

function browserSubscription(endpoint = ENDPOINT, key: ArrayBuffer = SERVER_KEY_BYTES) {
  return {
    endpoint,
    options: { applicationServerKey: key },
    toJSON: () => ({ endpoint, keys: { p256dh: 'p', auth: 'a' } }),
    unsubscribe: vi.fn(async () => true),
  };
}
type BrowserSubscription = ReturnType<typeof browserSubscription>;

/** The slice of Angular's SwPush the service uses, backed by one mutable "browser" state. */
class FakeSwPush {
  isEnabled = true;
  current: BrowserSubscription | null = null;
  readonly subscription = defer(() => of(this.current));
  readonly notificationClicks = new Subject<unknown>();
  readonly messages = new Subject<unknown>();
  readonly requestSubscription = vi.fn(async (_: { serverPublicKey: string }) => {
    this.current = browserSubscription();
    return this.current;
  });
}

describe('PushNotifications', () => {
  let swPush: FakeSwPush;
  let http: HttpTestingController;

  /** Lets the sign-in effect run and every awaited step up to the next HTTP call finish. */
  async function settle(): Promise<void> {
    TestBed.tick();
    await new Promise((resolve) => setTimeout(resolve));
  }

  function signIn(): void {
    localStorage.setItem('teacheros.access', 'access');
    localStorage.setItem('teacheros.refresh', 'refresh');
    localStorage.setItem(
      'teacheros.user',
      JSON.stringify({ id: 'u1', fullName: 'Nour Ali', roles: ['Parent'] }),
    );
  }

  function setPermission(permission: NotificationPermission): void {
    vi.stubGlobal('Notification', { permission });
    vi.stubGlobal('PushManager', class {});
  }

  /** Starts the service and answers its config request. */
  async function start(
    config: { enabled: boolean; publicKey: string | null } = {
      enabled: true,
      publicKey: SERVER_KEY,
    },
  ) {
    const push = TestBed.inject(PushNotifications);
    push.start();
    await settle();
    http.expectOne((r) => r.url.endsWith('/notifications/push/config')).flush(config);
    await settle();
    return push;
  }

  beforeEach(() => {
    localStorage.clear();
    swPush = new FakeSwPush();
    setPermission('granted');
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(),
        provideRouter([
          { path: 'login', children: [] },
          { path: 'inbox', children: [] },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: SwPush, useValue: swPush },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('re-attaches an already subscribed device to whoever signs in', async () => {
    signIn();
    swPush.current = browserSubscription();
    const push = await start();

    const register = http.expectOne((r) => r.url.endsWith('/notifications/push/subscriptions'));
    expect(register.request.body).toEqual({ endpoint: ENDPOINT, keys: { p256dh: 'p', auth: 'a' } });
    register.flush(null);
    await settle();

    expect(push.state()).toBe('on');
    expect(swPush.requestSubscription).not.toHaveBeenCalled(); // no prompt: the browser already agreed
  });

  it('offers the switch when the device is not subscribed, and subscribes on request', async () => {
    signIn();
    const push = await start();
    expect(push.state()).toBe('off');

    const enabling = push.enable();
    await settle();
    expect(swPush.requestSubscription).toHaveBeenCalledWith({ serverPublicKey: SERVER_KEY });
    http.expectOne((r) => r.url.endsWith('/notifications/push/subscriptions')).flush(null);
    await enabling;

    expect(push.state()).toBe('on');
    expect(push.failed()).toBe(false);
  });

  it('reports a refused permission prompt as blocked, not as a failure to retry', async () => {
    signIn();
    const push = await start();
    swPush.requestSubscription.mockImplementationOnce(async () => {
      setPermission('denied');
      throw new Error('Registration failed - permission denied');
    });

    await push.enable();

    expect(push.state()).toBe('blocked');
    expect(push.failed()).toBe(false);
  });

  it('flags a failed attempt so the person can try again', async () => {
    signIn();
    const push = await start();

    const enabling = push.enable();
    await settle();
    http
      .expectOne((r) => r.url.endsWith('/notifications/push/subscriptions'))
      .flush(null, { status: 500, statusText: 'Server Error' });
    await enabling;

    expect(push.state()).toBe('off');
    expect(push.failed()).toBe(true);
  });

  it('stays hidden when the server has no push keys', async () => {
    signIn();
    swPush.current = browserSubscription();
    const push = await start({ enabled: false, publicKey: null });

    expect(push.state()).toBe('unavailable');
  });

  it('shows blocked when notifications were refused earlier', async () => {
    signIn();
    setPermission('denied');
    const push = await start();

    expect(push.state()).toBe('blocked');
  });

  it('tells an iPhone in a browser tab to install first', async () => {
    signIn();
    vi.stubGlobal('PushManager', undefined);
    delete (window as { PushManager?: unknown }).PushManager; // Safari tabs have no PushManager at all
    vi.spyOn(navigator, 'userAgent', 'get').mockReturnValue(
      'Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) AppleWebKit/605.1.15 Version/17.5 Mobile/15E148 Safari/604.1',
    );
    const push = await start();

    expect(push.state()).toBe('needs-install');
  });

  it('replaces a subscription made against a retired server key', async () => {
    signIn();
    const old = browserSubscription(
      'https://fcm.googleapis.com/fcm/send/old',
      new Uint8Array([9, 9, 9]).buffer,
    );
    swPush.current = old;
    const push = await start();

    expect(old.unsubscribe).toHaveBeenCalled();
    expect(swPush.requestSubscription).toHaveBeenCalledWith({ serverPublicKey: SERVER_KEY });
    const register = http.expectOne((r) => r.url.endsWith('/notifications/push/subscriptions'));
    expect(register.request.body.endpoint).toBe(ENDPOINT);
    register.flush(null);
    await settle();
    expect(push.state()).toBe('on');
  });

  it('detaches the device when the person signs out', async () => {
    signIn();
    swPush.current = browserSubscription();
    const push = await start();
    http.expectOne((r) => r.url.endsWith('/notifications/push/subscriptions')).flush(null);
    await settle();

    TestBed.inject(AuthService).logout();
    await settle();

    http.expectOne((r) => r.url.endsWith('/auth/logout')).flush(null);
    const detach = http.expectOne((r) => r.url.endsWith('/notifications/push/unsubscribe'));
    expect(detach.request.body).toEqual({ endpoint: ENDPOINT });
    detach.flush(null);
    expect(push.state()).toBe('unavailable');
    expect(swPush.current.unsubscribe).not.toHaveBeenCalled(); // kept for whoever signs in next
  });

  it('detaches a leftover subscription when the app opens signed out', async () => {
    // The session expired while the app was closed: nobody ran the sign-out path.
    swPush.current = browserSubscription();
    TestBed.inject(PushNotifications).start();
    await settle();

    http.expectOne((r) => r.url.endsWith('/notifications/push/unsubscribe')).flush(null);
  });

  it('turning off removes the device everywhere', async () => {
    signIn();
    const subscription = browserSubscription();
    swPush.current = subscription;
    const push = await start();
    http.expectOne((r) => r.url.endsWith('/notifications/push/subscriptions')).flush(null);
    await settle();

    await push.disable();

    http.expectOne((r) => r.url.endsWith('/notifications/push/unsubscribe')).flush(null);
    expect(subscription.unsubscribe).toHaveBeenCalled();
    expect(push.state()).toBe('off');
  });

  it('opens the inbox when a notification is tapped', async () => {
    signIn();
    await start();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);

    swPush.notificationClicks.next({ action: '', notification: {} });

    expect(navigate).toHaveBeenCalledWith('/inbox');
  });

  it('goes where the tapped notification points, as the worker would have opened it', async () => {
    signIn();
    await start();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const pointingAt = (url: string) => ({
      action: '',
      notification: { data: { onActionClick: { default: { operation: 'focusLastFocusedOrOpen', url } } } },
    });

    swPush.notificationClicks.next(pointingAt('/inbox?lesson=7c1f'));
    expect(navigate).toHaveBeenLastCalledWith('/inbox?lesson=7c1f');

    // Anything that is not the app's own tap target falls back to the inbox.
    swPush.notificationClicks.next(pointingAt('https://elsewhere.example/'));
    expect(navigate).toHaveBeenLastCalledWith('/inbox');
  });

  it('leaves a student in their exam when a notification is tapped mid-attempt', async () => {
    signIn();
    await start();
    const router = TestBed.inject(Router);
    vi.spyOn(router, 'url', 'get').mockReturnValue('/portal/exams/7c1f/take');
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

    swPush.notificationClicks.next({ action: '', notification: {} });

    expect(navigate).not.toHaveBeenCalled();
  });

  it('does nothing in a build without a service worker', async () => {
    signIn();
    swPush.isEnabled = false;
    const push = TestBed.inject(PushNotifications);
    push.start();
    await settle();

    expect(push.state()).toBe('unavailable');
  });
});

describe('subscribedWith', () => {
  it('compares the subscription key with the server key, ignoring base64 padding', () => {
    const subscription = browserSubscription() as unknown as PushSubscription;
    expect(subscribedWith(subscription, 'AQID')).toBe(true);
    expect(subscribedWith(subscription, 'AQID==')).toBe(true);
    expect(subscribedWith(subscription, 'BBBB')).toBe(false);
  });

  it('assumes a match when the browser does not expose the key', () => {
    const subscription = { options: { applicationServerKey: null } } as unknown as PushSubscription;
    expect(subscribedWith(subscription, 'AQID')).toBe(true);
  });
});
