// A small status bar over the server choice (World 74 window and plain list alike): for each optional realm that is
// still being checked, unknown, or shown from an older answer, one line with the reason and a Retry button. It updates
// in place (the Retry button stays the same element), and a late update after dispose does nothing.

import { REALM_KEYS, realmTexts, type RealmKey } from '../net/realmDiscovery.js';
import type { RealmColumnView } from '../net/realmServers.js';
import { realmNote } from './seasonColumns.js';
import { ensureGameArt, gameArtStyle, gameButtonLook } from './gameArt.js';

export interface RealmBarSource {
  realm(key: RealmKey): RealmColumnView;
  subscribe(listener: () => void): () => void;
  retry(): void;
}

/** The name of a realm in the bar. */
export function realmName(key: RealmKey, vi: boolean): string {
  if (key === 's9') return 'Season 9';
  if (key === 'classic') return vi ? 'Cổ điển 0.97d' : 'Classic 0.97d';
  return vi ? 'Đấu trường' : 'Arena';
}

export function mountRealmBar(source: RealmBarSource, vi: boolean, parent: HTMLElement = document.body): () => void {
  const bar = document.createElement('div');
  bar.id = 'realmStatus';
  bar.className = 'hnmo-realm-status';
  bar.setAttribute('role', 'status');
  bar.setAttribute('aria-live', 'polite');
  Object.assign(bar.style, {
    position: 'fixed', top: '10px', left: '50%', transform: 'translateX(-50%)', zIndex: '40', display: 'grid', gap: '4px',
    maxWidth: 'min(92vw, 560px)', padding: '8px 12px', color: '#e6e8ef',
    font: '13px system-ui, sans-serif', textAlign: 'center',
  });
  ensureGameArt();
  const barArt = gameArtStyle(`
    .hnmo-realm-status { background: transparent; decorator: tiled-box(hnmo-frame-tl, hnmo-frame-t, hnmo-frame-tr, hnmo-frame-l, hnmo-frame-c, hnmo-frame-r, hnmo-frame-bl, hnmo-frame-b, hnmo-frame-br) padding-box, image(hnmo-back cover left top) content-box; }
    ${gameButtonLook('#realmRetry')}
  `);
  bar.append(barArt);
  const lines = new Map<RealmKey, { line: HTMLElement; text: HTMLElement }>();
  const retry = document.createElement('button');
  retry.type = 'button';
  retry.id = 'realmRetry';
  retry.className = 'hnmo-btn';
  retry.textContent = realmTexts(vi).retry;
  let stopped = false;
  retry.addEventListener('click', () => { if (!stopped) source.retry(); });
  const render = (): void => {
    if (stopped) return;
    let needsRetry = false;
    for (const key of REALM_KEYS) {
      const note = realmNote(source.realm(key), vi);
      let entry = lines.get(key);
      if (!entry) {
        const line = document.createElement('div');
        line.dataset.realm = key;
        const text = document.createElement('span');
        line.append(text);
        entry = { line, text };
        lines.set(key, entry);
        bar.insertBefore(line, retry.isConnected ? retry : null);
      }
      const shown = note.text ? `${realmName(key, vi)}: ${note.text}` : '';
      if (entry.text.textContent !== shown) entry.text.textContent = shown;
      entry.line.hidden = !shown;
      needsRetry ||= note.retry;
    }
    if (!retry.isConnected) bar.append(retry);
    if (retry.hidden === needsRetry) {
      if (!needsRetry && document.activeElement === retry) retry.blur();
      retry.hidden = !needsRetry;
    }
    bar.hidden = [...lines.values()].every((entry) => entry.line.hidden);
  };
  parent.append(bar);
  const unsubscribe = source.subscribe(render);
  render();
  return () => { stopped = true; unsubscribe(); bar.remove(); };
}
