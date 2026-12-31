// Endgame (Runes/Talents/Crowns/Rebirth) & Armory feature-flag gating (strict TypeScript).

export type RealmKind = 's6' | 's9' | 'arena' | 'classic';
export type EndgameTabId = 'runes' | 'talents' | 'crowns' | 'rebirth' | 'armory';

export interface EndgameFeatureFlags {
  runes: boolean;
  talents: boolean;
  crowns: boolean;
  rebirth: boolean;
  armory: boolean;
}

export interface EndgameTabDescriptor {
  id: EndgameTabId;
  labelEn: string;
  labelVi: string;
}

export const DEFAULT_ENDGAME_FLAGS: Readonly<EndgameFeatureFlags> = {
  runes: false,
  talents: false,
  crowns: false,
  rebirth: false,
  armory: false,
};

export const ENDGAME_TAB_CATALOG: readonly EndgameTabDescriptor[] = [
  { id: 'runes', labelEn: 'Runes', labelVi: 'Cổ ngữ' },
  { id: 'talents', labelEn: 'Talents', labelVi: 'Thiên phú' },
  { id: 'crowns', labelEn: 'Crowns', labelVi: 'Vương miện' },
  { id: 'rebirth', labelEn: 'Rebirth', labelVi: 'Trùng sinh' },
  { id: 'armory', labelEn: 'Armory', labelVi: 'Kho trang bị' },
] as const;

export function resolveEndgameFlags(
  realm: RealmKind,
  overrides: Partial<EndgameFeatureFlags> = {},
): EndgameFeatureFlags {
  // Classic 0.97d locks every Endgame & Armory module OFF unconditionally.
  if (realm === 'classic') {
    return { ...DEFAULT_ENDGAME_FLAGS };
  }
  return {
    runes: Boolean(overrides.runes),
    talents: Boolean(overrides.talents),
    crowns: Boolean(overrides.crowns),
    rebirth: Boolean(overrides.rebirth),
    armory: Boolean(overrides.armory),
  };
}

export function getVisibleEndgameTabs(
  realm: RealmKind,
  overrides: Partial<EndgameFeatureFlags> = {},
): EndgameTabDescriptor[] {
  const flags = resolveEndgameFlags(realm, overrides);
  return ENDGAME_TAB_CATALOG.filter((tab) => flags[tab.id]);
}

export function getEndgameTabLabel(tab: EndgameTabDescriptor, lang: 'en' | 'vi'): string {
  return lang === 'vi' ? tab.labelVi : tab.labelEn;
}
