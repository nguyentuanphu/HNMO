"use strict";
// Service Worker for HNMO Web Push event alerts (/sw-alerts.js).
const alertsSw = self;
alertsSw.addEventListener('push', (event) => {
    let data = {
        title: 'HNMO Event Alert',
        body: '',
        tag: 'hnmo-event',
        url: '/home.html#schedule',
    };
    if (event.data) {
        try {
            const parsed = event.data.json();
            if (parsed && typeof parsed === 'object') {
                data = { ...data, ...parsed };
            }
        }
        catch {
            const text = event.data.text();
            if (text)
                data.body = text;
        }
    }
    event.waitUntil(alertsSw.registration.showNotification(data.title || 'HNMO Event Alert', {
        body: data.body || '',
        tag: data.tag || 'hnmo-event',
        renotify: true,
        data: { url: data.url || '/home.html#schedule' },
    }));
});
alertsSw.addEventListener('notificationclick', (event) => {
    event.notification.close();
    const payload = event.notification.data;
    const targetUrl = (payload && payload.url) || '/home.html#schedule';
    event.waitUntil(alertsSw.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((clients) => {
        for (const client of clients) {
            if ('focus' in client && typeof client.focus === 'function') {
                return client.focus();
            }
        }
        if (alertsSw.clients.openWindow)
            return alertsSw.clients.openWindow(targetUrl);
        return undefined;
    }));
});
