// Live Equipment Inspect window (HnmoModalPanel + equipmentInspectModal.ts + liveItemArt.ts).
// Uses the game's own item pictures and panel frame; supports EN/VI, all 4 realms (s6, s9, arena, classic),
// phone & desktop viewports, and the "Hide my equipment" privacy toggle.

import { currentSeason } from '../dataRoot.js';
import { currentLanguage } from '../i18n.js';
import { HnmoModalPanel } from './hnmoPanel.js';
import { liveInventoryBackUrl, liveItemIconUrl } from './liveItemArt.js';
import {
  buildEquipmentInspectModal,
  type InspectApiResponse,
  type InspectLocale,
  type InspectSlotItem,
} from './equipmentInspectModal.js';

export interface EquipmentInspectWindowOptions {
  heroName: () => string;
  click?: () => void;
  onUnavailable?: (reason: 'missing_endpoint' | 'feature_disabled') => void;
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

function locale(): InspectLocale {
  return currentLanguage() === 'vi' ? 'vi' : 'en';
}

function formatSlotOptions(item: InspectSlotItem, lang: InspectLocale): string {
  const parts: string[] = [];
  if (item.hasSkill) parts.push(lang === 'vi' ? 'Tuyệt chiêu' : 'Skill');
  if (item.hasLuck) parts.push(lang === 'vi' ? 'May mắn' : 'Luck');
  if (item.additionalOptionLevel > 0) parts.push(`+${item.additionalOptionLevel * 4} Opt`);
  if (item.excellentOptions.length > 0) {
    parts.push(lang === 'vi' ? `Hoàn hảo (${item.excellentOptions.length})` : `Exc (${item.excellentOptions.length})`);
  }
  if (item.ancientSetName) parts.push(item.ancientSetName);
  if (item.harmonyOption) parts.push(item.harmonyOption);
  if (item.has380Option) parts.push('380');
  if (item.socketOptions.length > 0) parts.push(`Socket (${item.socketOptions.length})`);
  return parts.join(' · ');
}

export class EquipmentInspectWindow {
  private readonly panel: HnmoModalPanel;
  private lastTarget = '';
  private lastResponse: InspectApiResponse | null = null;
  private switchEnabled = true;
  private hideMyEquipment = false;
  private privacyLoaded = false;
  private loading = false;
  private errorText: string | null = null;

  constructor(private readonly options: EquipmentInspectWindowOptions) {
    this.panel = new HnmoModalPanel('hnmoEquipmentInspect', '', () => this.render());
  }

  get isOpen(): boolean {
    return this.panel.isOpen;
  }

  close(): void {
    this.panel.close();
  }

  async inspect(targetName: string): Promise<void> {
    const clean = targetName.trim();
    if (!clean) return;
    this.lastTarget = clean;
    this.loading = true;
    this.errorText = null;
    this.panel.open();
    this.render();

    const season = currentSeason();
    const lang = locale();
    try {
      const inspectUrl = `/portal/inspect?realm=${encodeURIComponent(season)}&season=${encodeURIComponent(season)}&target=${encodeURIComponent(clean)}&lang=${lang}`;
      const [inspectRes, privacyRes] = await Promise.all([
        fetch(inspectUrl, { credentials: 'same-origin', cache: 'no-store' }),
        this.privacyLoaded
          ? Promise.resolve(null)
          : fetch(`/portal/account/inspect-privacy?realm=${encodeURIComponent(season)}&season=${encodeURIComponent(season)}&characterName=${encodeURIComponent(this.options.heroName())}`, {
              credentials: 'same-origin',
              cache: 'no-store',
            }).catch(() => null),
      ]);

      if (privacyRes && privacyRes.ok) {
        const privacyData = (await privacyRes.json()) as { hideEquipment?: boolean };
        this.hideMyEquipment = privacyData.hideEquipment === true;
        this.privacyLoaded = true;
      }

      if (inspectRes.status === 404) {
        this.switchEnabled = false;
        this.lastResponse = null;
        this.errorText = lang === 'vi'
          ? 'Season này chưa mở xem trang bị.'
          : 'Looking at equipment is not open in this season.';
        this.options.onUnavailable?.('missing_endpoint');
      } else if (inspectRes.status === 502 || inspectRes.status === 503) {
        this.switchEnabled = true;
        this.lastResponse = null;
        this.errorText = lang === 'vi'
          ? 'Chưa tải được trang bị, hãy thử lại.'
          : "Couldn't load the equipment. Try again.";
      } else if (inspectRes.status === 403) {
        this.switchEnabled = false;
        this.lastResponse = { schemaVersion: 1, status: 'feature_disabled', message: null, character: null, slots: [] };
        this.options.onUnavailable?.('feature_disabled');
      } else if (inspectRes.status === 401) {
        this.switchEnabled = true;
        this.lastResponse = null;
        this.errorText = lang === 'vi'
          ? 'Hãy đăng nhập tài khoản web để xem trang bị.'
          : 'Sign in to your web account to inspect equipment.';
      } else if (inspectRes.status === 429) {
        this.switchEnabled = true;
        this.lastResponse = { schemaVersion: 1, status: 'rate_limited', message: null, character: null, slots: [] };
      } else if (inspectRes.ok) {
        this.switchEnabled = true;
        this.lastResponse = (await inspectRes.json()) as InspectApiResponse;
      } else {
        this.switchEnabled = true;
        this.lastResponse = { schemaVersion: 1, status: 'not_found', message: null, character: null, slots: [] };
      }
    } catch {
      this.errorText = lang === 'vi'
        ? 'Chưa tải được trang bị, hãy thử lại.'
        : "Couldn't load the equipment. Try again.";
    } finally {
      this.loading = false;
      this.render();
    }
  }

