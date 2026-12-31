// Read-only Equipment Inspect modal model & HideMyEquipment privacy toggle (EN/VI).
// Backed by /portal/inspect and /portal/account/inspect-privacy (zero ProtocolVersion change).
// Default OFF (inspect_equipment == false). Zero deps, strict TS.

export type InspectLocale = 'en' | 'vi';

export const INSPECT_EQUIPMENT_SWITCH = 'inspect_equipment';
export const INSPECT_SLOT_COUNT = 12;

export interface InspectSlotMeta {
  slotIndex: number;
  slotKey: string;
  labelEn: string;
  labelVi: string;
}

export const INSPECT_SLOTS: readonly InspectSlotMeta[] = [
  { slotIndex: 0, slotKey: 'weapon_left', labelEn: 'Weapon (Left)', labelVi: 'Vũ khí (Trái)' },
  { slotIndex: 1, slotKey: 'weapon_right', labelEn: 'Weapon (Right)', labelVi: 'Vũ khí (Phải)' },
  { slotIndex: 2, slotKey: 'helm', labelEn: 'Helm', labelVi: 'Mũ' },
  { slotIndex: 3, slotKey: 'armor', labelEn: 'Armor', labelVi: 'Áo' },
  { slotIndex: 4, slotKey: 'pants', labelEn: 'Pants', labelVi: 'Quần' },
  { slotIndex: 5, slotKey: 'gloves', labelEn: 'Gloves', labelVi: 'Găng' },
  { slotIndex: 6, slotKey: 'boots', labelEn: 'Boots', labelVi: 'Giày' },
  { slotIndex: 7, slotKey: 'wings', labelEn: 'Wings', labelVi: 'Cánh' },
  { slotIndex: 8, slotKey: 'pet_helper', labelEn: 'Pet / Helper', labelVi: 'Thú cưỡi & Trợ thủ' },
  { slotIndex: 9, slotKey: 'pendant', labelEn: 'Pendant', labelVi: 'Dây chuyền' },
  { slotIndex: 10, slotKey: 'ring_left', labelEn: 'Ring (Left)', labelVi: 'Nhẫn (Trái)' },
  { slotIndex: 11, slotKey: 'ring_right', labelEn: 'Ring (Right)', labelVi: 'Nhẫn (Phải)' },
];

export interface InspectSlotItem {
  slotIndex: number;
  slotKey: string;
  itemGroup: number;
  itemNumber: number;
  itemName: { en: string; vi: string };
  upgradeLevel: number;
  hasSkill: boolean;
  hasLuck: boolean;
  additionalOptionLevel: number;
  excellentOptions: readonly string[];
  ancientSetName: string | null;
  harmonyOption: string | null;
  has380Option: boolean;
  socketOptions: readonly string[];
}

export interface InspectCharacterSummary {
  characterName: string;
  classCode: string;
  className: { en: string; vi: string };
  level: number;
  resetCount: number;
  masterResetCount: number;
  guildName: string | null;
}

export interface InspectApiResponse {
  schemaVersion: 1;
  status: 'ok' | 'hidden_by_player' | 'not_found' | 'rate_limited' | 'feature_disabled';
  message: string | null;
  character: InspectCharacterSummary | null;
  slots: readonly InspectSlotItem[];
}

export interface EquipmentInspectModalView {
  visible: boolean;
  readOnly: true;
  closeOnEscape: true;
  status: InspectApiResponse['status'];
  title: string;
  message: string | null;
  characterHeader: {
    name: string;
    classLabel: string;
    level: number;
    resetCount: number;
    masterResetCount: number;
    guildName: string | null;
  } | null;
  slots: {
    slotIndex: number;
    slotKey: string;
    label: string;
    item: InspectSlotItem | null;
  }[];
  privacyToggleLabel: string;
}

const SAFE_NAME_RE = /^[A-Za-z0-9_\-. ]{1,16}$/;

