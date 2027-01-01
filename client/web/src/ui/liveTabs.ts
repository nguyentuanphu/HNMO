// The tabs of the live view (i311). The arrow keys only move between the tabs, Enter or a click opens one: opening changes the
// address and may start the live picture, which nobody wants for every tab on the way.

import { ensureGameArt } from './gameArt.js';
import type { LiveLanguage } from './liveItemArt.js';

export interface LiveTab {
  id: string;
  en: string;
  vi: string;
  panel: HTMLElement;
}

export interface LiveTabs {
  root: HTMLElement;
  /** The tab which is shown; empty when none is available. */
  selected: () => string;
  /** Switches to <paramref name="id"/> when available without triggering user click side effects twice. */
  select: (id: string) => void;
  /** Shows only these tabs. The wanted tab comes back as soon as it is available again. */
  setAvailable: (ids: readonly string[]) => void;
  relabel: () => void;
}

export function createLiveTabs(options: {
  tabs: readonly LiveTab[];
  getLanguage: () => LiveLanguage;
  initial?: string;
  onChosen: (id: string) => void;
}): LiveTabs {
  ensureGameArt();
  const root = document.createElement('div');
  root.className = 'hnmo-live-tabs';
  const list = document.createElement('div');
  list.className = 'hnmo-live-tablist';
  list.setAttribute('role', 'tablist');
  root.append(list);

  let wanted = options.tabs.some(tab => tab.id === options.initial) ? options.initial! : options.tabs[0].id;
  let available: readonly string[] = [];
  let shown = '';
  const buttons = new Map<string, HTMLButtonElement>();

  const reveal = (button: HTMLElement) => {
    // Not scrollIntoView: it would also scroll the page.
    const start = button.offsetLeft - list.offsetLeft;
    const end = start + button.offsetWidth;
    if (start < list.scrollLeft) list.scrollLeft = start;
    else if (end > list.scrollLeft + list.clientWidth) list.scrollLeft = end - list.clientWidth;
  };
  const setTabStop = (id: string) => {
    for (const [other, button] of buttons) button.tabIndex = other === id ? 0 : -1;
  };
  const show = () => {
    shown = available.includes(wanted) ? wanted : available[0] ?? '';
    root.hidden = !shown;
    for (const tab of options.tabs) {
      const button = buttons.get(tab.id)!;
      const isShown = tab.id === shown;
      button.hidden = !available.includes(tab.id);
      button.setAttribute('aria-selected', String(isShown));
      button.classList.toggle('active', isShown);
      tab.panel.hidden = !isShown;
      if (isShown) reveal(button);
    }
    setTabStop(shown);
  };

  for (const tab of options.tabs) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'hnmo-tab';
    button.id = `hnmoLiveTab-${tab.id}`;
    button.setAttribute('role', 'tab');
    button.addEventListener('click', () => {
      wanted = tab.id;
      show();
      options.onChosen(tab.id);
    });
    buttons.set(tab.id, button);
    list.append(button);
    tab.panel.classList.add('hnmo-live-panel');
    tab.panel.setAttribute('role', 'tabpanel');
    tab.panel.setAttribute('aria-labelledby', button.id);
    root.append(tab.panel);
  }

  list.addEventListener('keydown', event => {
    const { key } = event as KeyboardEvent;
    const ids = options.tabs.map(tab => tab.id).filter(id => available.includes(id));
    const current = ids.findIndex(id => buttons.get(id) === document.activeElement);
    if (current < 0) return;
    const next = key === 'ArrowRight' ? (current + 1) % ids.length
      : key === 'ArrowLeft' ? (current - 1 + ids.length) % ids.length
        : key === 'Home' ? 0
          : key === 'End' ? ids.length - 1
            : -1;
    if (next < 0) return;
    event.preventDefault();
    const button = buttons.get(ids[next])!;
    setTabStop(ids[next]);
    button.focus({ preventScroll: true });
    reveal(button);
  });
  // Whoever comes back with the Tab key lands on the open tab.
  list.addEventListener('focusout', event => {
    const next = (event as FocusEvent).relatedTarget;
    if (![...buttons.values()].some(button => button === next)) setTabStop(shown);
  });

  const relabel = () => {
    const isVietnamese = options.getLanguage() === 'vi';
    list.setAttribute('aria-label', isVietnamese ? 'Các phần của nhân vật' : 'Parts of the character');
    for (const tab of options.tabs) buttons.get(tab.id)!.textContent = isVietnamese ? tab.vi : tab.en;
  };
  relabel();
  show();

  return {
    root,
    selected: () => shown,
    select(id) {
      const next = options.tabs.some(tab => tab.id === id) ? id : options.tabs[0].id;
      const resolved = available.includes(next) ? next : available[0] ?? '';
      if (next === wanted && shown === resolved) return;
      wanted = next;
      show();
    },
    setAvailable(ids) {
      if (ids.join() === available.join()) return;
      available = [...ids];
      show();
    },
    relabel,
  };
}
