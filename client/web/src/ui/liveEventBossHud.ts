// Toggleable, compact Live Event Countdown & Boss Tracker HUD model (EN + VI)
// covering Blood Castle, Devil Square, Chaos Castle, and World Bosses plus a
// Cross-Host Event badge strictly hidden while Cross-Host Arena is disabled.
// Responsive on 390x844 mobile and desktop viewports. Zero deps, strict TS.

import type { CrossHostVenueGateResult } from './wave2SchemaContracts.js';

export type LiveHudLocale = 'en' | 'vi';

export type LiveEventId = 'bloodCastle' | 'devilSquare' | 'chaosCastle' | 'worldBoss';

export interface LiveEventItemInput {
  id: LiveEventId;
  remainingMs: number;
  isOpen?: boolean;
  bossName?: string;
}

export interface LiveEventHudRow {
  id: LiveEventId;
  label: string;
  timerText: string;
  isOpen: boolean;
}

export interface LiveEventBossHudModel {
  expanded: boolean;
  isMobileLayout: boolean;
  title: string;
  toggleLabel: string;
  crossHostBadgeVisible: boolean;
  crossHostBadgeLabel?: string;
  visibleRows: LiveEventHudRow[];
  hiddenRowCount: number;
}

const EVENT_LABELS: Readonly<Record<LiveEventId, { en: string; vi: string }>> = Object.freeze({
  bloodCastle: { en: 'Blood Castle', vi: 'Lâu Đài Máu' },
  devilSquare: { en: 'Devil Square', vi: 'Quảng Trường Quỷ' },
  chaosCastle: { en: 'Chaos Castle', vi: 'Lâu Đài Hỗn Nguyên' },
  worldBoss: { en: 'World Boss', vi: 'Trùm Thế Giới' },
});

function formatCompactTimer(remainingMs: number, isOpen: boolean, locale: LiveHudLocale): string {
  if (isOpen || (Number.isFinite(remainingMs) && remainingMs <= 0)) {
    return locale === 'vi' ? 'Đang mở' : 'Open';
  }
  if (!Number.isFinite(remainingMs)) {
    return '--:--';
  }
  const totalSec = Math.ceil(remainingMs / 1000);
  const hours = Math.floor(totalSec / 3600);
  const minutes = Math.floor((totalSec % 3600) / 60);
  const seconds = totalSec % 60;
  const pad = (n: number) => String(n).padStart(2, '0');
  if (hours > 0) {
    return `${hours}h ${pad(minutes)}m`;
  }
  return `${pad(minutes)}:${pad(seconds)}`;
}

export function buildLiveEventBossHud(options: {
  events: readonly LiveEventItemInput[];
  viewportWidth: number;
  expanded?: boolean;
  crossHostGate?: CrossHostVenueGateResult | null;
  locale?: LiveHudLocale;
}): LiveEventBossHudModel {
  const locale: LiveHudLocale = options.locale ?? 'en';
  const isVi = locale === 'vi';
  const isMobileLayout = Number.isFinite(options.viewportWidth) && options.viewportWidth <= 480;
  const expanded = options.expanded ?? !isMobileLayout;

  const sortedRows: LiveEventHudRow[] = [...options.events]
    .sort((a, b) => {
      const aOpen = Boolean(a.isOpen || a.remainingMs <= 0);
      const bOpen = Boolean(b.isOpen || b.remainingMs <= 0);
      if (aOpen !== bOpen) return aOpen ? -1 : 1;
      const aMs = Number.isFinite(a.remainingMs) ? Math.max(0, a.remainingMs) : Number.MAX_SAFE_INTEGER;
      const bMs = Number.isFinite(b.remainingMs) ? Math.max(0, b.remainingMs) : Number.MAX_SAFE_INTEGER;
      return aMs - bMs;
    })
    .map((ev) => {
      const isOpen = Boolean(ev.isOpen || ev.remainingMs <= 0);
      const baseLabel = EVENT_LABELS[ev.id][locale];
      const label = ev.bossName && ev.bossName.trim().length > 0
        ? `${baseLabel}: ${ev.bossName.trim()}`
        : baseLabel;
      return {
        id: ev.id,
        label,
        timerText: formatCompactTimer(ev.remainingMs, isOpen, locale),
        isOpen,
      };
    });

  // Compact banner shows the single next event on mobile when collapsed, or all when expanded.
  const limit = expanded ? sortedRows.length : 1;
  const visibleRows = sortedRows.slice(0, limit);
  const hiddenRowCount = Math.max(0, sortedRows.length - visibleRows.length);

  const crossHostBadgeVisible = Boolean(options.crossHostGate?.clientMenuVisible);
  const crossHostBadgeLabel = crossHostBadgeVisible
    ? isVi
      ? 'Sự kiện Giao Lưu Liên Máy Chủ'
      : 'Cross-Host Event'
    : undefined;

  return {
    expanded,
    isMobileLayout,
    title: isVi ? 'Sự kiện & Boss' : 'Events & Bosses',
    toggleLabel: expanded
      ? isVi
        ? 'Thu gọn'
        : 'Collapse'
      : isVi
        ? 'Xem tất cả'
        : 'Show all',
    crossHostBadgeVisible,
    crossHostBadgeLabel,
    visibleRows,
    hiddenRowCount,
  };
}