export function parseInspectCommand(rawInput: string | null | undefined): string | null {
  if (typeof rawInput !== 'string') return null;
  const trimmed = rawInput.trim();
  const match = /^\/inspect\s+(.+)$/i.exec(trimmed);
  if (!match) return null;
  const target = match[1].trim();
  if (!SAFE_NAME_RE.test(target)) return null;
  return target;
}

export function isInspectFeatureVisible(switchEnabled: boolean): boolean {
  return switchEnabled === true;
}

export function buildEquipmentInspectModal(
  switchEnabled: boolean,
  response: InspectApiResponse | null,
  locale: InspectLocale = 'en',
  seasonCode = 's6.3',
): EquipmentInspectModalView {
  const isVi = locale === 'vi';
  const privacyToggleLabel = isVi ? 'Ẩn trang bị của tôi' : 'Hide my equipment';
  const title = isVi ? 'Xem trang bị' : 'Inspect Gear';

  if (!switchEnabled || !response || response.status === 'feature_disabled') {
    return {
      visible: false,
      readOnly: true,
      closeOnEscape: true,
      status: 'feature_disabled',
      title,
      message: isVi ? 'Tính năng xem trang bị đang tắt.' : 'Equipment inspect is currently disabled.',
      characterHeader: null,
      slots: [],
      privacyToggleLabel,
    };
  }

  if (response.status === 'hidden_by_player') {
    return {
      visible: true,
      readOnly: true,
      closeOnEscape: true,
      status: 'hidden_by_player',
      title,
      message: isVi ? 'Người chơi đã ẩn trang bị.' : 'This player has hidden their equipment.',
      characterHeader: null,
      slots: [],
      privacyToggleLabel,
    };
  }

  if (response.status === 'rate_limited') {
    return {
      visible: true,
      readOnly: true,
      closeOnEscape: true,
      status: 'rate_limited',
      title,
      message: isVi ? 'Vui lòng chờ 2 giây trước khi xem lại.' : 'Please wait 2 seconds before inspecting again.',
      characterHeader: null,
      slots: [],
      privacyToggleLabel,
    };
  }

  if (response.status !== 'ok' || !response.character) {
    return {
      visible: true,
      readOnly: true,
      closeOnEscape: true,
      status: 'not_found',
      title,
      message: isVi ? 'Không tìm thấy nhân vật ở gần.' : 'Nearby character not found.',
      characterHeader: null,
      slots: [],
      privacyToggleLabel,
    };
  }

  const isClassic = seasonCode.toLowerCase() === 'classic';
  const slotByIndex = new Map<number, InspectSlotItem>();
  for (const s of response.slots) {
    if (s.slotIndex < 0 || s.slotIndex >= INSPECT_SLOT_COUNT) continue;
    slotByIndex.set(s.slotIndex, {
      ...s,
      upgradeLevel: Math.min(15, Math.max(0, Math.trunc(s.upgradeLevel))),
      harmonyOption: isClassic ? null : s.harmonyOption,
      has380Option: isClassic ? false : s.has380Option,
      socketOptions: isClassic ? [] : [...s.socketOptions],
    });
  }

  return {
    visible: true,
    readOnly: true,
    closeOnEscape: true,
    status: 'ok',
    title,
    message: null,
    characterHeader: {
      name: response.character.characterName,
      classLabel: isVi ? response.character.className.vi : response.character.className.en,
      level: response.character.level,
      resetCount: response.character.resetCount,
      masterResetCount: isClassic ? 0 : response.character.masterResetCount,
      guildName: response.character.guildName,
    },
    slots: INSPECT_SLOTS.map((meta) => ({
      slotIndex: meta.slotIndex,
      slotKey: meta.slotKey,
      label: isVi ? meta.labelVi : meta.labelEn,
      item: slotByIndex.get(meta.slotIndex) ?? null,
    })),
    privacyToggleLabel,
  };
}
