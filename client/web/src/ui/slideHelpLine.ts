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

/** Curated level-gated tips taken directly from client/src/bin/Data/Local/Eng/slide_eng.bmd. */
export const SLIDE_HELP_TIPS: readonly SlideHelpEntry[] = [
  // Group 0 (level <= 15)
  { maxLevel: 15, en: 'You must be at least level 15 to enter Devias.', vi: 'Bạn cần đạt tối thiểu cấp 15 để vào Devias.' },
  { maxLevel: 15, en: 'The entrance to Devias in Lorencia is at coordinates: 7, 40.', vi: 'Lối vào Devias ở Lorencia tại tọa độ: 7, 40.' },
  { maxLevel: 15, en: 'Characters over level 10 will lose a certain percentage of their experience points and zen when they die.', vi: 'Nhân vật trên cấp 10 sẽ mất một phần kinh nghiệm và zen khi chết.' },
  { maxLevel: 15, en: 'Press Q, W, E to use the items such as healing potion, mana potion, antidote, alcohol or town portal scroll registered under those keys.', vi: 'Nhấn Q, W, E để dùng bình máu, bình mana, thuốc giải độc, rượu hoặc cuộn về thành đã gán phím.' },
  { maxLevel: 15, en: "Lorencia's Vault Coordinates: (140, 110), (147, 144), (173, 95).", vi: 'Tọa độ Rương đồ ở Lorencia: (140, 110), (147, 144), (173, 95).' },
  { maxLevel: 15, en: 'The entrance to Noria in Lorencia is at coordinates 214, 244.', vi: 'Lối vào Noria ở Lorencia tại tọa độ 214, 244.' },
  { maxLevel: 15, en: 'Press space bar to collect loot.', vi: 'Nhấn phím Space để nhặt vật phẩm rơi.' },
  { maxLevel: 15, en: 'Hanzo the Blacksmith in Lorencia who sells knight equipment is located at coordinates 117, 140.', vi: 'Thợ rèn Hanzo ở Lorencia (bán đồ chiến binh) tại tọa độ 117, 140.' },
  { maxLevel: 15, en: 'Pasi the Mage in Lorencia who sells wizard equipment is located at coordinates 119, 112.', vi: 'Pháp sư Pasi ở Lorencia (bán đồ phù thủy) tại tọa độ 119, 112.' },
  { maxLevel: 15, en: 'Elf Lala in Noria who sells beginner equipment is located at coordinate 173, 124.', vi: 'Elf Lala ở Noria (bán đồ tân thủ) tại tọa độ 173, 124.' },
  { maxLevel: 15, en: '5 stat points are rewarded each time you level up.', vi: 'Mỗi khi lên cấp bạn nhận được 5 điểm tiềm năng.' },
  { maxLevel: 15, en: 'To combat normally, left click on monster. To use skill during combat, right click on monster.', vi: 'Nhấp chuột trái vào quái để đánh thường, chuột phải để dùng kỹ năng.' },
  { maxLevel: 15, en: 'Right click on scrolls or orbs to master the noted skills.', vi: 'Nhấp chuột phải vào sách hoặc ngọc kỹ năng để học kỹ năng.' },
  { maxLevel: 15, en: 'My Friend function is accessible only from level 6.', vi: 'Tính năng Bạn bè mở từ cấp 6 trở lên.' },
  { maxLevel: 15, en: 'Only level above 10 can use the Chaos Goblin.', vi: 'Chỉ nhân vật trên cấp 10 mới dùng được Chaos Goblin.' },
  // Group 1 (level <= 30)
  { maxLevel: 30, en: 'You must be at least level 20 to enter the Dungeon.', vi: 'Bạn cần đạt tối thiểu cấp 20 để vào Dungeon.' },
  { maxLevel: 30, en: 'The entrance to the Dungeon is at coordinates 122, 231 in Lorencia.', vi: 'Lối vào Dungeon ở Lorencia tại tọa độ 122, 231.' },
  { maxLevel: 30, en: 'Wearing level +5 or above boots allows you to run.', vi: 'Mang giày +5 trở lên để có thể chạy nhanh.' },
  { maxLevel: 30, en: 'When poisoned, your character becomes green and continues to receive damage for 10 seconds. Use an antidote to cure it.', vi: 'Khi bị trúng độc, nhân vật chuyển xanh và mất máu trong 10 giây. Hãy dùng thuốc giải độc.' },
  { maxLevel: 30, en: 'To fix your weapon or armor, go to the weapon merchants in town.', vi: 'Để sửa vũ khí hoặc giáp, hãy gặp thương nhân vũ khí trong thành.' },
  { maxLevel: 30, en: "To send a message to party members, type '~ message'. To send a message to guild members, type '@ message'.", vi: "Gõ '~ nội dung' để chat nhóm, '@ nội dung' để chat bang hội." },
  { maxLevel: 30, en: "Devias' Vault Coordinates: (218, 61).", vi: 'Tọa độ Rương đồ ở Devias: (218, 61).' },
  // Group 2 (level <= 50)
  { maxLevel: 50, en: 'Jewel of Chaos is used to combining items.', vi: 'Ngọc Hỗn Nguyên dùng để ép/kết hợp vật phẩm.' },
  { maxLevel: 50, en: 'You can raise weapon/armor/wing level up to 6 by using the Jewel of Bless.', vi: 'Bạn có thể nâng cấp vũ khí/giáp/cánh lên +6 bằng Ngọc Ước Nguyện.' },
  { maxLevel: 50, en: 'You can raise weapon/armor/wing level up to 9 by using the Jewel of Soul.', vi: 'Bạn có thể nâng cấp vũ khí/giáp/cánh lên +9 bằng Ngọc Tâm Linh.' },
  { maxLevel: 50, en: 'The success rate of the Jewel of Soul is 50%. The rate increases by 25% if the item has luck option attached.', vi: 'Tỉ lệ thành công của Ngọc Tâm Linh là 50%, tăng thêm 25% nếu vật phẩm có dòng May mắn.' },
  { maxLevel: 50, en: 'The Chaos Goblin in Noria who combines items is at coordinates 180, 102.', vi: 'Chaos Goblin ở Noria tại tọa độ 180, 102.' },
  { maxLevel: 50, en: "At level 50, you will be able to use the '/warp' command or the hotkey 'M' to teleport to another region.", vi: "Ở cấp 50, bạn có thể dùng lệnh '/warp' hoặc phím 'M' để di chuyển sang bản đồ khác." },
  { maxLevel: 50, en: 'The entrance to Atlans is at coordinates 240, 242 in Noria.', vi: 'Lối vào Atlans ở Noria tại tọa độ 240, 242.' },
  { maxLevel: 50, en: 'At level 100, you can become a guild master.', vi: 'Ở cấp 100, bạn có thể trở thành chủ bang hội.' },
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
