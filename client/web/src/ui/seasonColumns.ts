// The game's start screen after logging in: the servers of Season 6.3 worlds and of Season 9 worlds side by side
// (seasons plan, step 4), and the HNMO Arena's when it runs (a third column). Each server belongs to its world's season
// (the admin panel's Worlds page); a character stays in the season it was made in, so the character list that follows
// is that season's.

import type { SeasonKey } from '../dataRoot.js';
import { ensureGameArt } from './gameArt.js';
import { realmTexts, type RealmKey } from '../net/realmDiscovery.js';
import type { RealmColumnView } from '../net/realmServers.js';

/** A column of the start screen: a season's, or the Arena's (battles across servers and seasons). */
export type ColumnKey = SeasonKey | 'arena';

/** The columns, Season 6.3 first, each in the order the servers came in. */
export interface SeasonColumns<T> {
  s6: T[];
  s9: T[];
  classic: T[];
  arena: T[];
}

/** Splits servers into the columns; a server without a known season is Season 6.3's. */
export function groupBySeason<T>(servers: readonly T[], seasonOf: (server: T) => ColumnKey | undefined): SeasonColumns<T> {
  const columns: SeasonColumns<T> = { s6: [], s9: [], classic: [], arena: [] };
  for (const server of servers) {
    const key = seasonOf(server);
    columns[key === 's9' || key === 'arena' || key === 'classic' ? key : 's6'].push(server);
  }
  return columns;
}

/** The texts of the start screen, in English and Vietnamese. */
export function seasonColumnTexts(vi: boolean): { heading: Record<ColumnKey, string>; hint: Record<ColumnKey, string>; empty: string; title: string } {
  return vi
    ? {
      title: 'Chọn server',
      heading: { s6: 'Season 6.3', s9: 'Season 9', classic: 'Classic 0.97d', arena: 'Đấu trường' },
      hint: { s6: 'Thế giới Season 6.3', s9: 'Thế giới mới, nhiều bản đồ hơn', classic: '0.97d · 4 lớp nhân vật cổ điển', arena: 'Đấu giữa các server và season' },
      empty: 'Chưa có thế giới nào mở.',
    }
    : {
      title: 'Choose a server',
      heading: { s6: 'Season 6.3', s9: 'Season 9', classic: 'Classic 0.97d', arena: 'Arena' },
      hint: { s6: 'The Season 6.3 worlds', s9: 'The newer worlds, more maps', classic: '0.97d · 4 classic classes', arena: 'Battles across servers and seasons' },
      empty: 'No world open yet.',
    };
}

/** What the chooser reads from (net/realmServers.ts RealmServers). */
export interface ChooserSource<T> {
  servers(): readonly T[];
  realm(key: RealmKey): RealmColumnView;
  seasonSix?: () => RealmColumnView;
  subscribe(listener: () => void): () => void;
  retry(): void;
  pick(server: T): void;
}

interface ColumnParts {
  section: HTMLElement;
  note: HTMLElement;
  noteText: HTMLElement;
  retry: HTMLButtonElement;
  empty: HTMLElement;
  buttons: Map<string, { button: HTMLButtonElement; html: string; server: unknown }>;
}

/** The text of a realm column's note and whether it has a Retry button. */
export function realmNote(view: RealmColumnView, vi: boolean): { text: string; retry: boolean } {
  const texts = realmTexts(vi);
  if (view.state === 'loading') return { text: texts.checking, retry: false };
  if (view.state === 'unknown') return { text: texts.reason(view.reason), retry: true };
  if (view.state === 'active' && view.stale) return { text: `${texts.stale} ${texts.reason(view.reason)}`.trim(), retry: true };
  return { text: '', retry: false };
}

/**
 * Shows the servers in columns (two, three with the Arena); a click goes to `source.pick`. Each server is a `.choice`
 * button, Season 6.3's first, so "the first server" stays what it was before the columns. The columns follow the
 * source IN PLACE: a button that stays is the same element (focus and a click under way are kept), a realm that is still
 * being checked shows "Checking..." and an unknown one its reason with a Retry button. Returns the stop (late
 * updates after it do nothing).
 */
