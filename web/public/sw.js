// The app's service worker: Angular's (offline cache, updates, showing pushed notifications)
// plus the one thing it does not do — the number on the installed app's icon, like a native
// messenger's. Registered in app.config.ts; production builds only.
importScripts('./ngsw-worker.js');

// Every push carries the recipient's unread total (notifications + chat messages) next to the
// notification Angular's worker shows. Setting it here is what updates the icon while the app
// is closed; while it is open, core/app-badge.ts keeps it in step as things are read.
self.addEventListener('push', (event) => {
  const count = appBadgeOf(event);
  if (count === null || !('setAppBadge' in self.navigator)) return;
  event.waitUntil(
    (count > 0 ? self.navigator.setAppBadge(count) : self.navigator.clearAppBadge())
      // Not an installed app, or the browser says no: the notification itself still shows.
      .catch(() => undefined),
  );
});

/** @returns {number | null} */
function appBadgeOf(event) {
  try {
    const count = event.data?.json().appBadge;
    return Number.isInteger(count) && count >= 0 ? count : null;
  } catch {
    return null;
  }
}
