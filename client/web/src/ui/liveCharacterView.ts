// My Account "Watch live" / "Xem live" phone-first spectator & OffLevel control panel (i311).

import { createLiveItemTile, formatLiveItemTitle, type LiveItemSnapshot, type LiveLanguage } from './liveItemArt.js';
import { mountLivePushAlertsControl, type LiveAlertKind } from './livePushAlerts.js';
import { createLiveSpectatorViewport, type SpectatorFrameState } from './liveSpectatorCanvas.js';

export interface LiveLootEntry {
  atIso: string;
  item: LiveItemSnapshot;
  pickedUp: boolean;
}

export interface LiveHistorySession {
  startedAtIso: string;
  endedAtIso?: string | null;
  season: string;
  characterName: string;
  durationMinutes: number;
  expGained: number;
  zenSpent: number;
}

export interface LiveCharacterStateSnapshot {
  enabled: boolean;
  beta?: boolean;
  season: string;
  characterName: string;
  isOffLevel: boolean;
  pickupEnabled: boolean;
  level: number;
  masterLevel?: number;
  resets: number;
  hp: number;
  maxHp: number;
  mp: number;
  maxMp: number;
  sd: number;
  maxSd: number;
  ag: number;
  maxAg: number;
  expPerHour: number;
  zen: number;
  zenRunwaySeconds: number | null;
  vapidPublicKey?: string | null;
  canControl?: boolean;
  canSpectate?: boolean;
  canPush?: boolean;
  frame: SpectatorFrameState;
  equipped: readonly LiveItemSnapshot[];
  inventory: readonly LiveItemSnapshot[];
  lootRing: readonly LiveLootEntry[];
  history30d: readonly LiveHistorySession[];
}

export interface LiveCharacterTransport {
  getLanguage: () => LiveLanguage;
  fetchState: (season?: string, characterName?: string) => Promise<LiveCharacterStateSnapshot | null>;
  sendSafeControl: (payload: {
    season: string;
    characterName: string;
    action: 'toggle_pickup' | 'return_to_town' | 'stop_offlevel';
    pickupEnabled?: boolean;
    confirmed?: boolean;
  }) => Promise<{ ok: boolean; errorCode?: string; messageEn?: string; messageVi?: string }>;
  subscribePush: (payload: {
    endpoint: string;
    p256dh: string;
    auth: string;
    language: LiveLanguage;
    kinds: LiveAlertKind[];
  }) => Promise<void>;
  unsubscribePush: (endpoint: string) => Promise<void>;
  confirmAction?: (text: string) => boolean;
}

/** Formats remaining OffLevel Zen runtime in clear EN/VI strings without inventing negative durations. */
export function formatZenRunway(seconds: number | null | undefined, lang: LiveLanguage): string {
  if (seconds === null || seconds === undefined || !Number.isFinite(seconds)) {
    return lang === 'vi' ? 'Chưa có ước tính' : 'Not available';
  }
  if (seconds <= 0) {
    return lang === 'vi' ? 'Đã hết Zen' : 'Depleted (0m)';
  }
  const totalMin = Math.floor(seconds / 60);
  const days = Math.floor(totalMin / 1440);
  const hours = Math.floor((totalMin % 1440) / 60);
  const mins = totalMin % 60;
  if (days > 0) return lang === 'vi' ? `~${days} ngày ${hours} giờ` : `~${days}d ${hours}h`;
  if (hours > 0) return lang === 'vi' ? `~${hours} giờ ${mins} phút` : `~${hours}h ${mins}m`;
  return lang === 'vi' ? `~${Math.max(1, mins)} phút` : `~${Math.max(1, mins)}m`;
}

