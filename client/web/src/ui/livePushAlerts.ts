// Host-local Web Push opt-in & HTTPS environment check for Live Character View alerts (i311).
// Zero Hub runtime calls: uses the game host's own VAPID public key and /sw-alerts.js.

import { ensureGameArt } from './gameArt.js';
import type { LiveLanguage } from './liveItemArt.js';

export type LiveAlertKind =
  | 'Died'
  | 'PkKilled'
  | 'BagFull'
  | 'RareDrop'
  | 'Disconnected'
  | 'OfflineTimeEnding'
  | 'LevelUp'
  | 'PotionsLow'
  | 'VipEnding'
  | 'Stopped';

export const LIVE_ALERT_LABELS: Readonly<Record<LiveAlertKind, { en: string; vi: string }>> = {
  Died: { en: 'Character died', vi: 'Nhân vật tử vong' },
  PkKilled: { en: 'Killed by player (PK)', vi: 'Bị người chơi hạ gục (PK)' },
  BagFull: { en: 'Inventory bag full', vi: 'Túi đồ đã đầy' },
  RareDrop: { en: 'Rare / Excellent / Ancient / Jewel drop', vi: 'Nhặt đồ Hiếm / Hoàn Hảo / Thần / Ngọc' },
  Disconnected: { en: 'Offline levelling disconnected', vi: 'Mất kết nối phiên treo máy' },
  PotionsLow: { en: 'Few healing potions left', vi: 'Sắp hết bình máu' },
  OfflineTimeEnding: { en: 'Offline time ends soon (under 30 minutes)', vi: 'Sắp hết giờ treo máy (dưới 30 phút)' },
  VipEnding: { en: 'VIP ends soon (within a day)', vi: 'VIP sắp hết hạn (trong một ngày)' },
  LevelUp: { en: 'Character leveled up', vi: 'Nhân vật lên cấp' },
  Stopped: { en: 'Offline levelling stopped (out of Zen / error)', vi: 'Phiên treo máy đã dừng (hết Zen / lỗi)' },
};

const DEFAULT_ALERT_EVENTS: readonly LiveAlertKind[] = [
  'Died',
  'PkKilled',
  'BagFull',
  'RareDrop',
  'Disconnected',
  'PotionsLow',
  'OfflineTimeEnding',
  'VipEnding',
  'Stopped',
];

export function normalizeLiveAlertEvents(events: readonly string[] | null | undefined): LiveAlertKind[] {
  if (!events || !events.length) return [];
  const byLower = new Map<string, LiveAlertKind>();
  for (const key of Object.keys(LIVE_ALERT_LABELS) as LiveAlertKind[]) {
    byLower.set(key.toLowerCase(), key);
  }
  const out: LiveAlertKind[] = [];
  for (const raw of events) {
    const match = byLower.get(String(raw ?? '').trim().toLowerCase());
    if (match && !out.includes(match)) out.push(match);
  }
  return out;
}

export interface PushCapabilityReport {
  supported: boolean;
  reasonEn?: string;
  reasonVi?: string;
}

/** Checks HTTPS / secure-context requirement cleanly without throwing in SSR or plain HTTP LAN browsers. */
export function evaluateLivePushCapability(env: {
  isSecureContext?: boolean;
  hasServiceWorker?: boolean;
  hasPushManager?: boolean;
  hasNotification?: boolean;
} = {}): PushCapabilityReport {
  const secure = env.isSecureContext ?? (typeof window !== 'undefined' ? window.isSecureContext : false);
  const sw = env.hasServiceWorker ?? (typeof navigator !== 'undefined' && 'serviceWorker' in navigator && Boolean(navigator.serviceWorker));
  const pm = env.hasPushManager ?? (typeof window !== 'undefined' && 'PushManager' in window);
  const notif = env.hasNotification ?? (typeof window !== 'undefined' && 'Notification' in window);

  if (!secure) {
    return {
      supported: false,
      reasonEn: 'Browser push alerts and home-screen install require HTTPS (or localhost). Watching on this page works without it.',
      reasonVi: 'Thông báo đẩy trên trình duyệt và cài ra màn hình chính cần HTTPS (hoặc localhost). Xem trên trang này vẫn dùng được khi không có HTTPS.',
    };
  }
  if (!sw || !pm || !notif) {
    return {
      supported: false,
      reasonEn: 'This browser does not support Web Push notifications. Try Chrome, Edge, Firefox, or Safari 16.4+ added to Home Screen.',
      reasonVi: 'Trình duyệt này chưa hỗ trợ Web Push. Hãy dùng Chrome, Edge, Firefox hoặc Safari 16.4+ đã thêm vào Màn hình chính.',
    };
  }
  return { supported: true };
}

