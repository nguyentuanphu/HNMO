export type ItemTrailLocale = 'en' | 'vi';

export type ItemTrailEventType =
  | 'pickup'
  | 'drop'
  | 'box'
  | 'craft'
  | 'upgrade'
  | 'resonance'
  | 'boss'
  | 'pk';

export interface ItemTrailLocalizedStrings {
  readonly navTabTitle: string;
  readonly categories: Record<ItemTrailEventType, string>;
  readonly tooltip: {
    readonly skill: string;
    readonly luck: string;
    readonly excellent: string;
    readonly ancient: string;
    readonly harmony: string;
    readonly socket: string;
    readonly funCloneBadge: string;
    readonly sourceLabel: string;
  };
  readonly maskingNotice: string;
  readonly emptyState: string;
  readonly disabledNotice: string;
}

export const ITEM_TRAIL_STRINGS: Record<ItemTrailLocale, ItemTrailLocalizedStrings> = {
  en: {
    navTabTitle: 'Soi Server / Item Trail',
    categories: {
      pickup: 'Pickup',
      drop: 'Drop',
      box: 'Box',
      craft: 'Craft',
      upgrade: 'Upgrade',
      resonance: 'Resonance',
      boss: 'Boss Kill',
      pk: 'PK',
    },
    tooltip: {
      skill: 'Skill',
      luck: 'Luck',
      excellent: 'Excellent Options',
      ancient: 'Ancient Set',
      harmony: 'Harmony Option',
      socket: 'Socket Options',
      funCloneBadge: '[Fun/Clone]',
      sourceLabel: 'Source',
    },
    maskingNotice: 'Character names are masked by host privacy settings; character search is disabled.',
    emptyState: 'No notable high-value item trail entries found for this filter.',
    disabledNotice: 'Public Item Trail is currently disabled on this server.',
  },
  vi: {
    navTabTitle: 'Soi Server / Nhật ký Đồ',
    categories: {
      pickup: 'Nhặt',
      drop: 'Rơi',
      box: 'Mở hộp',
      craft: 'Ép đồ / Chaos Mix',
      upgrade: 'Tiến cấp / Đập ngọc',
      resonance: 'Cộng hưởng / Socket-Harmony',
      boss: 'Hạ Boss',
      pk: 'PK',
    },
    tooltip: {
      skill: 'Tuyệt chiêu (Skill)',
      luck: 'May mắn (Luck)',
      excellent: 'Dòng Hoàn hảo',
      ancient: 'Bộ Đồ Thần',
      harmony: 'Dòng Tạo Hóa (Harmony)',
      socket: 'Lỗ Socket',
      funCloneBadge: '[Vui/Bản sao]',
      sourceLabel: 'Nguồn',
    },
    maskingNotice: 'Tên nhân vật đang được ẩn theo cài đặt riêng tư của host; tìm kiếm theo tên nhân vật đã tắt.',
    emptyState: 'Chưa có sự kiện vật phẩm giá trị cao nào khớp với bộ lọc này.',
    disabledNotice: 'Tính năng Soi Server hiện đang tắt trên server này.',
  },
};
