// Scrolling help line matching the desktop's SlideTicker (CSlideHelpMgr / slide_notice.rml).
// Uses the game's own RML document (`openDocument('slide_notice', ...)`) with the exact speed
// (2.5 px per 25 FPS tick = 62.5 px/s) and create delay (60 s) from slide_eng.bmd.
// Note: the installed game only ships slide_{eng,por,spn}.bmd (no Vietnamese slide_*.bmd), so the
// Vietnamese entries below are HNMO translations matching the exact English tips.

import { currentLanguage } from '../i18n.js';
import { openDocument, type RmlDocument, type RmlModel } from './rml.js';

export interface SlideHelpEntry {
  maxLevel: number;
  en: string;
  vi: string;
}

/** Speed from slide_eng.bmd (2.5 px per 25 FPS frame = 62.5 px/s). */
export const SLIDE_HELP_SPEED_PX_PER_SEC = 2.5 * 25;

/** Wait time between help tips from slide_eng.bmd (iCreateDelay = 60 seconds). */
export const SLIDE_HELP_CREATE_DELAY_MS = 60_000;

/**
 * Always-true, host-independent tips shared across seasons (derived from slide_eng.bmd).
 * Numbers the host can change (stat points per level, warp level, upgrade success rates,
 * guild master level, friend level) and season-specific NPC/gate coordinates are intentionally omitted.
 */
export const SLIDE_HELP_TIPS: readonly SlideHelpEntry[] = [
  // Group 0 (level <= 15)
  { maxLevel: 15, en: 'Press Q, W, E to use potions, antidotes, or scrolls assigned to those keys.', vi: 'Nhấn Q, W, E để dùng Bình máu, Bình mana, thuốc giải độc hoặc cuộn giấy đã gán phím.' },
  { maxLevel: 15, en: 'Press Space to pick up items on the ground.', vi: 'Nhấn phím Space để nhặt vật phẩm rơi trên đất.' },
  { maxLevel: 15, en: 'Left-click a monster to attack normally; right-click to use the selected skill.', vi: 'Nhấp chuột trái vào quái để đánh thường; chuột phải để dùng kỹ năng đang chọn.' },
  { maxLevel: 15, en: 'Right-click on scrolls or orbs to learn new skills.', vi: 'Nhấp chuột phải vào sách hoặc ngọc kỹ năng để học kỹ năng mới.' },
  // Group 1 (level <= 30)
  { maxLevel: 30, en: 'Boots upgraded to +5 or higher allow your character to run faster.', vi: 'Mang Giày từ +5 trở lên để nhân vật chạy nhanh hơn.' },
  { maxLevel: 30, en: 'When poisoned, use an antidote to cure it immediately.', vi: 'Khi bị trúng độc, hãy dùng thuốc giải độc để giải ngay.' },
  { maxLevel: 30, en: 'Visit merchants in town to repair damaged weapons and armor.', vi: 'Gặp thương nhân trong thành để sửa vũ khí và giáp bị giảm độ bền.' },
  { maxLevel: 30, en: "Type '~ message' for party chat and '@ message' for Guild chat.", vi: "Gõ '~ nội dung' để chat nhóm và '@ nội dung' để chat Guild." },
  // Group 2 (level <= 50)
  { maxLevel: 50, en: 'Jewel of Chaos is used when combining items at the Chaos Goblin.', vi: 'Ngọc Hỗn Nguyên dùng để kết hợp vật phẩm tại Chaos Goblin.' },
  { maxLevel: 50, en: 'Jewel of Bless and Jewel of Soul can upgrade weapons, armor, and wings.', vi: 'Ngọc Ước Nguyện và Ngọc Tâm Linh dùng để nâng cấp vũ khí, giáp và cánh.' },
  { maxLevel: 50, en: 'Excellent item names are displayed in green.', vi: 'Tên vật phẩm hoàn hảo được hiển thị bằng màu xanh lá.' },
  { maxLevel: 50, en: 'Open the move window with the M key to warp to unlocked maps.', vi: 'Nhấn phím M để mở danh sách di chuyển tới các bản đồ đã mở.' },
];

/** Returns the tips matching the player's current level group (falls back to highest group above 50). */
export function slideHelpTipsForLevel(level: number, language = currentLanguage()): string[] {
  const bucket = level <= 15 ? 15 : level <= 30 ? 30 : 50;
  const rows = SLIDE_HELP_TIPS.filter((t) => t.maxLevel === bucket);
  return rows.map((t) => (language === 'vi' ? t.vi : t.en));
}

export interface SlideHelpController {
  setEnabled(on: boolean): void;
  enqueueNotice(text: string, color?: string): void;
  dispose(): void;
}

interface SlideNoticeModel extends RmlModel {
  shown: boolean;
  root_scale: number;
  band_top: number;
  band_height: number;
  band_color: string;
  text_x: number;
  text_top: number;
  text_px: number;
  text_color: string;
  text: string;
}

const DEFAULT_COLOR = '#f4d38c';