export function urlBase64ToUint8Array(base64String: string): Uint8Array {
  const padding = '='.repeat((4 - (base64String.length % 4)) % 4);
  const base64 = (base64String + padding).replace(/-/g, '+').replace(/_/g, '/');
  const raw = atob(base64);
  const out = new Uint8Array(raw.length);
  for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
  return out;
}

export function arrayBufferToBase64Url(buf: ArrayBuffer | null): string {
  if (!buf) return '';
  const bytes = new Uint8Array(buf);
  let bin = '';
  for (let i = 0; i < bytes.byteLength; i++) bin += String.fromCharCode(bytes[i]);
  return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

export interface LivePushMountOptions {
  getLanguage: () => LiveLanguage;
  getVapidPublicKey: () => string | null | undefined;
  /** Each season has its own key and a browser holds one key for a scope; the event alerts use "/sw-alerts/". */
  getSeason: () => string;
  subscribe: (payload: {
    endpoint: string;
    p256dh: string;
    auth: string;
    language: LiveLanguage;
    events: LiveAlertKind[];
  }) => Promise<void>;
  unsubscribe: (endpoint: string) => Promise<void>;
}

/** Mounts compact phone-first EN/VI Web Push opt-in controls for live character alerts. */
export function mountLivePushAlertsControl(container: HTMLElement, options: LivePushMountOptions): {
  render: () => void;
  setSelectedEvents: (events: readonly string[]) => void;
} {
  const scope = () => `/sw-alerts/live/${options.getSeason()}/`;
  const selected = new Set<LiveAlertKind>(DEFAULT_ALERT_EVENTS);
  let statusText = '';
  let statusIsError = false;
  let busy = false;

  const setSelectedEvents = (events: readonly string[]) => {
    const normalized = normalizeLiveAlertEvents(events);
    if (!normalized.length) return;
    selected.clear();
    for (const ev of normalized) selected.add(ev);
  };

  const render = () => {
    const lang = options.getLanguage();
    const tx = (en: string, vi: string) => (lang === 'vi' ? vi : en);
    container.replaceChildren();

    const wrap = document.createElement('div');
    wrap.className = 'hnmo-live-push';

    const title = document.createElement('h3');
    title.textContent = tx('Push alerts on the phone / in the browser', 'Thông báo đẩy về điện thoại / trình duyệt');
    wrap.append(title);

    const capability = evaluateLivePushCapability();
    const vapidKey = (options.getVapidPublicKey() ?? '').trim();
    if (!capability.supported) {
      const note = document.createElement('p');
      note.className = 'message';
      note.textContent = lang === 'vi' ? capability.reasonVi! : capability.reasonEn!;
      wrap.append(note);
      container.append(wrap);
      return;
    }

    if (!vapidKey) {
      const note = document.createElement('p');
      note.className = 'message';
      note.textContent = tx(
        'Host browser push key is not configured yet for Live View.',
        'Server chưa bật khóa Push trình duyệt cho Xem trực tiếp.',
      );
      wrap.append(note);
      container.append(wrap);
      return;
    }

    const checks = document.createElement('div');
    checks.className = 'hnmo-live-push-kinds';
    for (const kind of Object.keys(LIVE_ALERT_LABELS) as LiveAlertKind[]) {
      const lbl = document.createElement('label');
      const cb = document.createElement('input');
      cb.type = 'checkbox';
      cb.checked = selected.has(kind);
      cb.disabled = busy;
      cb.addEventListener('change', () => {
        if (cb.checked) selected.add(kind);
        else selected.delete(kind);
      });
      lbl.append(cb, document.createTextNode(lang === 'vi' ? LIVE_ALERT_LABELS[kind].vi : LIVE_ALERT_LABELS[kind].en));
      checks.append(lbl);
    }
    wrap.append(checks);

    const row = document.createElement('div');
    row.className = 'account-actions';

    ensureGameArt();
    const enableBtn = document.createElement('button');
    enableBtn.type = 'button';
    enableBtn.className = 'hnmo-btn hnmo-btn-primary';
    enableBtn.disabled = busy;
    enableBtn.textContent = tx('Turn on live alerts', 'Bật thông báo trực tiếp');
    enableBtn.addEventListener('click', async () => {
      if (busy) return;
      busy = true;
      render();
      try {
        const perm = await Notification.requestPermission();
        if (perm !== 'granted') {
          throw new Error(tx('Notification permission was declined.', 'Bạn chưa cấp quyền thông báo cho trình duyệt.'));
        }
        const reg = await navigator.serviceWorker.register('/sw-alerts.js', { scope: scope() });
        if (!reg.active) {
          const worker = reg.installing ?? reg.waiting;
          if (worker && worker.state !== 'activated') {
            await new Promise<void>((resolve) => {
              const onState = () => {
                if (worker.state === 'activated' || worker.state === 'redundant') {
                  worker.removeEventListener('statechange', onState);
                  resolve();
                }
              };
              worker.addEventListener('statechange', onState);
            });
          }
        }
        const appKey = urlBase64ToUint8Array(vapidKey);
        const keyBuffer = appKey.buffer.slice(appKey.byteOffset, appKey.byteOffset + appKey.byteLength) as ArrayBuffer;
        const sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: keyBuffer });
        const chosenEvents: LiveAlertKind[] = selected.size ? [...selected] : [...DEFAULT_ALERT_EVENTS];
        await options.subscribe({
          endpoint: sub.endpoint,
          p256dh: arrayBufferToBase64Url(sub.getKey('p256dh')),
          auth: arrayBufferToBase64Url(sub.getKey('auth')),
          language: lang,
          events: chosenEvents,
        });
        statusIsError = false;
        statusText = tx('Subscribed to live character alerts on this device.', 'Đã bật nhận thông báo nhân vật trực tiếp trên thiết bị này.');
      } catch (err) {
        statusIsError = true;
        statusText = err instanceof Error ? err.message : String(err);
      } finally {
        busy = false;
        render();
      }
    });

    const disableBtn = document.createElement('button');
    disableBtn.type = 'button';
    disableBtn.className = 'secondary hnmo-btn';
    disableBtn.disabled = busy;
    disableBtn.textContent = tx('Turn off alerts', 'Tắt thông báo');
    disableBtn.addEventListener('click', async () => {
      if (busy) return;
      busy = true;
      render();
      try {
        const reg = await navigator.serviceWorker.getRegistration(scope());
        const sub = reg ? await reg.pushManager.getSubscription() : null;
        if (sub) {
          // Only this character: others of the season use the same subscription of the browser.
          await options.unsubscribe(sub.endpoint);
        }
        statusIsError = false;
        statusText = tx('Unsubscribed from live character alerts.', 'Đã tắt thông báo nhân vật trên thiết bị này.');
      } catch (err) {
        statusIsError = true;
        statusText = err instanceof Error ? err.message : String(err);
      } finally {
        busy = false;
        render();
      }
    });

    row.append(enableBtn, disableBtn);
    wrap.append(row);

    if (statusText) {
      const msg = document.createElement('p');
      msg.className = statusIsError ? 'message error' : 'message ok';
      msg.setAttribute('role', 'status');
      msg.textContent = statusText;
      wrap.append(msg);
    }

    container.append(wrap);
  };

  render();
  return { render, setSelectedEvents };
}
