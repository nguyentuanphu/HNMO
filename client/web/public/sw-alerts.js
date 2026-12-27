"use strict";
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
    const targetUrl = (payload && typeof payload.url === 'string' && /^\/(?![\/\\])/.test(payload.url)) ? payload.url : '/home.html#schedule';
    const targetPath = targetUrl.split('#')[0];
    event.waitUntil(alertsSw.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(async (clients) => {
        for (const client of clients) {
            const win = client;
            let samePath = false;
            try {
                samePath = new URL(win.url).pathname === targetPath;
            }
            catch { }
            if (samePath && 'focus' in win && typeof win.focus === 'function') {
                await win.focus();
                if (typeof win.navigate === 'function' && !win.url.endsWith(targetUrl)) {
                    await win.navigate(targetUrl).catch(() => undefined);
                }
                return win;
            }
        }
        if (alertsSw.clients.openWindow)
            return alertsSw.clients.openWindow(targetUrl);
        return undefined;
    }));
});
