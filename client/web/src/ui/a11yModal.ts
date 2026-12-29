// Keyboard navigation, Tab focus trapping, and EN/VI ARIA dialog contracts (strict TypeScript).

export type ModalDialogKey =
  | 'settings'
  | 'trade'
  | 'vault'
  | 'shop'
  | 'armory'
  | 'liveEvents'
  | 'autoPlay';

export const MODAL_ARIA_LABELS: Readonly<Record<ModalDialogKey, Readonly<{ en: string; vi: string }>>> = {
  settings: { en: 'Settings', vi: 'Cài đặt' },
  trade: { en: 'Trade', vi: 'Giao dịch' },
  vault: { en: 'Vault', vi: 'Rương đồ' },
  shop: { en: 'Cash Shop', vi: 'Cửa hàng' },
  armory: { en: 'Armory', vi: 'Kho trang bị' },
  liveEvents: { en: 'Live Events', vi: 'Sự kiện trực tiếp' },
  autoPlay: { en: 'Auto Play', vi: 'Tự động đánh' },
};

export interface AriaTarget {
  setAttribute(name: string, value: string): void;
  getAttribute(name: string): string | null;
}

export interface KeyEventLike {
  key: string;
  shiftKey?: boolean;
  preventDefault(): void;
  stopPropagation(): void;
}

export function applyDialogAria(
  element: AriaTarget,
  modalKey: ModalDialogKey,
  lang: 'en' | 'vi' = 'en',
): void {
  element.setAttribute('role', 'dialog');
  element.setAttribute('aria-modal', 'true');
  element.setAttribute('aria-label', MODAL_ARIA_LABELS[modalKey][lang]);
  if (element.getAttribute('tabindex') === null) {
    element.setAttribute('tabindex', '-1');
  }
}

export function nextTrapFocusIndex(currentIndex: number, count: number, shiftKey: boolean): number {
  if (!Number.isInteger(count) || count <= 0) return -1;
  if (currentIndex < 0 || currentIndex >= count) {
    return shiftKey ? count - 1 : 0;
  }
  return shiftKey ? (currentIndex - 1 + count) % count : (currentIndex + 1) % count;
}

export function handleModalKeydown(
  event: KeyEventLike,
  options: {
    onClose: () => void;
    focusableCount: number;
    currentIndex: number;
    focusIndex: (index: number) => void;
  },
): 'closed' | 'focused' | 'ignored' {
  if (event.key === 'Escape') {
    event.preventDefault();
    event.stopPropagation();
    options.onClose();
    return 'closed';
  }
  if (event.key === 'Tab' && options.focusableCount > 0) {
    event.preventDefault();
    event.stopPropagation();
    const next = nextTrapFocusIndex(options.currentIndex, options.focusableCount, Boolean(event.shiftKey));
    if (next >= 0) {
      options.focusIndex(next);
      return 'focused';
    }
  }
  return 'ignored';
}