  private async togglePrivacy(nextHidden: boolean): Promise<void> {
    this.options.click?.();
    const season = currentSeason();
    const prev = this.hideMyEquipment;
    this.hideMyEquipment = nextHidden;
    this.render();
    try {
      const res = await fetch(`/portal/account/inspect-privacy?season=${encodeURIComponent(season)}`, {
        method: 'PUT',
        credentials: 'same-origin',
        cache: 'no-store',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          realmKey: season,
          characterName: this.options.heroName(),
          hideEquipment: nextHidden,
        }),
      });
      if (!res.ok) {
        this.hideMyEquipment = prev;
      } else {
        this.privacyLoaded = true;
      }
    } catch {
      this.hideMyEquipment = prev;
    }
    this.render();
  }

  render(): void {
    const lang = locale();
    const season = currentSeason();
    const view = buildEquipmentInspectModal(this.switchEnabled, this.lastResponse, lang, season);
    this.panel.setTitle(this.lastTarget ? `${view.title}: ${this.lastTarget}` : view.title);

    const body = this.panel.body;
    body.replaceChildren();
    body.style.maxWidth = 'min(92vw, 440px)';

    if (this.loading) {
      body.append(el('p', lang === 'vi' ? 'Đang tải trang bị...' : 'Loading equipment...', 'hnmo-muted'));
      return;
    }

    if (this.errorText) {
      body.append(el('p', this.errorText, 'hnmo-muted'));
    } else if (view.message) {
      body.append(el('p', view.message, 'hnmo-muted'));
    } else if (view.characterHeader) {
      const headerCard = el('div', undefined, 'hnmo-card');
      const titleLine = el(
        'strong',
        `${view.characterHeader.name} · ${view.characterHeader.classLabel} · Lv.${view.characterHeader.level}`,
      );
      const resetParts = [`RS ${view.characterHeader.resetCount}`];
      if (view.characterHeader.masterResetCount > 0) {
        resetParts.push(`MRS ${view.characterHeader.masterResetCount}`);
      }
      if (view.characterHeader.guildName) {
        resetParts.push(view.characterHeader.guildName);
      }
      headerCard.append(titleLine, el('div', resetParts.join(' · '), 'hnmo-muted'));
      body.append(headerCard);

      const grid = el('div');
      Object.assign(grid.style, {
        display: 'grid',
        gridTemplateColumns: 'repeat(auto-fill, minmax(175px, 1fr))',
        gap: '6px',
        marginTop: '6px',
      });

      const slotBg = liveInventoryBackUrl(season);
      for (const slot of view.slots) {
        const card = el('div', undefined, 'hnmo-card');
        Object.assign(card.style, {
          display: 'flex',
          alignItems: 'center',
          gap: '8px',
          padding: '4px 6px',
        });

        const iconBox = el('div');
        Object.assign(iconBox.style, {
          width: '36px',
          height: '36px',
          flex: '0 0 36px',
          backgroundImage: `url("${slotBg}")`,
          backgroundSize: 'cover',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
          borderRadius: '3px',
          overflow: 'hidden',
        });

        if (slot.item) {
          const img = document.createElement('img');
          img.src = liveItemIconUrl(slot.item.itemGroup, slot.item.itemNumber, season);
          img.alt = lang === 'vi' ? slot.item.itemName.vi : slot.item.itemName.en;
          Object.assign(img.style, {
            maxWidth: '34px',
            maxHeight: '34px',
            objectFit: 'contain',
          });
          img.addEventListener('error', () => {
            img.style.display = 'none';
          });
          iconBox.append(img);
        }

        const info = el('div');
        info.style.minWidth = '0';
        info.append(el('div', slot.label, 'hnmo-muted'));
        if (slot.item) {
          const baseName = lang === 'vi' ? slot.item.itemName.vi : slot.item.itemName.en;
          const levelSuffix = slot.item.upgradeLevel > 0 ? ` +${slot.item.upgradeLevel}` : '';
          info.append(el('strong', `${baseName}${levelSuffix}`));
          const opts = formatSlotOptions(slot.item, lang);
          if (opts) info.append(el('div', opts, 'hnmo-muted'));
        } else {
          info.append(el('div', lang === 'vi' ? 'Trống' : 'Empty', 'hnmo-muted'));
        }

        card.append(iconBox, info);
        grid.append(card);
      }

      body.append(grid);
    }

    const privacyRow = el('label');
    Object.assign(privacyRow.style, {
      display: 'flex',
      alignItems: 'center',
      gap: '8px',
      marginTop: '10px',
      cursor: 'pointer',
    });
    const checkbox = document.createElement('input');
    checkbox.type = 'checkbox';
    checkbox.checked = this.hideMyEquipment;
    checkbox.addEventListener('change', () => {
      void this.togglePrivacy(checkbox.checked);
    });
    privacyRow.append(checkbox, el('span', view.privacyToggleLabel));
    body.append(privacyRow);
  }
}
