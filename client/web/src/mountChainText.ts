// Shared Mount Chain wording (game window, website table, account widget): one place, English and Vietnamese.
// Numbers, material and tier names always come from the server payload, never from here.

export type MountLang = 'en' | 'vi';

export interface MountBonusFields {
  pveDefenseBonus: number;
  bonusExpPercent: number;
  bonusZenPercent: number;
}

export interface MountTierNameFields {
  id: string;
  nameEn: string;
  nameVi: string;
}

/** "+5 PvE Def · +2% EXP · +5% Zen drops" (VI: "+5 thủ PvE · +2% EXP · +5% Zen rơi"). */
export function mountBonusText(tier: MountBonusFields, lang: MountLang): string {
  const def = Number(tier.pveDefenseBonus);
  const exp = Number(tier.bonusExpPercent);
  const zen = Number(tier.bonusZenPercent);
  return lang === 'vi'
    ? `+${def} thủ PvE · +${exp}% EXP · +${zen}% Zen rơi`
    : `+${def} PvE Def · +${exp}% EXP · +${zen}% Zen drops`;
}

export function mountTooltip(lang: MountLang): string {
  return lang === 'vi'
    ? 'Hiệu ứng bộ sưu tập tăng thủ PvE, EXP và Zen rơi khi kích hoạt. Hoạt động riêng với thú đang trang bị. Không áp dụng trong Đấu trường.'
    : 'The collection effect raises PvE defence, EXP and Zen drops while active. It works separately from the mount you wear. It does not apply in the Arena.';
}

export function mountHelpText(lang: MountLang): string {
  return lang === 'vi'
    ? 'Kiếm mảnh từ Boss Hoàng Kim hoặc tách thú dư đủ điều kiện. Dùng mảnh, Zen và thú đúng bậc trong túi để chế tạo. Bậc mới tự kích hoạt. Chọn Kích hoạt để đổi sang bậc đã mở.'
    : 'Earn shards from Golden Bosses or by salvaging eligible spare mounts. Use shards, Zen and the right-tier mount from your bag to forge. A new tier activates itself. Choose Activate to switch to a tier you already unlocked.';
}

/** The previous tier's display name, taken from the payload's own tier list (falls back to its id). */
export function mountTierName(tiers: readonly MountTierNameFields[], id: string, lang: MountLang): string {
  const found = tiers.find((t) => t.id.toLowerCase() === id.toLowerCase());
  if (!found) return id;
  return lang === 'vi' ? found.nameVi : found.nameEn;
}
