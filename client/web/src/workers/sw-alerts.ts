// Service Worker for HNMO Web Push event alerts (/sw-alerts.js).

interface PushAlertPayload {
  title?: string;
  body?: string;
  tag?: string;
  url?: string;
}

const alertsSw = self as unknown as ServiceWorkerGlobalScope;

alertsSw.addEventListener('push', (event: PushEvent) => {
  let data: Required<PushAlertPayload> = {
    title: 'HNMO Event Alert',
    body: '',
    tag: 'hnmo-event',
    url: '/home.html#schedule',
  };
  if (event.data) {
    try {
      const parsed = event.data.json() as Partial<PushAlertPayload> | null;
      if (parsed && typeof parsed === 'object') {
        data = { ...data, ...parsed };
      }
    } catch {
      const text = event.data.text();
      if (text) data.body = text;
    }
  }
  event.waitUntil(
    alertsSw.registration.showNotification(data.title || 'HNMO Event Alert', {
      body: data.body || '',
      tag: data.tag || 'hnmo-event',
      renotify: true,
      data: { url: data.url || '/home.html#schedule' },
    } as NotificationOptions),
  );
});

alertsSw.addEventListener('notificationclick', (event: NotificationEvent) => {
  event.notification.close();
  const payload = event.notification.data as { url?: string } | null | undefined;
  const targetUrl = (payload && typeof payload.url === 'string' && /^\/(?![\/\\])/.test(payload.url)) ? payload.url : '/home.html#schedule';
  const targetPath = targetUrl.split('#')[0];
  event.waitUntil(
    alertsSw.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(async (clients) => {
      for (const client of clients) {
        const win = client as WindowClient;
        let samePath = false;
        try { samePath = new URL(win.url).pathname === targetPath; } catch { /* ignore */ }
        if (samePath && 'focus' in win && typeof win.focus === 'function') {
          await win.focus();
          if (typeof win.navigate === 'function' && !win.url.endsWith(targetUrl)) {
            await win.navigate(targetUrl).catch(() => undefined);
          }
          return win;
        }
      }
      if (alertsSw.clients.openWindow) return alertsSw.clients.openWindow(targetUrl);
      return undefined;
    }),
  );
});
