// The Kanturu gateway machine's entry dialog (CKanturu2ndEnterNpc, UI/Events/KanturuEvent.cpp): the server's
// D1 00 state answer becomes the subject and state lines, the Enter button's lock and the equipment checks of
// ValidateEquipmentForEntry; D1 01 is the answer to the entry. Pure logic; the window is ui/kanturuWindow.ts.

import { localText } from '../i18n.js';
import { format } from './events.js';
import type { Item } from './inventory.js';

/** KANTURU_STATE_TYPE (UI::Kanturu::Stage). */
export const enum Stage { None = 0, Standby = 1, MayaBattle = 2, NightmareBattle = 3, Tower = 4, End = 5 }

/** UI::Kanturu::Detail; the stages share numbers (Standby start = Tower revitalization = Maya standby 1 = 1). */
export const enum Detail {
  None = 0, StandbyStart = 1, TowerRevitalization = 1, TowerNotify = 2, MayaStandby1 = 1, MayaNotify = 2, MayaMonster1 = 3, Maya1 = 4,
  MayaEnd1 = 5, MayaEndCycle1 = 6, MayaStandby2 = 7, MayaMonster2 = 8, Maya2 = 9, MayaEnd2 = 10, MayaEndCycle2 = 11,
  MayaStandby3 = 12, MayaMonster3 = 13, Maya3 = 14, MayaEnd3 = 15, MayaEndCycle3 = 16, MayaEnd = 17, MayaEndCycle = 18,
}

/** UI::Kanturu::EntryResult (D1 01). */
export const enum EntryResult {
  None = 0, UserLimit = 1, MissingMoonstone = 2, Failed = 3, FailedAgain = 4, RidingUnicorn = 5, TransformationRing = 6, MissingHelper = 7,
}

/** The desktop's texts (Localization/Game.en.resx). */
export const K = {
  YouMayNowProceedToTheRefineryTower: 'You may now proceed to the Refinery Tower.',
  PathToTheRefineryTowerIsNowOpened: 'Path to the Refinery Tower is now opened.',
  PathToTheRefineryTowerWillBeClosedInDHours: 'Path to the Refinery Tower will be closed in %d hours.',
  YouCanTWarpToTheRefineryTower: "You can't warp to the Refinery Tower.",
  DefeatTheNightmareThatControllingThe: 'Defeat the Nightmare that controlling the Maya to enter the Refinery Tower.',
  EntranceIsRestrictedToEnsureThe: "Entrance is restricted to ensure the security of Maya. 'Moonstone Pendant' is required.",
  BattleWithMayaIsOngoing: 'Battle with Maya is ongoing.',
  DPlayersAreTryingToOpen: "%d players are trying to open the path to the Refinery Tower. You can't enter the Refinery Tower, automated defense system has been activated.",
  MorePlayersAreNeededToOpenThePathToTheTower: 'More players are needed to open the path to the Tower.',
  YouMayNowEnter: 'You may now enter.',
  MoonstonePendantAuthenticationHasFailed: "'Moonstone Pendant' authentication has failed.",
  NightmareHasLostTheControlOf: "Nightmare has lost the control of Maya's left hand. Currently there are %d survivors.",
  NightmareHasLostTheControlOf2166: "Nightmare has lost the control of Maya's right hand. Currently there are %d surviors.",
  MorePowerFromDPlayersAreNeeded: 'More power from %d players are needed.',
  NightmareHasLostTheControlOfMayaSLeftHand: "Nightmare has lost the control of Maya's left hand.",
  CurrentlyDPlayersAreInBattleWithMayaSLefeHand: "Currently %d players are in battle with Maya's lefe hand.",
  CurrentlyDPlayersAreInBattleWithMayaSRightHand: "Currently %d players are in battle with Maya's right hand.",
  CurrentlyDPlayersAreInBattleWithMayaSBothHands: "Currently %d players are in battle with Maya's both hands.",
  CurrentlyDPlayersAreInBattleWithNightmare: 'Currently %d players are in battle with Nightmare.',
  BossBattleWillStartSoon: 'Boss Battle will start soon.',
  ForceOfTheNightmareHasInvaded: 'Force of the Nightmare has invaded the Tower. Tower is unstable therefore the entrance to the Tower will be restricted for %d minutes.',
  YouWillBeAbleToApproachMayaShortly: 'You will be able to approach Maya shortly.',
  FailedToEnter: 'Failed to enter.',
  FifteenPlayersHaveAlreadyEntered: '15 players have already entered. You can no longer enter.',
  YouCannotWarpWhileRidingOnAUnicorn: 'You cannot warp while riding on a unicorn',
  YouCanTWarpWearingTheRingOfTransformation: "You can't warp wearing the Ring of Transformation.",
  YouCanOnlyWarpRidingA: 'You can only warp riding a Dynorant, Dark Horse, Fenrir or wearing the wings, cloak.',
  Refresh: 'Refresh', Enter: 'Enter', Close: 'Close',
} as const;

