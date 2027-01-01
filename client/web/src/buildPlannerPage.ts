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

void loadGameName();

const host = document.getElementById('buildPlannerHost');
if (host) {
  const initialLocale = detectInitialLocale();
  const handle = mountBuildPlanner(host, {
    initialLocale,
    initialRealm: detectInitialRealm(),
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
  void handle;
}
