export type MuHelperLocale = 'en' | 'vi';

export interface MuHelperLocalizedStrings {
  readonly windowTitle: string;
  readonly tabs: readonly [string, string, string, string, string];
  readonly hunting: {
    readonly rangeLabel: string;
    readonly returnToOrigin: string;
    readonly maxSecondsAway: string;
    readonly longRangeCounter: string;
    readonly selfDefense: string;
    readonly basicSkill: string;
    readonly fallbackBasicAttack: string;
    readonly activationSkill1: string;
    readonly activationSkill2: string;
    readonly useCombo: string;
    readonly useDarkRaven: string;
  };
  readonly recovery: {
    readonly healthPotion: string;
    readonly autoHealSelf: string;
    readonly drainLife: string;
    readonly buffSlots: string;
    readonly supportParty: string;
  };
  readonly obtain: {
    readonly pickupRange: string;
    readonly repairItem: string;
    readonly pickAll: string;
    readonly pickSelected: string;
    readonly customFilterMax12: string;
  };
  readonly ultimate: {
    readonly policyLockedClassic: string;
    readonly policyLockedHost: string;
    readonly offLevelToggle: string;
    readonly offLevelDisconnectSafe: string;
  };
  readonly partyPresets: {
    readonly autoAcceptFriend: string;
    readonly autoAcceptGuild: string;
    readonly presets: {
      readonly trainSolo: string;
      readonly partyBuff: string;
      readonly bossHunt: string;
      readonly afkFarm: string;
    };
  };
  readonly footer: {
    readonly save: string;
    readonly reset: string;
    readonly start: string;
    readonly stop: string;
  };
}

export const MU_HELPER_STRINGS: Record<MuHelperLocale, MuHelperLocalizedStrings> = {
  en: {
    windowTitle: 'AutoPlay & MU Helper',
    tabs: ['Hunting', 'Recovery & Buffs', 'Obtain', 'Ultimate & Off-Level', 'Party & Presets'],
    hunting: {
      rangeLabel: 'Hunting Range (1–8 tiles)',
      returnToOrigin: 'Return to Original Position',
      maxSecondsAway: 'Max Seconds Away',
      longRangeCounter: 'Long-Range Counter-Attack',
      selfDefense: 'Self Defense',
      basicSkill: 'Basic Skill',
      fallbackBasicAttack: 'Fallback Basic Attack',
      activationSkill1: 'Activation Skill 1',
      activationSkill2: 'Activation Skill 2',
      useCombo: 'Use DK Combo',
      useDarkRaven: 'Use Dark Raven',
    },
    recovery: {
      healthPotion: 'Use Health Potion',
      autoHealSelf: 'Auto Heal (Self)',
      drainLife: 'Use Drain Life',
      buffSlots: 'Self-Buff Slots (3)',
      supportParty: 'Support Party',
    },
    obtain: {
      pickupRange: 'Pickup Range (1–8 tiles)',
      repairItem: 'Auto Repair Items',
      pickAll: 'Pick All Items',
      pickSelected: 'Selected Only',
      customFilterMax12: 'Custom Item Filter (max 12 tags)',
    },
    ultimate: {
      policyLockedClassic: 'AutoPlay is locked OFF on Classic 0.97d unless enabled by the host.',
      policyLockedHost: 'Ultimate & Offline AutoPlay are disabled by host policy (C2-F5-57).',
      offLevelToggle: 'Start Offline Leveling (Off-Level)',
      offLevelDisconnectSafe: 'Offline Leveling runs safely on the server after you disconnect.',
    },
    partyPresets: {
      autoAcceptFriend: 'Auto-Accept Friend',
      autoAcceptGuild: 'Auto-Accept Guild',
      presets: {
        trainSolo: 'Train Solo',
        partyBuff: 'Party Buff',
        bossHunt: 'Boss Hunt',
        afkFarm: 'AFK Farm',
      },
    },
    footer: {
      save: 'Save',
      reset: 'Reset',
      start: 'Start',
      stop: 'Stop',
    },
  },
  vi: {
    windowTitle: 'AutoPlay & MU Helper',
    tabs: ['Chiến đấu', 'Hồi phục & Buff', 'Nhặt đồ', 'Ultimate & Ủy thác', 'Tổ đội & Cài đặt nhanh'],
    hunting: {
      rangeLabel: 'Phạm vi đánh (1–8 ô)',
      returnToOrigin: 'Quay về vị trí gốc',
      maxSecondsAway: 'Số giây rời bãi tối đa',
      longRangeCounter: 'Phản công tầm xa',
      selfDefense: 'Tự vệ khi bị đánh',
      basicSkill: 'Kỹ năng cơ bản',
      fallbackBasicAttack: 'Đánh thường dự phòng',
      activationSkill1: 'Kỹ năng kích hoạt 1',
      activationSkill2: 'Kỹ năng kích hoạt 2',
      useCombo: 'Dùng Combo DK',
      useDarkRaven: 'Dùng Quạ Tinh (DL)',
    },
    recovery: {
      healthPotion: 'Tự bơm Máu',
      autoHealSelf: 'Tự hồi máu (Heal)',
      drainLife: 'Hút máu (Drain Life)',
      buffSlots: 'Ô tự Buff (3 ô)',
      supportParty: 'Hỗ trợ Tổ đội',
    },
    obtain: {
      pickupRange: 'Phạm vi nhặt (1–8 ô)',
      repairItem: 'Tự sửa trang bị',
      pickAll: 'Nhặt tất cả',
      pickSelected: 'Chỉ nhặt mục đã chọn',
      customFilterMax12: 'Lọc tên vật phẩm riêng (tối đa 12 thẻ)',
    },
    ultimate: {
      policyLockedClassic: 'AutoPlay mặc định khóa TẮT ở Classic 0.97d trừ khi host mở cho phép.',
      policyLockedHost: 'Ultimate & Ủy thác Offline đang bị khóa theo chính sách host (C2-F5-57).',
      offLevelToggle: 'Bắt đầu Ủy thác Offline (Off-Level)',
      offLevelDisconnectSafe: 'Ủy thác Offline tiếp tục chạy an toàn trên server sau khi bạn thoát game.',
    },
    partyPresets: {
      autoAcceptFriend: 'Tự động đồng ý Kết bạn',
      autoAcceptGuild: 'Tự động đồng ý Guild',
      presets: {
        trainSolo: 'Train Đơn',
        partyBuff: 'Buff Tổ đội',
        bossHunt: 'Săn Boss',
        afkFarm: 'Treo máy Farm',
      },
    },
    footer: {
      save: 'Lưu',
      reset: 'Đặt lại',
      start: 'Bắt đầu',
      stop: 'Dừng',
    },
  },
};
