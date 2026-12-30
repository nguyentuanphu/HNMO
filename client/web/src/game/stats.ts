// The character's level, experience, life, mana, shield (SD), ability (AG) and stats, as the
// server sends them (the desktop client's CharacterAttribute): first with the character
// information, then whenever they change.

import { read, type PacketValues } from '../net/packets.js';
import type { Connection } from '../net/connection.js';

export interface StatValues {
  level: number;
  experience: number;
  nextExperience: number;
  levelUpPoints: number;
  strength: number; agility: number; vitality: number; energy: number; leadership: number;
  life: number; maxLife: number;
  mana: number; maxMana: number;
  shield: number; maxShield: number;
  ability: number; maxAbility: number;
  money: number;
}

export type StatsChange = 'stats' | 'experience' | 'levelUp' | 'respawn';

const num = (values: PacketValues, name: string): number => {
  const value = values[name];
  return typeof value === 'number' ? value : 0;
};

/** PK state from PlayerKiller1stStage (5) upward counts as outlaw for warps (MoveCommandWindow PVP_MURDERER1). */
export function isOutlawHeroState(heroState: number): boolean {
  return heroState >= 5;
}

export class CharacterStats implements StatValues {
  level = 1; experience = 0; nextExperience = 0; levelUpPoints = 0;
  strength = 0; agility = 0; vitality = 0; energy = 0; leadership = 0;
  life = 0; maxLife = 1; mana = 0; maxMana = 1; shield = 0; maxShield = 1; ability = 0; maxAbility = 1;
  money = 0;
  /** The attack and wizardry speeds and the speed cap, as the server computes them (CharacterAttribute->AttackSpeed…). */
  attackSpeed = 0; magicSpeed = 0; maxAttackSpeed = 0;
  resets = 0;
  /** Character hero/PK state (CharacterHeroState: 0=New..3=Normal..5=PK1, 6=PK2). */
  heroState = 3;
  /** The stat fruits: points added and removed, and their maxima (AddPoint, MaxAddPoint, wMinusPoint, wMaxMinusPoint). */
  usedFruitPoints = 0; maxFruitPoints = 0; usedNegativeFruitPoints = 0; maxNegativeFruitPoints = 0;
  /** Unlocked inventory extension boxes (0..4), sent in CharacterInformation. */
  inventoryExtensions = 0;
  private readonly listeners = new Set<(change: StatsChange, detail?: PacketValues) => void>();
  private readonly stop: () => void;

  constructor(connection: Connection, level: number, info: PacketValues, private readonly selfId?: () => number | null) {
    this.level = level;
    this.applyInformation(info);
    this.stop = connection.onPacket((bytes) => this.handle(bytes));
  }

  private applyInformation(info: PacketValues): void {
    this.experience = num(info, 'CurrentExperience');
    this.nextExperience = num(info, 'ExperienceForNextLevel');
    this.levelUpPoints = num(info, 'LevelUpPoints');
    this.strength = num(info, 'Strength'); this.agility = num(info, 'Agility'); this.vitality = num(info, 'Vitality');
    this.energy = num(info, 'Energy'); this.leadership = num(info, 'Leadership');
    this.life = num(info, 'CurrentHealth'); this.maxLife = num(info, 'MaximumHealth') || 1;
    this.mana = num(info, 'CurrentMana'); this.maxMana = num(info, 'MaximumMana') || 1;
    this.shield = num(info, 'CurrentShield'); this.maxShield = num(info, 'MaximumShield') || 1;
    this.ability = num(info, 'CurrentAbility'); this.maxAbility = num(info, 'MaximumAbility') || 1;
    this.money = num(info, 'Money');
    this.attackSpeed = num(info, 'AttackSpeed'); this.magicSpeed = num(info, 'MagicSpeed');
    this.maxAttackSpeed = num(info, 'MaximumAttackSpeed'); this.resets = num(info, 'Resets');
    this.usedFruitPoints = num(info, 'UsedFruitPoints'); this.maxFruitPoints = num(info, 'MaxFruitPoints');
    this.usedNegativeFruitPoints = num(info, 'UsedNegativeFruitPoints');
    this.maxNegativeFruitPoints = num(info, 'MaxNegativeFruitPoints');
    this.inventoryExtensions = num(info, 'InventoryExtensions');
    this.heroState = typeof info.HeroState === 'number' ? info.HeroState : 3;
  }