/** D1 00: what the server tells the gateway dialog. */
export interface KanturuInfo {
  state: number; detail: number; canEnter: boolean; userCount: number; remainSeconds: number;
}

export interface KanturuLine { text: string; kind: 'subject' | 'state' | 'note'; groupStart: boolean }

export interface KanturuDialog { lines: KanturuLine[]; enterLocked: boolean; state: number }

/** D1 00 as the client reads it (PMSG_ANS_KANTURU_STATE_INFO): C1 len D1 00 state detail enter userCount remain(le32). */
export function parseKanturuInfo(bytes: Uint8Array): KanturuInfo | null {
  if (bytes.length < 12 || bytes[0] !== 0xc1 || bytes[2] !== 0xd1 || bytes[3] !== 0x00) return null;
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  return { state: bytes[4], detail: bytes[5], canEnter: bytes[6] === 1, userCount: bytes[7], remainSeconds: view.getInt32(8, true) };
}

/** D1 01: the entry answer (PMSG_ANS_ENTER_KANTURU_BOSS_MAP). */
export function parseKanturuEntryResult(bytes: Uint8Array): number | null {
  if (bytes.length < 5 || bytes[0] !== 0xc1 || bytes[2] !== 0xd1 || bytes[3] !== 0x01) return null;
  return bytes[4];
}

const fullWidth = (code: number) => (code >= 0x1100 && code <= 0x115f) || (code >= 0x2e80 && code <= 0xa4cf) || (code >= 0xac00 && code <= 0xd7a3)
  || (code >= 0xf900 && code <= 0xfaff) || (code >= 0xfe30 && code <= 0xfe6f) || (code >= 0xff00 && code <= 0xff60) || (code >= 0xffe0 && code <= 0xffe6);

/** SeparateTextIntoLines (Core/Text/TextLineWrap.cpp): lines of at most lineSize - 1 columns, wrapped at spaces. */
export function separateTextIntoLines(text: string, maxLine: number, lineSize: number): string[] {
  const rows: string[] = [];
  if (!text || maxLine <= 0 || lineSize <= 0) return rows;
  const limit = lineSize - 1;
  let seek = 0, line = 0, width = 0, lastSpaceSource = -1, lastSpaceRow = -1;
  let row: string[] = [];
  while (seek < text.length && line < maxLine) {
    const char = text[seek];
    const charWidth = fullWidth(char.charCodeAt(0)) ? 2 : 1;
    if (char === ' ') { lastSpaceSource = seek; lastSpaceRow = row.length; }
    if (width + charWidth > limit) {
      if (lastSpaceSource >= 0 && char !== ' ') {
        row.length = lastSpaceRow;
        seek = lastSpaceSource + 1;
      } else if (width === 0) {
        if (lineSize > 1) row.push(char);
        seek++;
      }
      rows[line++] = row.join('');
      if (line >= maxLine) break;
      row = []; width = 0; lastSpaceSource = -1; lastSpaceRow = -1;
      while (text[seek] === ' ') seek++;
      continue;
    }
    row.push(char);
    seek++;
    width += charWidth;
  }
  if (line < maxLine) rows[line] = row.join('');
  return rows.slice(0, maxLine);
}