export function mountLiveCharacterView(container: HTMLElement, transport: LiveCharacterTransport): {
  refresh: (season?: string, characterName?: string) => Promise<void>;
  setLanguage: (lang: LiveLanguage) => void;
  dispose: () => void;
} {
  let latest: LiveCharacterStateSnapshot | null = null;
  let statusMessage = '';
  let statusIsError = false;
  let inspectedItem: LiveItemSnapshot | null = null;

  const spectator = createLiveSpectatorViewport(transport.getLanguage());
  const pushHost = document.createElement('div');
  const pushCtrl = mountLivePushAlertsControl(pushHost, {
    getLanguage: transport.getLanguage,
    getVapidPublicKey: () => latest?.vapidPublicKey ?? '',
    subscribe: transport.subscribePush,
    unsubscribe: transport.unsubscribePush,
  });

  const render = () => {
    const lang = transport.getLanguage();
    const tx = (en: string, vi: string) => (lang === 'vi' ? vi : en);
    spectator.setLanguage(lang);
    container.replaceChildren();

    const header = document.createElement('div');
    header.className = 'gift-head';
    const heading = document.createElement('div');
    heading.className = 'hnmo-live-heading';
    const beta = document.createElement('span');
    beta.className = 'hnmo-beta-badge';
    beta.textContent = tx('Beta', 'Thử nghiệm');
    const summary = document.createElement('strong');
    summary.textContent = latest
      ? `${latest.characterName} · ${latest.season.toUpperCase()} · Lv.${latest.level}${latest.masterLevel ? `+M${latest.masterLevel}` : ''} · Reset ${latest.resets}`
      : tx('No active OffLevel / character stream selected', 'Chưa chọn nhân vật đang treo OffLevel / trực tuyến');
    heading.append(beta, summary);

    const refreshBtn = document.createElement('button');
    refreshBtn.type = 'button';
    refreshBtn.className = 'secondary';
    refreshBtn.textContent = tx('Refresh Live', 'Làm mới Live');
    refreshBtn.addEventListener('click', () => { void refresh(latest?.season, latest?.characterName); });
    header.append(heading, refreshBtn);
    container.append(header);

    if (!latest || !latest.enabled) {
      const note = document.createElement('p');
      note.textContent = tx(
        'Watch live is turned off or requires the Live Character View entitlement / VIP tier on this realm.',
        'Tính năng Xem trực tiếp hiện đang tắt hoặc yêu cầu gói Live Character View / cấp VIP trên máy chủ này.',
      );
      container.append(note);
      return;
    }

    // Vitals + Zen runway grid
    const vitals = document.createElement('div');
    vitals.className = 'hnmo-live-vitals';
    const bars: ReadonlyArray<[string, number, number, string]> = [
      ['HP', latest.hp, latest.maxHp, '#d9534f'],
      ['MP', latest.mp, latest.maxMp, '#428bca'],
      ['SD', latest.sd, latest.maxSd, '#e0a93b'],
      ['AG', latest.ag, latest.maxAg, '#8c6be6'],
    ];
    for (const [label, cur, max, col] of bars) {
      const card = document.createElement('div');
      card.className = 'hnmo-live-stat-card';
      const cap = document.createElement('div');
      cap.className = 'hnmo-live-stat-head';
      cap.innerHTML = '';
      const nm = document.createElement('span'); nm.textContent = label;
      const vl = document.createElement('strong'); vl.textContent = `${cur.toLocaleString()} / ${Math.max(1, max).toLocaleString()}`;
      cap.append(nm, vl);
      const track = document.createElement('div');
      track.className = 'hnmo-live-bar-track';
      const fill = document.createElement('div');
      fill.className = 'hnmo-live-bar-fill';
      fill.style.background = col;
      fill.style.width = `${Math.max(0, Math.min(100, Math.round((cur / Math.max(1, max)) * 100)))}%`;
      track.append(fill);
      card.append(cap, track);
      vitals.append(card);
    }

    const metrics = document.createElement('div');
    metrics.className = 'hnmo-live-metrics';
    const addMetric = (k: string, v: string) => {
      const box = document.createElement('div');
      box.className = 'coin';
      const st = document.createElement('strong'); st.textContent = v;
      const sp = document.createElement('span'); sp.textContent = k;
      box.append(st, sp);
      metrics.append(box);
    };
    addMetric(tx('EXP / hr', 'EXP / giờ'), latest.expPerHour.toLocaleString());
    addMetric('Zen', latest.zen.toLocaleString());
    addMetric(tx('Zen Runway', 'Thời gian còn Zen'), formatZenRunway(latest.zenRunwaySeconds, lang));
    container.append(vitals, metrics);

    // Safe OffLevel controls
    const ctrlWrap = document.createElement('div');
    ctrlWrap.className = 'account-actions hnmo-live-controls';
    const runControl = async (action: 'toggle_pickup' | 'return_to_town' | 'stop_offlevel', needsConfirm: boolean, confirmText: string) => {
      if (!latest) return;
      if (needsConfirm) {
        const askFn = transport.confirmAction ?? ((msg: string) => (typeof window !== 'undefined' && typeof window.confirm === 'function' ? window.confirm(msg) : true));
        if (!askFn(confirmText)) return;
      }
      const res = await transport.sendSafeControl({
        season: latest.season,
        characterName: latest.characterName,
        action,
        pickupEnabled: action === 'toggle_pickup' ? !latest.pickupEnabled : undefined,
        confirmed: needsConfirm,
      });
      statusIsError = !res.ok;
      statusMessage = res.ok
        ? tx('OffLevel command applied.', 'Đã thực thi lệnh OffLevel.')
        : ((lang === 'vi' ? res.messageVi || res.messageEn : res.messageEn) || res.errorCode || tx('Control refused.', 'Không thể thực hiện thao tác.'));
      await refresh(latest.season, latest.characterName);
    };

    const pickupBtn = document.createElement('button');
    pickupBtn.type = 'button';
    pickupBtn.className = 'secondary';
    pickupBtn.disabled = latest.canControl === false || !latest.isOffLevel;
    pickupBtn.textContent = latest.pickupEnabled
      ? tx('Auto Pickup: ON', 'Tự Nhặt Đồ: BẬT')
      : tx('Auto Pickup: OFF', 'Tự Nhặt Đồ: TẮT');
    pickupBtn.addEventListener('click', () => { void runControl('toggle_pickup', false, ''); });

    const townBtn = document.createElement('button');
    townBtn.type = 'button';
    townBtn.className = 'secondary';
    townBtn.disabled = latest.canControl === false || !latest.isOffLevel;
    townBtn.textContent = tx('Return to Town & Stop', 'Về Thành & Dừng OffLevel');
    townBtn.addEventListener('click', () => {
      void runControl(
        'return_to_town',
        true,
        tx('Warp character back to safe town and stop OffLevel?', 'Đưa nhân vật về thành an toàn và dừng treo OffLevel?'),
      );
    });

    const stopBtn = document.createElement('button');
    stopBtn.type = 'button';
    stopBtn.disabled = latest.canControl === false || !latest.isOffLevel;
    stopBtn.textContent = tx('Stop OffLevel', 'Dừng Treo OffLevel');
    stopBtn.addEventListener('click', () => {
      void runControl(
        'stop_offlevel',
        true,
        tx('Stop OffLevel session for this character now?', 'Dừng phiên treo OffLevel của nhân vật này ngay?'),
      );
    });

    ctrlWrap.append(pickupBtn, townBtn, stopBtn);
    container.append(ctrlWrap);

    if (statusMessage) {
      const st = document.createElement('p');
      st.className = statusIsError ? 'message error' : 'message ok';
      st.setAttribute('role', 'status');
      st.textContent = statusMessage;
      container.append(st);
    }

    // 2D / WebGL spectator viewport
    if (latest.canSpectate !== false) {
      spectator.updateFrame(latest.frame);
      container.append(spectator.root);
    }

    // Equipped + Inventory artwork with EN/VI inspection
    const gearSection = document.createElement('div');
    gearSection.className = 'hnmo-live-gear';
    const eqTitle = document.createElement('h3');
    eqTitle.textContent = tx('Equipped & Bag Artwork', 'Trang Bị & Túi Đồ');
    const tileGrid = document.createElement('div');
    tileGrid.className = 'hnmo-live-item-grid';
    const inspect = (it: LiveItemSnapshot) => {
      inspectedItem = it;
      render();
    };
    for (const it of [...latest.equipped, ...latest.inventory]) {
      tileGrid.append(createLiveItemTile(it, lang, { season: latest.season, onInspect: inspect }));
    }
    gearSection.append(eqTitle, tileGrid);

    if (inspectedItem) {
      const box = document.createElement('div');
      box.className = 'reset-card hnmo-live-inspect';
      const itemTitle = document.createElement('strong');
      itemTitle.textContent = formatLiveItemTitle(inspectedItem, lang);
      const pre = document.createElement('pre');
      pre.className = 'hnmo-live-tooltip-pre';
      pre.textContent = createLiveItemTile(inspectedItem, lang, { season: latest.season }).title;
      box.append(itemTitle, pre);
      gearSection.append(box);
    }
    container.append(gearSection);

    // 200-entry Loot Ring (latest 25 displayed cleanly on mobile)
    const lootSec = document.createElement('div');
    const lootTitle = document.createElement('h3');
    lootTitle.textContent = tx(`Recent Loot Log (${latest.lootRing.length})`, `Nhật Ký Nhặt Đồ (${latest.lootRing.length})`);
    lootSec.append(lootTitle);
    const lootList = document.createElement('ul');
    lootList.className = 'hnmo-live-loot-list';
    for (const entry of latest.lootRing.slice(0, 25)) {
      const li = document.createElement('li');
      const time = new Date(entry.atIso).toLocaleTimeString(lang === 'vi' ? 'vi-VN' : 'en-AU', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
      const status = entry.pickedUp ? tx('Picked', 'Đã nhặt') : tx('Dropped', 'Rơi');
      li.textContent = `${time} · [${status}] ${formatLiveItemTitle(entry.item, lang)}`;
      lootList.append(li);
    }
    if (!latest.lootRing.length) {
      const p = document.createElement('p');
      p.textContent = tx('No drops recorded yet in this session.', 'Chưa ghi nhận vật phẩm rơi trong phiên này.');
      lootSec.append(p);
    } else {
      lootSec.append(lootList);
    }
    container.append(lootSec);

    // 30-day Sydney History
    const histSec = document.createElement('div');
    const histTitle = document.createElement('h3');
    histTitle.textContent = tx(`30-Day OffLevel History (${latest.history30d.length})`, `Lịch Sử OffLevel 30 Ngày (${latest.history30d.length})`);
    histSec.append(histTitle);
    if (!latest.history30d.length) {
      const p = document.createElement('p');
      p.textContent = tx('No historical sessions recorded yet.', 'Chưa có lịch sử phiên treo máy nào.');
      histSec.append(p);
    } else {
      const scroll = document.createElement('div');
      scroll.className = 'account-scroll';
      const tbl = document.createElement('table');
      const thead = document.createElement('thead');
      const trH = document.createElement('tr');
      for (const col of [tx('Character', 'Nhân vật'), tx('Realm', 'Máy chủ'), tx('Duration', 'Thời lượng'), 'EXP', 'Zen']) {
        const th = document.createElement('th'); th.textContent = col; trH.append(th);
      }
      thead.append(trH);
      const tbody = document.createElement('tbody');
      for (const row of latest.history30d.slice(0, 30)) {
        const tr = document.createElement('tr');
        for (const val of [row.characterName, row.season.toUpperCase(), `${row.durationMinutes}m`, row.expGained.toLocaleString(), row.zenSpent.toLocaleString()]) {
          const td = document.createElement('td'); td.textContent = val; tr.append(td);
        }
        tbody.append(tr);
      }
      tbl.append(thead, tbody);
      scroll.append(tbl);
      histSec.append(scroll);
    }
    container.append(histSec);

    if (latest.canPush !== false) {
      pushCtrl.render();
      container.append(pushHost);
    }
  };

  const refresh = async (season?: string, characterName?: string) => {
    try {
      latest = await transport.fetchState(season, characterName);
    } catch {
      latest = null;
    }
    render();
  };

  return {
    refresh,
    setLanguage() {
      render();
    },
    dispose() {
      spectator.dispose();
    },
  };
}
