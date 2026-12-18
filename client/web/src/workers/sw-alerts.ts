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
  const targetUrl = (payload && payload.url) || '/home.html#schedule';
  event.waitUntil(
    alertsSw.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((clients) => {
      for (const client of clients) {
        if ('focus' in client && typeof (client as WindowClient).focus === 'function') {
          return (client as WindowClient).focus();
        }
      }
      if (alertsSw.clients.openWindow) return alertsSw.clients.openWindow(targetUrl);
      return undefined;
    }),
  );
});
