import { loadGameName } from './gameName.js';
import { mountBuildPlanner } from './ui/buildPlannerPanel.js';
import type { PlannerLocale, PlannerRealmKey } from './ui/offlineBuildPlanner.js';

function detectInitialLocale(): PlannerLocale {
  try {
    const params = new URLSearchParams(window.location.search);
    const paramLang = params.get('lang') ?? params.get('l');
    if (paramLang === 'vi' || paramLang === 'en') return paramLang;
    const saved = localStorage.getItem('hnmo.lang') ?? localStorage.getItem('hnmo.accountLang');
    if (saved === 'vi') return 'vi';
  } catch {
    // ignore storage/query issues in restricted environments
  }
  return 'en';
}

function detectInitialRealm(): PlannerRealmKey | undefined {
  try {
    const params = new URLSearchParams(window.location.search);
    const realm = params.get('realm') ?? params.get('season');
    if (realm === 'classic' || realm === 's6' || realm === 's9' || realm === 'arena') return realm;
  } catch {
    // ignore
  }
  return undefined;
}

function detectInitialCode(): string | undefined {
  try {
    const params = new URLSearchParams(window.location.search);
    return params.get('code') ?? undefined;
  } catch {
    return undefined;
  }
}

async function discoverRunningSeasons(): Promise<PlannerRealmKey[]> {
  if (typeof fetch !== 'function') return [];
  try {
    const res = await fetch('/data/seasons.json', { cache: 'no-store' });
    if (!res.ok) return [];
    const data = (await res.json()) as Record<string, unknown> | null;
    if (!data || typeof data !== 'object') return [];
    const order: readonly PlannerRealmKey[] = ['s6', 's9', 'arena', 'classic'];
    const isActive = (v: unknown): boolean => {
      if (v === true) return true;
      if (!v || typeof v !== 'object') return false;
      const obj = v as Record<string, unknown>;
      return obj.enabled !== false && (typeof obj.connect === 'number' || typeof obj.port === 'number' || obj.enabled === true);
    };
    const running = order.filter((k) => {
      if (k === 's6') {
        const s6 = data.s6 ?? data.season6 ?? data.seasonSix;
        return s6 === undefined ? false : isActive(s6);
      }
      return isActive(data[k]);
    });
    return running;
  } catch {
    return [];
  }
}

void loadGameName();

const host = document.getElementById('buildPlannerHost');
if (host) {
  const initialLocale = detectInitialLocale();
  const handle = mountBuildPlanner(host, {
    initialLocale,
    initialRealm: detectInitialRealm(),
    deferInitialSync: true,
    initialCode: detectInitialCode(),
    onLocaleChange: (next) => {
      try {
        localStorage.setItem('hnmo.lang', next);
      } catch {
        // ignore
      }
      document.documentElement.lang = next;
    },
  });
  document.documentElement.lang = initialLocale;
  void discoverRunningSeasons().then((realms) => handle.setAvailableRealms(realms));
}
