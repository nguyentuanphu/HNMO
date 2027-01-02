// Self-contained Daily Lucky Number widget for the website account page.
// Can be mounted by the account page without editing account.html/account script directly.

import type { LuckyNumberStatePayload } from './luckyNumberWindow.js';

export interface LuckyNumberWidgetCredentials {
  loginName: string;
  password: string;
  language?: 'en' | 'vi';
}

export function mountLuckyNumberWidget(
  container: HTMLElement,
  getCredentials: () => LuckyNumberWidgetCredentials | null,
): () => Promise<void> {
  const refresh = async (): Promise<void> => {
    const creds = getCredentials();
    if (!creds) {
      container.replaceChildren();
      return;
    }

    const vi = creds.language === 'vi';
    let res: Response;
    try {
      res = await fetch('/portal/lucky-number/account', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ loginName: creds.loginName, password: creds.password }),
      });
    } catch {
      container.hidden = true;
      container.replaceChildren();
      return;
    }
    if (!res.ok) {
      if (res.status === 403 || res.status === 404 || res.status === 503) {
        container.hidden = true;
        container.replaceChildren();
        return;
      }
      container.textContent = vi ? 'Con số may mắn hiện chưa sẵn sàng.' : 'Daily Lucky Number is unavailable.';
      return;
    }

    const data = (await res.json()) as LuckyNumberStatePayload;
    if (!data.enabled || !data.allowWebsite) {
      container.hidden = true;
      container.replaceChildren();
      return;
    }
    container.hidden = false;
    container.replaceChildren();

    const locale = vi ? 'vi-VN' : 'en-US';
    const cost = Math.max(0, Number(data.entryCostZen ?? 0));
    const formattedCost = cost.toLocaleString(locale);
    const feeText = cost > 0
      ? (vi ? `Phí: ${formattedCost} Zen (trừ từ nhân vật có nhiều Zen nhất)` : `Fee: ${formattedCost} Zen (paid by the character with the most Zen)`)
      : (vi ? 'Miễn phí' : 'Free');

    const heading = document.createElement('h3');
    heading.textContent = vi ? `Con số may mắn (${data.roundKey})` : `Daily Lucky Number (${data.roundKey})`;
    const info = document.createElement('p');
    info.textContent = vi
      ? `Khoảng ${data.minNumber}–${data.maxNumber} · ${feeText} · Đã chọn: ${data.myPicks.map((p) => `#${p.number}`).join(', ') || 'Chưa chọn'}`
      : `Range ${data.minNumber}–${data.maxNumber} · ${feeText} · Your picks: ${data.myPicks.map((p) => `#${p.number}`).join(', ') || 'None yet'}`;
    container.append(heading, info);

    if (data.event?.textEn || data.event?.textVi) {
      const notice = document.createElement('p');
      notice.textContent = vi ? (data.event.textVi ?? data.event.textEn ?? '') : (data.event.textEn ?? '');
      container.append(notice);
    }

    if (data.myPicks.length < data.maxPicksPerDay) {
      const form = document.createElement('form');
      const input = document.createElement('input');
      input.type = 'number';
      input.min = String(data.minNumber);
      input.max = String(data.maxNumber);
      const btn = document.createElement('button');
      btn.type = 'submit';
      btn.textContent = cost > 0
        ? (vi ? `Chọn số (${formattedCost} Zen)` : `Pick number (${formattedCost} Zen)`)
        : (vi ? 'Chọn số' : 'Pick number');
      const status = document.createElement('p');
      if (typeof status.setAttribute === 'function') status.setAttribute('role', 'status');
      form.addEventListener('submit', async (e) => {
        e.preventDefault();
        if (btn.disabled) return;
        const num = Number.parseInt(input.value, 10);
        if (Number.isNaN(num)) return;
        btn.disabled = true;
        status.textContent = '';
        try {
          const pickRes = await fetch('/portal/lucky-number/pick', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ loginName: creds.loginName, password: creds.password, number: num }),
          });
          const body = (await pickRes.json().catch(() => null)) as { messageEn?: string; messageVi?: string } | null;
          if (!pickRes.ok) {
            status.textContent = vi
              ? (body?.messageVi ?? body?.messageEn ?? 'Chưa thể chọn số lúc này.')
              : (body?.messageEn ?? 'Could not pick a number right now.');
            return;
          }
          await refresh();
        } finally {
          btn.disabled = false;
        }
      });
      form.append(input, btn, status);
      container.append(form);
    }
  };

  void refresh();
  return refresh;
}
