// The shared frame of HNMO's own windows: the game's message box (gameArt.ts), with a title, a close button and a body.

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { ensureGameArt } from './gameArt.js';
import { syncOpenPanelState } from './rml.js';

/** The close button is a picture: its words are for screen readers and the mouse. */
function nameCloseButton(button: HTMLButtonElement): void {
  const name = () => {
    const text = currentLanguage() === 'vi' ? 'Đóng (Esc)' : 'Close (Esc)';
    button.title = text;
    button.setAttribute('aria-label', text);
  };
  name();
  onLanguageChange(name);
}

/** Shared modal frame wrapper for HNMO feature windows. */
export class HnmoModalPanel {
  readonly root: HTMLDivElement;
  readonly body: HTMLDivElement;
  private readonly titleEl: HTMLHeadingElement;
  /** These windows share one place on the screen: opening one closes the one before it, as on the desktop. */
  private static shown: HnmoModalPanel | null = null;
  private openState = false;
  private onCloseCallback?: () => void;

  constructor(id: string, title = '', onRender?: () => void) {
    ensureGameArt();
    this.root = document.createElement('div');
    this.root.className = 'hnmo-modal';
    this.root.id = id;
    this.root.hidden = true;
    this.root.setAttribute('role', 'dialog');

    const head = document.createElement('div');
    head.className = 'hnmo-modal-head';
    this.titleEl = document.createElement('h2');
    this.titleEl.className = 'hnmo-modal-title';
    this.titleEl.textContent = title;
    this.titleEl.id = `${id}-title`;
    this.root.setAttribute('aria-labelledby', this.titleEl.id);

    const closeBtn = document.createElement('button');
    closeBtn.type = 'button';
    closeBtn.className = 'hnmo-modal-close';
    closeBtn.textContent = '×';
    nameCloseButton(closeBtn);
    closeBtn.addEventListener('click', () => this.close());

    head.append(this.titleEl, closeBtn);
    this.body = document.createElement('div');
    this.body.className = 'hnmo-modal-body';
    this.root.append(head, this.body);
    document.body.append(this.root);

    window.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && this.openState) {
        event.preventDefault();
        this.close();
      }
    });

    if (onRender) {
      onLanguageChange(() => onRender());
    }
  }

  get isOpen(): boolean {
    return this.openState;
  }

  setTitle(title: string): void {
    this.titleEl.textContent = title;
  }

  onClose(callback: () => void): void {
    this.onCloseCallback = callback;
  }

  open(): void {
    if (HnmoModalPanel.shown !== this) HnmoModalPanel.shown?.close();
    HnmoModalPanel.shown = this;
    this.openState = true;
    this.root.hidden = false;
    syncOpenPanelState();
  }

  close(): void {
    if (!this.openState) return;
    this.openState = false;
    this.root.hidden = true;
    syncOpenPanelState();
    this.onCloseCallback?.();
  }
}

/** Lightweight overlay panel contract for interactive HNMO windows. */
export interface HnmoPanel {
  readonly backdrop: HTMLDivElement;
  readonly panel: HTMLDivElement;
  readonly titleEl: HTMLHeadingElement;
  readonly body: HTMLDivElement;
  open: () => void;
  close: () => void;
  isOpen: () => boolean;
  setTitle: (text: string) => void;
}

/** Creates an overlay dialog panel attached to document.body. */
export function createHnmoPanel(id: string, title: string, onClose?: () => void): HnmoPanel {
  ensureGameArt();
  const backdrop = document.createElement('div');
  backdrop.className = 'hnmo-panel-backdrop';
  backdrop.id = id;
  backdrop.hidden = true;

  const panel = document.createElement('div');
  panel.className = 'hnmo-panel';
  panel.setAttribute('role', 'dialog');
  panel.setAttribute('aria-modal', 'true');

  const head = document.createElement('div');
  head.className = 'hnmo-panel-head';

  const titleEl = document.createElement('h2');
  titleEl.className = 'hnmo-panel-title';
  titleEl.textContent = title;
  titleEl.id = `${id}-title`;
  panel.setAttribute('aria-labelledby', titleEl.id);

  const closeBtn = document.createElement('button');
  closeBtn.type = 'button';
  closeBtn.className = 'hnmo-panel-close';
  closeBtn.textContent = '×';
  nameCloseButton(closeBtn);

  const body = document.createElement('div');
  body.className = 'hnmo-panel-body';

  head.append(titleEl, closeBtn);
  panel.append(head, body);
  backdrop.append(panel);
  document.body.appendChild(backdrop);

  const close = () => {
    if (backdrop.hidden) return;
    backdrop.hidden = true;
    syncOpenPanelState();
    onClose?.();
  };

  closeBtn.addEventListener('click', close);
  backdrop.addEventListener('click', (e) => {
    if (e.target === backdrop) close();
  });
  window.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && !backdrop.hidden) {
      e.stopPropagation();
      close();
    }
  });

  return {
    backdrop,
    panel,
    titleEl,
    body,
    open: () => {
      backdrop.hidden = false;
      syncOpenPanelState();
    },
    close,
    isOpen: () => !backdrop.hidden,
    setTitle: (text: string) => { titleEl.textContent = text; },
  };
}