/** ReceiveKanturu3rdInfo: the subject, the state texts and the Enter lock for a state answer. */
export function kanturuDialog(info: KanturuInfo): KanturuDialog {
  const { state, detail, userCount } = info;
  const enterLocked = !info.canEnter;
  let subject = '';
  const texts: string[] = [];
  let count = 0;
  const set = (index: number, text: string) => { texts[index] = text; };

  if (state === Stage.Tower) {
    if (detail === Detail.TowerRevitalization || detail === Detail.TowerNotify) {
      subject = K.YouMayNowProceedToTheRefineryTower;
      set(0, K.PathToTheRefineryTowerIsNowOpened);
      set(1, format(K.PathToTheRefineryTowerWillBeClosedInDHours, Math.trunc(info.remainSeconds / 3600)));
    } else {
      subject = K.YouCanTWarpToTheRefineryTower;
      set(0, K.DefeatTheNightmareThatControllingThe);
      set(1, K.EntranceIsRestrictedToEnsureThe);
    }
    count = 2;
  } else if (state === Stage.MayaBattle) {
    const standby = detail === Detail.MayaStandby1 || detail === Detail.MayaStandby2 || detail === Detail.MayaStandby3;
    if (!standby) {
      subject = K.BattleWithMayaIsOngoing;
      set(0, format(K.DPlayersAreTryingToOpen, userCount));
    } else {
      subject = K.MorePlayersAreNeededToOpenThePathToTheTower;
      if (detail === Detail.MayaStandby1) {
        if (userCount < 15) set(0, K.YouMayNowEnter);
        else if (userCount === 15) set(0, K.MoonstonePendantAuthenticationHasFailed);
        else set(0, enterLocked ? K.MoonstonePendantAuthenticationHasFailed : K.YouMayNowEnter);
        count = 1;
      } else if (detail === Detail.MayaStandby2) {
        if (userCount < 15) {
          set(0, format(K.NightmareHasLostTheControlOf, userCount));
          set(1, format(K.MorePowerFromDPlayersAreNeeded, 15 - userCount));
          count = 2;
        } else if (userCount === 15) { set(0, K.NightmareHasLostTheControlOfMayaSLeftHand); count = 1; }
      } else if (userCount < 15) {
        set(0, format(K.NightmareHasLostTheControlOf2166, userCount));
        set(1, format(K.MorePowerFromDPlayersAreNeeded, 15 - userCount));
        count = 2;
      } else if (userCount === 15) { set(0, K.NightmareHasLostTheControlOfMayaSLeftHand); count = 1; }
    }
    const left = [Detail.MayaNotify, Detail.MayaMonster1, Detail.Maya1, Detail.MayaEnd1, Detail.MayaEndCycle1];
    const right = [Detail.MayaMonster2, Detail.Maya2, Detail.MayaEnd2, Detail.MayaEndCycle2];
    const both = [Detail.MayaMonster3, Detail.Maya3, Detail.MayaEnd3, Detail.MayaEndCycle3];
    if (left.includes(detail)) { set(1, format(K.CurrentlyDPlayersAreInBattleWithMayaSLefeHand, userCount)); count = 2; }
    else if (right.includes(detail)) { set(1, format(K.CurrentlyDPlayersAreInBattleWithMayaSRightHand, userCount)); count = 2; }
    else if (both.includes(detail)) { set(1, format(K.CurrentlyDPlayersAreInBattleWithMayaSBothHands, userCount)); count = 2; }
    else if (detail === Detail.None || detail === Detail.MayaEnd || detail === Detail.MayaEndCycle) count = 1;
  } else if (state === Stage.NightmareBattle) {
    subject = K.BattleWithMayaIsOngoing;
    set(0, format(K.DPlayersAreTryingToOpen, userCount));
    set(1, format(K.CurrentlyDPlayersAreInBattleWithNightmare, userCount));
    count = 2;
  } else if (state === Stage.Standby) {
    subject = K.BossBattleWillStartSoon;
    set(0, detail === Detail.StandbyStart ? format(K.ForceOfTheNightmareHasInvaded, Math.trunc(info.remainSeconds / 60)) : K.YouWillBeAbleToApproachMayaShortly);
    set(1, K.DefeatTheNightmareThatControllingThe);
    set(2, K.EntranceIsRestrictedToEnsureThe);
    count = 3;
  } else {
    subject = K.FailedToEnter;
  }

  // RenderTexts: the subject (bold) in up to three lines of 52 columns, then each state text the same way, the
  // first green and the others yellow; a text's first line starts a group.
  const lines: KanturuLine[] = [];
  separateTextIntoLines(localText(subject), 3, 52).forEach((text, index) => lines.push({ text, kind: 'subject', groupStart: index === 0 }));
  for (let i = 0; i < count; i++) {
    separateTextIntoLines(localText(texts[i] ?? ''), 3, 52).forEach((text, index) => lines.push({ text, kind: i === 0 ? 'state' : 'note', groupStart: index === 0 }));
  }
  return { lines, enterLocked, state };
}