/**
 * Starts the top-of-screen scrolling help line rendered with the desktop's own `slide_notice.rml`.
 * Automatically respects `isEnabled()` and updates on `hnmo-slide-help-changed` events.
 * Server scrolling notices can be queued via `enqueueNotice(text, color)` or the `hnmo-slide-notice` event.
 */
export function startSlideHelpLine(
  getLevel: () => number,
  isEnabled: () => boolean,
): SlideHelpController {
  if (typeof document === 'undefined') {
    return { setEnabled() {}, enqueueNotice() {}, dispose() {} };
  }

  const model: SlideNoticeModel = {
    shown: false,
    root_scale: 1,
    band_top: 44,
    band_height: 22,
    band_color: 'rgba(12, 16, 20, 0.58)',
    text_x: typeof window !== 'undefined' ? window.innerWidth : 1024,
    text_top: 47,
    text_px: 12,
    text_color: DEFAULT_COLOR,
    text: '',
  };

  let doc: RmlDocument | null = null;
  let disposed = false;
  let enabled = isEnabled();
  let tipIndex = 0;
  let rafId: number | null = null;
  let waitTimer: ReturnType<typeof setTimeout> | null = null;
  let lastTs = 0;
  let active = false;
  const noticeQueue: Array<{ text: string; color: string }> = [];

  void openDocument('slide_notice', model, {}).then((opened) => {
    if (disposed) {
      opened.close();
      return;
    }
    doc = opened;
    doc.host.style.pointerEvents = 'none';
    doc.update(model);
  }).catch((err: unknown) => {
    console.warn('[slideHelpLine] Failed to open slide_notice:', err);
  });

  const stopMotion = () => {
    active = false;
    model.shown = false;
    if (rafId !== null) {
      cancelAnimationFrame(rafId);
      rafId = null;
    }
    if (waitTimer !== null) {
      clearTimeout(waitTimer);
      waitTimer = null;
    }
    doc?.update(model);
  };

  const scheduleNext = () => {
    if (disposed) return;
    if (noticeQueue.length > 0) {
      startNextLine();
      return;
    }
    if (!enabled) {
      stopMotion();
      return;
    }
    if (waitTimer !== null) clearTimeout(waitTimer);
    waitTimer = setTimeout(() => {
      waitTimer = null;
      startNextLine();
    }, SLIDE_HELP_CREATE_DELAY_MS);
  };

  const tick = (ts: number) => {
    if (disposed || !active) return;
    const dt = lastTs > 0 ? Math.min(0.1, (ts - lastTs) / 1000) : 0;
    lastTs = ts;
    model.text_x -= SLIDE_HELP_SPEED_PX_PER_SEC * dt;
    doc?.update(model);
    const estWidth = Math.max(120, model.text.length * 7.5);
    if (model.text_x < -estWidth) {
      active = false;
      model.shown = false;
      doc?.update(model);
      rafId = null;
      scheduleNext();
      return;
    }
    rafId = requestAnimationFrame(tick);
  };

  const startNextLine = () => {
    if (disposed) return;
    const queued = noticeQueue.shift();
    if (queued) {
      model.text = queued.text;
      model.text_color = queued.color;
    } else if (enabled) {
      const tips = slideHelpTipsForLevel(getLevel());
      if (tips.length === 0) return;
      model.text = tips[tipIndex % tips.length];
      model.text_color = DEFAULT_COLOR;
      tipIndex++;
    } else {
      stopMotion();
      return;
    }

    model.text_x = typeof window !== 'undefined' ? window.innerWidth : 1024;
    model.shown = true;
    active = true;
    lastTs = 0;
    doc?.update(model);
    if (rafId === null) {
      rafId = requestAnimationFrame(tick);
    }
  };

  const setEnabled = (on: boolean) => {
    enabled = on;
    if (!enabled && noticeQueue.length === 0) {
      stopMotion();
      return;
    }
    if (!active && waitTimer === null) {
      startNextLine();
    }
  };

  const enqueueNotice = (text: string, color = DEFAULT_COLOR) => {
    if (!text.trim()) return;
    noticeQueue.push({ text: text.trim(), color });
    if (!active) {
      if (waitTimer !== null) {
        clearTimeout(waitTimer);
        waitTimer = null;
      }
      startNextLine();
    }
  };

  const onToggle = (ev: Event) => {
    const detail = (ev as CustomEvent<{ enabled?: boolean }>).detail;
    setEnabled(typeof detail?.enabled === 'boolean' ? detail.enabled : isEnabled());
  };

  const onNotice = (ev: Event) => {
    const detail = (ev as CustomEvent<{ text?: string; color?: string }>).detail;
    if (typeof detail?.text === 'string') {
      enqueueNotice(detail.text, detail.color ?? DEFAULT_COLOR);
    }
  };

  window.addEventListener('hnmo-slide-help-changed', onToggle);
  window.addEventListener('hnmo-slide-notice', onNotice);
  setEnabled(enabled);

  return {
    setEnabled,
    enqueueNotice,
    dispose() {
      disposed = true;
      window.removeEventListener('hnmo-slide-help-changed', onToggle);
      window.removeEventListener('hnmo-slide-notice', onNotice);
      stopMotion();
      doc?.close();
      doc = null;
    },
  };
}
