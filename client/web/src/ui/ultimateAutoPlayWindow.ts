// Compact floating Ultimate Autoplay HUD pill (#hnmo-ultimate-hud).
// The full configuration now lives inside Window 1 (mu_helper_config) on its Ultimate tab (Alt+Z).

import { currentLanguage } from '../i18n.js';
import type { AutoPlayExtras } from '../game/autoPlayExtras.js';
import { hudScale } from './nativeText.js';
import { openDocument, type RmlDocument, type RmlModel } from './rml.js';

const tx = (en: string, vi: string) => (currentLanguage() === 'vi' ? vi : en);

interface UltimateHudModel extends RmlModel {
  visible: boolean;
  minimized: boolean;
  metrics_hidden: boolean;
  town_hidden: boolean;
  active: boolean;
  on_trip: boolean;
  is_vip: boolean;
  status_text: string;
  vip_label: string;
  kills_label: string;
  kills: string;
  exp_hr: string;
  toggle_label: string;
  town_label: string;
  open_label: string;
  minimize_label: string;
  uap_toggle: () => void;
  uap_town: () => void;
  uap_open: () => void;
  uap_minimize: () => void;
}

function perHour(value: number, elapsedMs: number): number {
  if (elapsedMs < 5000) return 0;
  return Math.round((value * 3_600_000) / elapsedMs);
}

export interface UltimateAutoPlayWindowOptions {
  extras: AutoPlayExtras;
  isActive: () => boolean;
  toggleActive: () => void;
  mapName: (map: number) => string;
  currentMap: () => number | null;
  message: (text: string) => void;
  onRequestPolicy?: () => void;
  onAutoPickSkills?: () => boolean;
  /** Opens Window 1 on its Ultimate tab (Alt+Z). */
  onOpenSettings?: () => void;
}

export class UltimateAutoPlayWindow {
  private doc: RmlDocument | null = null;
  private minimized = false;
  private readonly model: UltimateHudModel;
  private lastHudTick = 0;

  constructor(private readonly opts: UltimateAutoPlayWindowOptions) {
    this.model = {
      visible: false,
      minimized: false,
      metrics_hidden: false,
      town_hidden: false,
      active: false,
      on_trip: false,
      is_vip: false,
      status_text: 'Ultimate: OFF',
      vip_label: 'VIP',
      kills_label: 'Kills',
      kills: '0',
      exp_hr: '0',
      toggle_label: 'Start',
      town_label: 'Town',
      open_label: tx('Settings (Alt+Z)', 'Cài đặt (Alt+Z)'),
      minimize_label: '−',
      uap_toggle: () => this.opts.toggleActive(),
      uap_town: () => {
        if (this.opts.extras.onTrip) {
          this.opts.message(tx('Ultimate Auto play: already heading to town.', 'Autoplay: đang trên đường về thành.'));
          return;
        }
        this.opts.extras.goToTown();
        this.opts.message(tx('Ultimate Auto play: returning to Lorencia.', 'Autoplay: đang quay về Lorencia.'));
      },
      uap_open: () => this.opts.onOpenSettings?.(),
      uap_minimize: () => {
        this.minimized = !this.minimized;
        this.updateHudContent();
      },
    };
    void this.mountHud();
  }

  get isOpen(): boolean { return false; }

  toggle(): void {
    this.opts.onOpenSettings?.();
  }

  open(): void {
    this.opts.onOpenSettings?.();
  }

  close(): void {}

  /** Refreshes HUD badge immediately after a live policy change or settings save. */
  refreshPolicy(): void {
    this.updateHudContent();
  }

  /** Refreshes the compact floating HUD pill (throttled to ~2 Hz). */
  refresh(now = performance.now()): void {
    if (now - this.lastHudTick < 500) return;
    this.lastHudTick = now;
    this.updateHudContent();
  }

  private async mountHud(): Promise<void> {
    if (this.doc) return;
    const doc = await openDocument('ultimate_autoplay_window', this.model, { parent: document.body });
    this.doc = doc;
    doc.host.style.zIndex = '22';
    const hud = doc.$('#hnmo-ultimate-hud');
    if (hud) {
      const bottomOffset = () => `${Math.round(54 * hudScale() + 8)}px`;
      hud.style.bottom = bottomOffset();
      window.addEventListener('resize', () => { hud.style.bottom = bottomOffset(); });
      hud.addEventListener('pointerdown', (e) => e.stopPropagation());
    }
    this.updateHudContent();
  }

  private updateHudContent(): void {
    const showHud = this.opts.extras.policy.enabled
      && this.opts.extras.isFeatureAllowed('hudBar')
      && this.opts.extras.settings.showUltimateHud;
    if (this.doc) this.doc.host.hidden = !showHud;
    const active = this.opts.isActive();
    const onTrip = this.opts.extras.onTrip;
    const stats = this.opts.extras.stats;
    this.model.visible = showHud;
    this.model.minimized = this.minimized;
    this.model.metrics_hidden = this.minimized;
    this.model.town_hidden = this.minimized;
    this.model.active = active;
    this.model.on_trip = onTrip;
    this.model.is_vip = this.opts.extras.policy.isVip;
    this.model.status_text = onTrip
      ? tx(`Ultimate: Trip: ${this.opts.extras.tripStepLabel}`, `Ultimate: Về thành: ${this.opts.extras.tripStepLabel}`)
      : active ? 'Ultimate: ' + tx('ON', 'BẬT') : 'Ultimate: ' + tx('OFF', 'TẮT');
    this.model.vip_label = (this.opts.extras.policy.vipLevel ?? 0) >= 2 ? 'VIP 2+' : 'VIP';
    this.model.kills_label = tx('Kills', 'Quái');
    this.model.kills = String(stats.kills);
    this.model.exp_hr = perHour(stats.expGained, stats.elapsedMs).toLocaleString();
    this.model.toggle_label = active ? tx('Stop', 'Dừng') : tx('Start', 'Chạy');
    this.model.town_label = tx('Town', 'Về thành');
    this.model.open_label = tx('Settings (Alt+Z)', 'Cài đặt (Alt+Z)');
    this.model.minimize_label = this.minimized ? '+' : '−';
    this.doc?.update();
  }
}