/** The message box of an entry refusal or answer (CreateMessageBox). */
export function entryResultText(result: number): string {
  switch (result) {
    case EntryResult.Failed: case EntryResult.FailedAgain: return K.FailedToEnter;
    case EntryResult.RidingUnicorn: return K.YouCannotWarpWhileRidingOnAUnicorn;
    case EntryResult.TransformationRing: return K.YouCanTWarpWearingTheRingOfTransformation;
    case EntryResult.MissingHelper: return K.YouCanOnlyWarpRidingA;
    case EntryResult.UserLimit: return K.FifteenPlayersHaveAlreadyEntered;
    case EntryResult.MissingMoonstone: return K.MoonstonePendantAuthenticationHasFailed;
    default: return K.FailedToEnter;
  }
}

export const KANTURU_HELPER_SLOT = 8;
export const KANTURU_WING_SLOT = 7;
export const KANTURU_RING_SLOTS = [10, 11] as const;
/** The Horn of Uniria (13:2) and the Moonstone Pendant (13:38). */
export const HORN_OF_UNIRIA = { group: 13, number: 2 } as const;
export const MOONSTONE_PENDANT = { group: 13, number: 38 } as const;

const is = (item: Item | undefined, ref: { group: number; number: number }) => item?.group === ref.group && item.number === ref.number;

/**
 * ValidateEquipmentForEntry, in the desktop's order: a Uniria, a transformation ring, no wings or flying mount (an
 * item at 0 durability gives nothing), no Moonstone Pendant in a ring slot. Null when the hero may enter.
 * @param tagsOf the item's tags from the item catalogue ('transformationRing', 'flying')
 */
export function kanturuEquipmentRefusal(equipment: ReadonlyMap<number, Item>, tagsOf: (item: Item) => readonly string[]): EntryResult | null {
  const helper = equipment.get(KANTURU_HELPER_SLOT);
  const wing = equipment.get(KANTURU_WING_SLOT);
  const rings = KANTURU_RING_SLOTS.map((slot) => equipment.get(slot));
  if (is(helper, HORN_OF_UNIRIA)) return EntryResult.RidingUnicorn;
  if (rings.some((ring) => ring && tagsOf(ring).includes('transformationRing'))) return EntryResult.TransformationRing;
  const wingsFly = wing !== undefined && wing.durability > 0;
  const helperFlies = helper !== undefined && helper.durability > 0 && tagsOf(helper).includes('flying');
  if (!wingsFly && !helperFlies) return EntryResult.MissingHelper;
  if (!rings.some((ring) => is(ring, MOONSTONE_PENDANT))) return EntryResult.MissingMoonstone;
  return null;
}