  onChange(listener: (change: StatsChange, detail?: PacketValues) => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  private changed(change: StatsChange, detail?: PacketValues): void {
    for (const listener of this.listeners) listener(change, detail);
  }

  /** The reset count after a reset or relife without going back to the character selection (HNMO's reset state). */
  setResets(resets: number): void {
    if (!Number.isFinite(resets) || resets < 0 || resets === this.resets) return;
    this.resets = resets;
    this.changed('stats');
  }

  /** Level-up points a reward gave (the class change quests' LegacyQuestReward). */
  addLevelUpPoints(points: number): void {
    this.levelUpPoints += points;
    this.changed('stats');
  }

  handle(bytes: Uint8Array): void {
    if (bytes[0] === 0xc1 && bytes[2] === 0x26 && bytes[3] === 0xff) {
      const p = read('ServerToClient', 'CurrentStatsExtended', bytes);
      this.life = num(p, 'Health'); this.shield = num(p, 'Shield'); this.mana = num(p, 'Mana'); this.ability = num(p, 'Ability');
      this.attackSpeed = num(p, 'AttackSpeed'); this.magicSpeed = num(p, 'MagicSpeed');
      this.changed('stats');
    } else if (bytes[0] === 0xc1 && bytes[2] === 0x26 && bytes[3] === 0xfe) {
      const p = read('ServerToClient', 'MaximumStatsExtended', bytes);
      this.maxLife = num(p, 'Health') || 1; this.maxShield = num(p, 'Shield') || 1; this.maxMana = num(p, 'Mana') || 1; this.maxAbility = num(p, 'Ability') || 1;
      this.changed('stats');
    } else if (bytes[0] === 0xc1 && bytes[2] === 0x26 && bytes[3] === 0xfd) {
      const p = read('ServerToClient', 'ItemConsumptionFailedExtended', bytes);
      this.life = num(p, 'Health'); this.shield = num(p, 'Shield');
      this.changed('stats');
    } else if (bytes[0] === 0xc3 && bytes[2] === 0x16) {
      const p = read('ServerToClient', 'ExperienceGainedExtended', bytes);
      // Master experience (Type 2) goes to the master level (game/masterLevel.ts), not the character's.
      if (num(p, 'Type') !== 2) this.experience += num(p, 'AddedExperience');
      this.changed('experience', p);
    } else if (bytes[0] === 0xc1 && bytes[2] === 0xf3 && bytes[3] === 0x05) {
      const p = read('ServerToClient', 'CharacterLevelUpdateExtended', bytes);
      const level = num(p, 'Level');
      // A reset without going back to the character selection: the server starts at the experience of the new level
      // and only sends the level.
      if (level < this.level) this.experience = experienceForLevel(level);
      this.level = level; this.levelUpPoints = num(p, 'LevelUpPoints');
      this.maxLife = num(p, 'MaximumHealth') || 1; this.maxMana = num(p, 'MaximumMana') || 1;
      this.maxShield = num(p, 'MaximumShield') || 1; this.maxAbility = num(p, 'MaximumAbility') || 1;
      // The next level's experience, as the server's experience table gives it (the desktop's formula).
      this.nextExperience = experienceForLevel(this.level + 1);
      this.changed('levelUp', p);
    } else if (bytes[0] === 0xc1 && bytes[2] === 0xf3 && bytes[3] === 0x04) {
      const p = read('ServerToClient', 'RespawnAfterDeathExtended', bytes);
      this.life = num(p, 'CurrentHealth'); this.mana = num(p, 'CurrentMana'); this.shield = num(p, 'CurrentShield');
      this.ability = num(p, 'CurrentAbility'); this.experience = num(p, 'Experience'); this.money = num(p, 'Money');
      this.changed('respawn', p);
    } else if (bytes[0] === 0xc1 && bytes[2] === 0xf3 && bytes[3] === 0x06 && bytes[1] >= 24) {
      // The answer to a stat point (ReceiveAddPointExtended): nothing added when it was refused.
      const p = read('ServerToClient', 'CharacterStatIncreaseResponseExtended', bytes);
      const added = num(p, 'AddedAmount');
      if (added === 0) return;
      this.levelUpPoints -= added;
      switch (num(p, 'Attribute')) {
        case 0: this.strength += added; break;
        case 1: this.agility += added; break;
        case 2: this.vitality += added; break;
        case 3: this.energy += added; break;
        case 4: this.leadership += added; break;
      }
      this.maxLife = num(p, 'UpdatedMaximumHealth') || 1; this.maxMana = num(p, 'UpdatedMaximumMana') || 1;
      this.maxShield = num(p, 'UpdatedMaximumShield') || 1; this.maxAbility = num(p, 'UpdatedMaximumAbility') || 1;
      this.changed('stats', p);
    } else if (bytes[0] === 0xc1 && bytes[2] === 0xf3 && bytes[3] === 0x08) {
      const p = read('ServerToClient', 'HeroStateChanged', bytes);
      const id = this.selfId?.() ?? null;
      if (id !== null && (num(p, 'PlayerId') & 0x7fff) === (id & 0x7fff)) {
        this.heroState = num(p, 'NewState');
        this.changed('stats', p);
      }
    } else if (bytes[0] === 0xc3 && bytes[2] === 0xf3 && bytes[3] === 0x03) {
      const p = read('ServerToClient', 'CharacterInformationExtended', bytes);
      this.applyInformation(p);
      this.changed('stats', p);
    } else if (bytes[0] === 0xc1 && bytes[2] === 0x2c) {
      const p = read('ServerToClient', 'FruitConsumptionResponse', bytes);
      const result = num(p, 'Result');
      const points = num(p, 'StatPoints');
      const statType = num(p, 'StatType');
      if (points > 0 && (result === 0x00 || result === 0x03 || result === 0x06)) {
        const delta = result === 0x00 ? points : -points;
        switch (statType) {
          case 0: this.energy = Math.max(0, this.energy + delta); break;
          case 1: this.vitality = Math.max(0, this.vitality + delta); break;
          case 2: this.agility = Math.max(0, this.agility + delta); break;
          case 3: this.strength = Math.max(0, this.strength + delta); break;
          case 4: this.leadership = Math.max(0, this.leadership + delta); break;
        }
        if (result === 0x00) {
          this.usedFruitPoints += points;
        } else {
          this.levelUpPoints += points;
          if (result === 0x03) this.usedNegativeFruitPoints += points;
        }
        this.changed('stats', p);
      }
    } else if (bytes[0] === 0xc1 && bytes[2] === 0xf3 && bytes[3] === 0x32) {
      const p = read('ServerToClient', 'BaseStatsExtended', bytes);
      this.strength = num(p, 'Strength'); this.agility = num(p, 'Agility'); this.vitality = num(p, 'Vitality');
      this.energy = num(p, 'Energy'); this.leadership = num(p, 'Command');
      this.changed('stats');
    } else if (bytes[0] === 0xc1 && bytes[2] === 0xf5 && bytes[3] === 0x6e) {
      // More points than fit into the 16 bits of the message before.
      this.levelUpPoints = num(read('ServerToClient', 'HnmoLevelUpPoints', bytes), 'LevelUpPoints');
      this.changed('stats');
    }
  }

  dispose(): void {
    this.stop();
  }
}

// The total experience a level needs: (9 + L) * L * L * 10, plus (9 + L') * L' * L' * 1000 above
// level 255 with L' = L - 255 (the desktop client's experience bar uses the same formula).
export function experienceForLevel(level: number): number {
  const previous = level - 1;
  if (previous <= 0) return 0;
  let experience = (9 + previous) * previous * previous * 10;
  if (previous > 255) {
    const over = previous - 255;
    experience += (9 + over) * over * over * 1000;
  }
  return experience;
}
