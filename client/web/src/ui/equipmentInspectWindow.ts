// Read-only Equipment Inspect modal wired to HnmoModalPanel and /portal/inspect.
// Fail-closed when inspect_equipment is OFF (default false).

import { currentSeason } from '../dataRoot.js';
import { realmFeatures } from '../game/seasonNineClient.js';
import { currentLanguage } from '../i18n.js';
import {
  buildEquipmentInspectModal,
  isInspectFeatureVisible,
  parseInspectCommand,
  type EquipmentInspectModalView,
  type InspectApiResponse,
} from './equipmentInspectModal.js';
import { HnmoModalPanel } from './hnmoPanel.js';

export interface EquipmentInspectWindowOptions {
  fetchInspect?: (targetName: string, realm: string, lang: 'en' | 'vi') => Promise<InspectApiResponse>;
  setPrivacy?: (hideEquipment: boolean, realm: string) => Promise<boolean>;
  realmKey?: () => string;
  message?: (text: string) => void;
}

function el<K extends keyof HTMLElementTagNameMap>(
  tag: K,
  text?: string,
  className?: string,
): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

export class EquipmentInspectWindow {
  private readonly panel: HnmoModalPanel;
  private view: EquipmentInspectModalView | null = null;
  private hideMyEquipment = false;

  constructor(private readonly options: EquipmentInspectWindowOptions = {}) {
    this.panel = new HnmoModalPanel('hnmoEquipmentInspect', '', () => this.render());
  }

  get isOpen(): boolean {
    return this.panel.isOpen;
  }

  close(): void {
    this.panel.close();
  }

  /** Intercepts `/inspect <Name>` chat lines; returns true if handled. */
  async handleChatLine(rawLine: string): Promise<boolean> {
    const target = parseInspectCommand(rawLine);
    if (!target) return false;
    await this.openForTarget(target);
    return true;
  }

  async openForTarget(targetName: string): Promise<boolean> {
    const lang: 'en' | 'vi' = currentLanguage() === 'vi' ? 'vi' : 'en';
    const enabled = isInspectFeatureVisible(realmFeatures().inspectEquipment);
    if (!enabled) {
      this.options.message?.(
        lang === 'vi' ? 'Tính năng xem trang bị đang tắt.' : 'Equipment inspect is currently disabled.',
      );
      return false;
    }

    const realm = this.options.realmKey?.() ?? currentSeason();
    let response: InspectApiResponse;
    try {
      if (this.options.fetchInspect) {
        response = await this.options.fetchInspect(targetName, realm, lang);
      } else {
        const url = `/portal/inspect?realm=${encodeURIComponent(realm)}&target=${encodeURIComponent(targetName)}&lang=${lang}`;
        const res = await fetch(url, { credentials: 'include', cache: 'no-store' });
        response = (await res.json()) as InspectApiResponse;
      }
    } catch {
      response = {
        schemaVersion: 1,
        status: 'not_found',
        message: null,
        character: null,
        slots: [],
      };
    }

    this.view = buildEquipmentInspectModal(true, response, lang, currentSeason());
    if (!this.view.visible) {
      return false;
    }
    this.panel.open();
    this.render();
    return true;
  }

  private render(): void {
    const body = this.panel.body;
    body.innerHTML = '';
    const lang: 'en' | 'vi' = currentLanguage() === 'vi' ? 'vi' : 'en';
    const view = this.view;
    if (!view || !view.visible) {
      this.panel.close();
      return;
    }

    this.panel.setTitle(view.title);

    if (view.message) {
      body.appendChild(el('p', view.message, 'hnmo-inspect-status'));
    }

    if (view.characterHeader) {
      const h = view.characterHeader;
      const summary = `${h.name} · ${h.classLabel} · Lv.${h.level} · R.${h.resetCount}`
        + (h.guildName ? ` · ${h.guildName}` : '');
      body.appendChild(el('div', summary, 'hnmo-inspect-header'));
    }

    if (view.slots.length > 0) {
      const grid = el('div', undefined, 'hnmo-inspect-grid');
      for (const slot of view.slots) {
        const card = el('div', undefined, 'hnmo-inspect-slot');
        card.appendChild(el('div', slot.label, 'hnmo-inspect-slot-label'));
        if (slot.item) {
          const itemName = lang === 'vi' ? slot.item.itemName.vi : slot.item.itemName.en;
          const plus = slot.item.upgradeLevel > 0 ? ` +${slot.item.upgradeLevel}` : '';
          card.appendChild(el('div', `${itemName}${plus}`, 'hnmo-inspect-slot-item'));
        } else {
          card.appendChild(el('div', lang === 'vi' ? 'Trống' : 'Empty', 'hnmo-inspect-slot-empty'));
        }
        grid.appendChild(card);
      }
      body.appendChild(grid);
    }

    const privacyRow = el('label', undefined, 'hnmo-inspect-privacy');
    const toggle = document.createElement('input');
    toggle.type = 'checkbox';
    toggle.checked = this.hideMyEquipment;
    toggle.addEventListener('change', () => {
      const next = toggle.checked;
      this.hideMyEquipment = next;
      const realm = this.options.realmKey?.() ?? currentSeason();
      if (this.options.setPrivacy) {
        void this.options.setPrivacy(next, realm);
      } else {
        void fetch('/portal/account/inspect-privacy', {
          method: 'PUT',
          credentials: 'include',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ realmKey: realm, hideEquipment: next, applyToAccount: false }),
        }).catch(() => {});
      }
    });
    privacyRow.appendChild(toggle);
    privacyRow.appendChild(el('span', ` ${view.privacyToggleLabel}`));
    body.appendChild(privacyRow);
  }
}