export function mountSeasonChooser<T>(
  container: HTMLElement,
  source: ChooserSource<T>,
  seasonOf: (server: T) => ColumnKey | undefined,
  idOf: (server: T) => string,
  describe: (server: T) => string,
  vi: boolean,
): () => void {
  const texts = seasonColumnTexts(vi);
  container.replaceChildren();
  container.classList.add('seasons');
  container.hidden = false;
  const title = document.createElement('p');
  title.className = 'seasons-title';
  title.textContent = texts.title;
  container.append(title);
  const parts = new Map<ColumnKey, ColumnParts>();
  let stopped = false;
  const partsOf = (key: ColumnKey): ColumnParts => {
    let existing = parts.get(key);
    if (existing) return existing;
    const section = document.createElement('section');
    section.className = `season-column season-${key}`;
    section.dataset.season = key;
    section.setAttribute('aria-label', texts.heading[key]);
    const heading = document.createElement('h2');
    heading.textContent = texts.heading[key];
    const hint = document.createElement('small');
    hint.textContent = texts.hint[key];
    heading.append(hint);
    const note = document.createElement('div');
    note.className = 'season-note';
    note.setAttribute('role', 'status');
    note.hidden = true;
    const noteText = document.createElement('span');
    ensureGameArt();
    const retry = document.createElement('button');
    retry.type = 'button';
    retry.className = 'season-retry hnmo-btn';
    retry.hidden = true;
    retry.addEventListener('click', () => { if (!stopped) source.retry(); });
    note.append(noteText, ' ', retry);
    const empty = document.createElement('p');
    empty.className = 'season-empty';
    empty.textContent = texts.empty;
    section.append(heading, note);
    existing = { section, note, noteText, retry, empty, buttons: new Map() };
    parts.set(key, existing);
    return existing;
  };
  const render = (): void => {
    if (stopped) return;
    const servers = source.servers();
    const columns = groupBySeason(servers, seasonOf);
    let previous: HTMLElement | null = title;
    for (const key of ['s6', 's9', 'classic', 'arena'] as const) {
      const realm: RealmColumnView | null = key === 's6' ? (source.seasonSix?.() ?? null) : source.realm(key);
      // A closed realm without servers has no column; a loading or unknown one does (it is not "closed").
      if (realm && realm.state === 'disabled' && !columns[key].length) { const gone = parts.get(key); if (gone) gone.section.remove(); continue; }
      const column = partsOf(key);
      if (column.section.previousElementSibling !== previous) previous?.after(column.section);
      previous = column.section;
      const vi2 = realmTexts(vi);
      const note = realm ? realmNote(realm, vi) : { text: '', retry: false };
      if (column.noteText.textContent !== note.text) column.noteText.textContent = note.text;
      column.note.hidden = !note.text;
      if (column.retry.hidden === note.retry) {
        if (!note.retry && document.activeElement === column.retry) column.buttons.values().next().value?.button.focus();
        column.retry.hidden = !note.retry;
      }
      if (column.retry.textContent !== vi2.retry) column.retry.textContent = vi2.retry;
      // The server buttons, kept in place when they stay.
      const wanted = new Map<string, T>();
      for (const server of columns[key]) wanted.set(idOf(server), server);
      for (const [id, entry] of column.buttons) if (!wanted.has(id)) { entry.button.remove(); column.buttons.delete(id); }
      let before: Element = column.note;
      for (const [id, server] of wanted) {
        let entry = column.buttons.get(id);
        if (!entry) {
          const button = document.createElement('button');
          button.type = 'button';
          button.className = 'choice hnmo-btn';
          const created = { button, html: '', server: server as unknown };
          button.addEventListener('click', () => { if (!stopped) source.pick(created.server as T); });
          column.buttons.set(id, created);
          entry = created;
        }
        entry.server = server;
        const html = describe(server);
        if (entry.html !== html) { entry.html = html; entry.button.innerHTML = html; }
        if (before.nextElementSibling !== entry.button) before.after(entry.button);
        before = entry.button;
      }
      // "No world open yet" only where nothing is still to come.
      const showEmpty = !wanted.size && (!realm || realm.state === 'disabled' || (realm.state === 'active' && !realm.stale));
      if (showEmpty) { if (!column.empty.isConnected) before.after(column.empty); } else column.empty.remove();
    }
  };
  const unsubscribe = source.subscribe(render);
  render();
  return () => { stopped = true; unsubscribe(); };
}
