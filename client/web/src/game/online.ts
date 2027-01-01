// Keeps the map in sync with the game server: who is in view, where they walk, and
// sends the player's own walks. Mirrors the client's handlers in WSclient.cpp
// (ReceiveCreateMonsterViewport, ReceiveCreatePlayerViewportExtended,
// ReceiveDeleteCharacterViewport, ReceiveMoveCharacter).

import { read, packetCode } from '../net/packets.js';
import { classOfAppearance, decodeServerMessage } from '../net/session.js';
import { EQUIPMENT_OF_SLOT, parseAppearance } from './items.js';
import type { AppearanceItem, EquipmentAppearance } from './items.js';
import { helperVariant } from './pets.js';
import { createMonsterCharacter, createPlayerCharacter } from './characters.js';
import { findPath, directionBetween, isWalkableCell } from './pathfinding.js';
import { decideTalk, gatewayInRange, gatewayStandCell, KANTURU_GATEWAY_NPC, talkStandCell } from './talkReach.js';
import { TERRAIN_SCALE } from '../formats.js';
import type * as THREE from 'three';
import type { Connection } from '../net/connection.js';
import type { PacketValues } from '../net/packets.js';
import type { Cell, Character, CharacterWorld } from './characters.js';

const ID_MASK = 0x7fff;          // the high bit marks "just created" (WSclient.cpp: Key &= 0x7FFF)
const APPEARANCE_LENGTH = 27;   // the server's extended appearance (AppearanceSerializerExtended.NeededSpace)
const MAX_STEPS_PER_WALK = 15;   // the step count is a 4-bit field
/** Told in the chat when the gateway machine can't be reached from where the hero is. */
const GATEWAY_TOO_FAR = 'You are too far from the Gateway Machine.';
const TALK_WALK_RETRIES = 3;     // walks toward an NPC after the first one ended out of reach
const RESUME_DISTANCE = 3;       // cells; a walk goes on after the server put the hero back at most this far
const WALK_RESUMES = 3;          // corrections in a row a walk goes on after
const RESUME_WINDOW_MS = 2000;   // a correction this soon after the next part of a walk was sent answers it
const RESUME_WINDOW_UPDATES = 3; // or this few updates (frames) after it, on a machine whose frames take long
const PING_INTERVAL_MS = 20000;
const READD_WINDOW_MS = 2000;   // a monster added again this soon after it was taken out of view...
const READD_MAX_OFFSET = 3 * TERRAIN_SCALE; // ...and drawn at most 3 cells (world units) from its server cell's centre...
const READD_BLEND_SECONDS = 0.35; // ...eases into place this fast (see lastShown); anything else snaps
const LAST_SHOWN_CAP = 64;      // at most this many remembered looks; the oldest go first

const Code = { CHAT: 0x00, OBJECT_MESSAGE: 0x01, MAP_EVENT_STATE: 0x0b, SERVER_MESSAGE: 0x0d, WEATHER: 0x0f, ADD_PLAYERS: 0x12, ADD_TRANSFORMED: 0x45, SHOW_EFFECT: 0x48, APPEARANCE: 0x25, ADD_NPCS: 0x13, OUT_OF_SCOPE: 0x14, MOVED: 0x15, MAP_CHANGED: 0x1c, PET_MODE: 0xa7, WALKED: 0xd4, CHARACTER: 0xf3 };
const MAP_CHANGED_SUB_CODE = 0x0f;
const HERO_STATE_SUB_CODE = 0x08;

// The fields this file reads of the server's packets (server/src/Network/Packets).
interface MapChangedPacket { IsMapChange: boolean; MapNumber: number; PositionX: number; PositionY: number; Rotation: number }
interface ChatMessagePacket { Sender: string; Message: string }
interface ObjectMessagePacket { ObjectId: number; Message: string }
interface NpcData {
  Id: number; TypeNumber: number; CurrentPositionX: number; CurrentPositionY: number;
  TargetPositionX: number; TargetPositionY: number; Rotation: number;
}
interface AddNpcsPacket { NPCs: NpcData[] }
interface AddCharacterPacket {
  Id: number; Name: string; CurrentPositionX: number; CurrentPositionY: number;
  TargetPositionX: number; TargetPositionY: number; Rotation: number; HeroState: number; AppearanceAndEffects: Uint8Array;
}
type AddTransformedCharacterPacket = AddCharacterPacket & { Skin: number };
interface AppearanceChangedPacket {
  ChangedPlayerId: number; ItemSlot: number; ItemGroup: number; ItemNumber: number; ItemLevel: number;
  ExcellentFlags: number; AncientDiscriminator: number;
}
interface HeroStateChangedPacket { PlayerId: number; NewState: number }
interface OutOfScopePacket { Objects: { Id: number }[] }
interface ObjectWalkedPacket { ObjectId: number; TargetX: number; TargetY: number }
interface ObjectMovedPacket { ObjectId: number; PositionX: number; PositionY: number }
interface WeatherStatusUpdatePacket { Weather: number; Variation: number }
interface ShowEffectPacket { PlayerId: number; Effect: number }
interface PetModePacket { Pet: number; PetCommandMode: number; TargetId: number }
interface MapEventStatePacket { Enable: boolean; Event: number }

/** How a player is drawn. A change makes a new one, so a model still loading knows that it is out of date. */
interface PlayerLook { name: string; bodySet: number; equipment: EquipmentAppearance; skin: number | null }

/** Where a character shows up and where it's walking to. */
interface LastShown { x: number; y: number; type: number; at: number }

/** One add of an id in progress (see OnlineWorld.spawn). */
interface PendingSpawn {
  placement: Placement;
  shown: LastShown | null;
  /** A move (snap or teleport) came while loading: no easing from where it was shown. */
  snapped: boolean;
}

interface Placement { x: number; y: number; targetX: number; targetY: number; rotation: number }

/** The player's own character; it may know how to turn to a cell. */
export type Hero = Character & { faceTo?(cell: Cell): void };

/** How a message shows in the chat: said by someone (in public, to the party, the guild, the alliance, the Gens), whispered, or from the server. */
export type MessageKind = 'chat' | 'system' | 'party' | 'guild' | 'union' | 'gens' | 'whisper' | 'error';

/** ReceiveChat: the channel prefix says where a line belongs (~ party, @@ alliance, @ guild, $ Gens) and is cut off. */
export function chatKind(message: string): [MessageKind, string] {
  if (message.startsWith('~')) return ['party', message.slice(1)];
  if (message.startsWith('@@')) return ['union', message.slice(2)];
  if (message.startsWith('@')) return ['guild', message.slice(1)];
  if (message.startsWith('$')) return ['gens', message.slice(2)];
  return ['chat', message];
}

export interface OnlineWorldOptions {
  connection: Connection;
  /** The scene node characters are added to. */
  root: THREE.Object3D;
  world: CharacterWorld;
  hero: Hero;
  playerId: number;
  /** Whether a spawned player id is the hero (e.g. the watched character in LiveWatchView). */
  isHero?: (id: number) => boolean;
  onChange?: () => void;
  /** Loads another map and puts the hero at x, y. */
  onMapChanged?: (mapNumber: number, x: number, y: number) => Promise<void> | void;
  onMessage?: (text: string, kind: MessageKind, sender?: string) => void;
}

export class OnlineWorld {
  onMapChanged: OnlineWorldOptions['onMapChanged'];
  onMessage: OnlineWorldOptions['onMessage'];
  connection: Connection;
  root: THREE.Object3D;
  world: CharacterWorld;
  hero: Hero;
  playerId: number;
  isHero?: (id: number) => boolean;
  /** The other characters in view, by object id. */
  characters: Map<number, Character>;
  /** Ids whose characters are still loading. */
  pending: Set<number>;
  /**
   * Where a still-loading character is and walks to, as the server's latest packet says. A walk or a move of a character
   * whose model was loading was lost, and it stood where it came into view until its next walk: on a slow machine a
   * player who walked right after coming into view stayed there for good on the other players' screens.
   */
  /** The add in progress of each id: only the add which still owns its id may show its model (see spawn). */
  private readonly pendingSpawns = new Map<number, PendingSpawn>();
  /**
   * Where a monster was last shown when the server took it out of view: the server can take one out and add it again
   * moments later under the same id (its view handover as the monster and the hero cross area edges). Added again near
   * there, only its model is drawn from where it was shown and eases to the server's cell; its position, cell and path
   * are the server's from the first frame (combat, chase and packets never see the drawn place). Taken by the next add
   * of the id only; expired entries are dropped as new ones come, and at most LAST_SHOWN_CAP are kept.
   */
  private readonly lastShown = new Map<number, LastShown>();
  /** What the players in view look like; `skin` is the monster a transformation ring makes of them. */
  private readonly looks = new Map<number, PlayerLook>();
  /** The hero state (c->PK, CharacterHeroState) of the players in view. */
  readonly heroStates = new Map<number, number>();
  onChange: OnlineWorldOptions['onChange'];
  /** A player came into view with these effects (buffs), or a character left it (effects null). */
  onEffects?: (id: number, effects: number[] | null) => void;
  /** Debug-gated hook for movement packet logging (only set/used when recording). */
  onMovementPacket?: (event: { kind: 'addNpc' | 'outOfScope' | 'walked' | 'moved'; time: number; id: number; x?: number; y?: number; targetX?: number; targetY?: number; type?: number }) => void;
  unsubscribe: () => void;
  pingTimer: ReturnType<typeof setInterval>;
  /** Where the hero is walking to, over several walk packets. */
  goal?: Cell | null;
  /** Between a map change and the client's ready packet: walks wait (see mapChanged). */
  changingMap = false;
  /** Guards overlapping mapChanged() calls so an older warp never clears changingMap or sends a stale ready packet. */
  private mapChangeToken = 0;
  /** How many more times in a row a walk goes on after the server put the hero back a little (see moved). */
  resumesLeft = 0;
  /** The last part of the walk was answered by a correction (see moved); a part walked to its end refills resumesLeft. */
  resumedSinceLastPart = false;
  /** When the hero last sent the next part of a walk (performance.now()), see moved. */
  continuedAt = -Infinity;
  /** The update (frame) count when the hero last sent the next part of a walk, see moved. */
  continuedUpdate = -Infinity;
  /** How many updates (frames) have run. */
  updates = 0;
  /** How many warps (MapChanged) the server has sent: the movement recorder tells a warp from a correction by it. */
  teleports = 0;
  /** The player the hero follows (the command window's Follow, g_iFollowCharacter); a walk of the player's own ends it. */
  followId: number | null = null;
  /** The NPC to talk to once the hero gets there. */
  talkTarget?: Character | null;
  /** How many more times the hero walks toward talkTarget when a walk ended out of reach. */
  private talkWalksLeft = 0;
  /** The type number of each NPC in view (the gateway machine is talked to from farther than others). */
  private readonly npcTypes = new Map<number, number>();
  /** Told when the hero talks to an NPC (TalkToNpcRequest sent), e.g. which merchant the shop is. */
  onTalk?: (npc: Character) => void;
  /** Told when no talk went out because the NPC can't be reached (the gateway machine out of range with no way in). */
  onTalkRefused?: (npc: Character) => void;
  /** Asked before talking to an NPC: true when it handled the talk itself (an event's own NPCs). */
  interceptTalk?: (npc: Character) => boolean;
  /** A character came into view and was added to the map (its spawn effects). */
  onAdded?: (character: Character) => void;
  /** Gets a new character ready to draw (uploads, programs) before it is added to the map. */
  prepare?: (character: Character) => Promise<void>;
  /** A character or NPC spoke above its head (ObjectMessage, C1 01). */
  onCharactersCleared?: () => void;
  onObjectMessage?: (speaker: Character | null, id: number, message: string) => void;
  /** Current map weather state (WeatherStatusUpdate, C1 0F). */
  weather: { weather: number; variation: number; rainTarget: number } = { weather: 0, variation: 0, rainTarget: 0 };
  onWeather?: (weather: number, variation: number, rainTarget: number) => void;
  /** Current map invasion state (MapEventState, C1 0B). */
  mapEventState: { event: number; enable: boolean; enableEvent: number } = { event: 0, enable: false, enableEvent: 0 };
  onMapEventState?: (event: number, enable: boolean, enableEvent: number) => void;
  /** Viewport effect (ShowEffect, C1 48). */
  onEffect?: (target: Character | null, playerId: number, effect: number) => void;
  /** Dark Raven pet mode (PetMode, C1 A7). */
  petMode: { pet: number; mode: number; targetId: number } | null = null;
  onPetMode?: (pet: number, mode: number, targetId: number) => void;
  /** Also asked before TalkToNpcRequest: true when the click was handled otherwise (a Crywolf altar's contract). */
  beforeTalk?: (npc: Character) => boolean;

  constructor({ connection, root, world, hero, playerId, isHero, onChange, onMapChanged, onMessage }: OnlineWorldOptions) {
    this.onMapChanged = onMapChanged;
    this.onMessage = onMessage;
    this.connection = connection;
    this.root = root;
    this.world = world;
    this.hero = hero;
    this.playerId = playerId & ID_MASK;
    this.isHero = isHero;
    this.characters = new Map();
    this.pending = new Set();
    this.onChange = onChange;
    this.unsubscribe = connection.onPacket((bytes) => this.handle(bytes));
    this.pingTimer = setInterval(() => this.ping(), PING_INTERVAL_MS);
  }

  handle(bytes: Uint8Array) {
    const { code, subCode } = packetCode(bytes);
    try {
      if (code === Code.MAP_CHANGED && bytes[0] === 0xc3 && subCode === MAP_CHANGED_SUB_CODE) return this.mapChanged(read<MapChangedPacket>('ServerToClient', 'MapChanged', bytes));
      if (code === Code.CHAT && bytes[0] === 0xc1) { const m = read<ChatMessagePacket>('ServerToClient', 'ChatMessage', bytes); const [kind, text] = chatKind(m.Message); return this.onMessage?.(text, kind, m.Sender); }
      if (code === Code.OBJECT_MESSAGE && bytes[0] === 0xc1) {
        const m = read<ObjectMessagePacket>('ServerToClient', 'ObjectMessage', bytes);
        const id = m.ObjectId & ID_MASK;
        const speaker = id === this.playerId ? this.hero : (this.characters.get(id) ?? null);
        return this.onObjectMessage?.(speaker, id, m.Message);
      }
      // Handles both Season > 0 (SlideNotice type >= 10 at byte 13, or "000000000"-prefixed ServerMessage) and Season 0 unpadded ServerMessage (bytes[4..]).
      if (code === Code.SERVER_MESSAGE && (bytes[0] === 0xc1 || bytes[0] === 0xc3) && bytes.length >= 4) {
        const msg = decodeServerMessage(bytes);
        return msg ? this.onMessage?.(msg, 'system') : undefined;
      }
      if (code === Code.ADD_NPCS && bytes[0] === 0xc2) this.addNpcs(read<AddNpcsPacket>('ServerToClient', 'AddNpcsToScope', bytes));
      else if (code === Code.ADD_PLAYERS && bytes[0] === 0xc2) this.addPlayer(read<AddCharacterPacket>('ServerToClient', 'AddCharacterToScopeExtended', bytes));
      else if (code === Code.ADD_TRANSFORMED && bytes[0] === 0xc2) {
        const transformed = read<AddTransformedCharacterPacket>('ServerToClient', 'AddTransformedCharacterToScopeExtended', bytes);
        this.addPlayer(transformed, transformed.Skin);
      }
      else if (code === Code.APPEARANCE && bytes[0] === 0xc1) this.appearanceChanged(read<AppearanceChangedPacket>('ServerToClient', 'AppearanceChangedExtended', bytes));
      else if (code === Code.CHARACTER && subCode === HERO_STATE_SUB_CODE && bytes[0] === 0xc1) {
        const changed = read<HeroStateChangedPacket>('ServerToClient', 'HeroStateChanged', bytes);
        this.heroStates.set(changed.PlayerId & ID_MASK, changed.NewState);
      }
      else if (code === Code.OUT_OF_SCOPE && bytes[0] === 0xc1) this.remove(read<OutOfScopePacket>('ServerToClient', 'MapObjectOutOfScope', bytes));
      else if (code === Code.WALKED && bytes[0] === 0xc1) this.walked(read<ObjectWalkedPacket>('ServerToClient', 'ObjectWalkedExtended', bytes));
      else if (code === Code.MOVED && bytes[0] === 0xc1) this.moved(read<ObjectMovedPacket>('ServerToClient', 'ObjectMoved', bytes));
      else if (code === Code.WEATHER && bytes[0] === 0xc1) {
        const w = read<WeatherStatusUpdatePacket>('ServerToClient', 'WeatherStatusUpdate', bytes);
        const rainTarget = w.Weather === 1 ? (w.Variation & 15) * 6 : 0;
        this.weather = { weather: w.Weather, variation: w.Variation, rainTarget };
        this.onWeather?.(w.Weather, w.Variation, rainTarget);
      } else if (code === Code.SHOW_EFFECT && bytes[0] === 0xc1) {
        const e = read<ShowEffectPacket>('ServerToClient', 'ShowEffect', bytes);
        const id = e.PlayerId & ID_MASK;
        const target = id === this.playerId ? this.hero : (this.characters.get(id) ?? null);
        this.onEffect?.(target, id, e.Effect);
      } else if (code === Code.PET_MODE && bytes[0] === 0xc1) {
        const p = read<PetModePacket>('ServerToClient', 'PetMode', bytes);
        this.petMode = { pet: p.Pet, mode: p.PetCommandMode, targetId: p.TargetId };
        this.onPetMode?.(p.Pet, p.PetCommandMode, p.TargetId);
      } else if (code === Code.MAP_EVENT_STATE && bytes[0] === 0xc1) {
        const ev = read<MapEventStatePacket>('ServerToClient', 'MapEventState', bytes);
        const enableEvent = ev.Enable && (ev.Event === 1 || ev.Event === 3) ? ev.Event : 0;
        this.mapEventState = { event: ev.Event, enable: ev.Enable, enableEvent };
        this.onMapEventState?.(ev.Event, ev.Enable, enableEvent);
      }
    } catch (error) {
      console.warn('Packet not handled:', error);
    }
  }

  async spawn(id: number, create: () => Promise<Character>, placement: Placement): Promise<void> {
    if (id === this.playerId || this.pendingSpawns.has(id)) return;
    const existing = this.characters.get(id);
    if (existing) {
      // A dead entity can stay in characters when removal skipped OutOfScope (!IsActive()) and the map reused its id;
      // evict and release it so the new spawn isn't dropped.
      if (!existing.dead) return;
      this.root.remove(existing.group);
      this.characters.delete(id);
      this.onEffects?.(id, null);
      existing.release();
      this.onChange?.();
    }
    // This add owns the id until it shows its model or loses it (out of view, cleared, disposed): a later add of the same
    // id gets a token of its own, and an older add that finishes loading afterwards neither shows nor clears anything.
    const token: PendingSpawn = { placement: { ...placement }, shown: this.takeLastShown(id), snapped: false };
    this.pendingSpawns.set(id, token);
    this.pending.add(id);
    const owns = () => this.pendingSpawns.get(id) === token;
    let character: Character | null = null;
    try {
      character = await create();
      if (owns() && this.prepare) await this.prepare(character).catch(() => undefined);
      if (!owns()) return; // went out of view, the world was cleared, or another add took the id while loading
      if (character.look?.setup.live === false) return; // dropped at spawn (setup "live": false)
      // Where the server's packets since it came into view put it (its walks and moves while it was loading).
      const at = token.placement;
      character.placeAt(at.x, at.y, at.rotation);
      if (at.targetX !== at.x || at.targetY !== at.y) character.walkStraightTo(at.targetX, at.targetY);
      const shown = token.shown;
      if (shown && !token.snapped && character.kind === 'monster' && shown.type === this.npcTypes.get(id)) {
        const dx = shown.x - character.position.x, dy = shown.y - character.position.y;
        if (Math.hypot(dx, dy) <= READD_MAX_OFFSET) character.setDrawOffset(dx, dy, READD_BLEND_SECONDS);
      }
      this.characters.set(id, character);
      character.update(0, this.world); // placed and posed before its first frame
      this.root.add(character.group);
      const added = character;
      character = null; // the world owns it now
      this.onAdded?.(added);
      this.onChange?.();
    } catch (error) {
      console.warn(`Couldn't show object ${id}:`, (error as Error).message);
    } finally {
      character?.release(); // loaded but not shown: released once, here
      if (owns()) {
        this.pendingSpawns.delete(id);
        this.pending.delete(id);
      }
    }
  }

  /** The look remembered for this id when it left the view, if recent enough; taken (one add only). */
  private takeLastShown(id: number): LastShown | null {
    const shown = this.lastShown.get(id);
    if (!shown) return null;
    this.lastShown.delete(id);
    return performance.now() - shown.at <= READD_WINDOW_MS ? shown : null;
  }

  private rememberShown(id: number, shown: LastShown): void {
    this.lastShown.delete(id); // re-inserted last: the map stays in time order
    this.lastShown.set(id, shown);
    for (const [oldId, old] of this.lastShown) {
      if (this.lastShown.size <= LAST_SHOWN_CAP && shown.at - old.at <= READD_WINDOW_MS) break;
      this.lastShown.delete(oldId);
    }
  }

  addNpcs(packet: AddNpcsPacket): void {
    const now = performance.now();
    for (const npc of packet.NPCs) {
      const id = npc.Id & ID_MASK;
      this.onMovementPacket?.({
        kind: 'addNpc', time: now, id, type: npc.TypeNumber,
        x: npc.CurrentPositionX, y: npc.CurrentPositionY, targetX: npc.TargetPositionX, targetY: npc.TargetPositionY,
      });
      this.npcTypes.set(id, npc.TypeNumber);
      this.spawn(id, () => createMonsterCharacter({ id, type: npc.TypeNumber, map: this.world.mapNumber }), {
        x: npc.CurrentPositionX, y: npc.CurrentPositionY, targetX: npc.TargetPositionX, targetY: npc.TargetPositionY, rotation: npc.Rotation,
      });
    }
  }

  addPlayer(player: AddCharacterPacket, skin: number | null = null): void {
    const id = player.Id & ID_MASK;
    const existing = this.characters.get(id);
    const willSpawn = id !== this.playerId && !this.pendingSpawns.has(id) && (!existing || existing.dead);
    if (id !== this.playerId) this.heroStates.set(id, player.HeroState);
    const bodySet = classOfAppearance(player.AppearanceAndEffects) + 1;
    const { equipment } = parseAppearance(player.AppearanceAndEffects);
    const before = this.looks.get(id);
    const look: PlayerLook = { name: player.Name, bodySet, equipment, skin };
    if (id !== this.playerId) this.looks.set(id, look);
    // The effects follow the appearance (27 bytes): a count, then one byte per effect.
    const effects = player.AppearanceAndEffects;
    const count = effects[APPEARANCE_LENGTH] ?? 0;
    if (willSpawn) {
      this.npcTypes.delete(id);
      let shown = look;
      void this.spawn(id, () => { shown = this.looks.get(id) ?? look; return this.createPlayer(id, shown); }, {
        x: player.CurrentPositionX, y: player.CurrentPositionY, targetX: player.TargetPositionX, targetY: player.TargetPositionY, rotation: player.Rotation,
      }).then(() => { if (this.characters.has(id) && this.looks.get(id) !== shown) return this.redraw(id); });
    } else if (before && this.characters.has(id) && (before.skin !== skin || JSON.stringify(before.equipment) !== JSON.stringify(equipment))) {
      // A transformation starts or ends: the server sends the player again without taking it out of view.
      void this.redraw(id);
    }
    // Set after spawn begins synchronously so evicting a dead entity under the same id doesn't clear the new player's effects;
    // also refresh effects for a live player (e.g. teleport buff updates).
    if (willSpawn || existing?.kind === 'player') {
      this.onEffects?.(id, [...effects.subarray(APPEARANCE_LENGTH + 1, APPEARANCE_LENGTH + 1 + count)]);
    }
  }

  private async createPlayer(id: number, look: PlayerLook): Promise<Character> {
    const hero = this.isHero?.(id) ?? false;
    if (look.skin === null) return createPlayerCharacter({ id, name: look.name, bodySet: look.bodySet, equipment: look.equipment, mapNumber: this.world.mapNumber, hero });
    // ReceiveCreateTransformViewport: the monster's model, but still a player (KIND_PLAYER) with its own name.
    const character = await createMonsterCharacter({ id, type: look.skin, map: this.world.mapNumber });
    character.kind = 'player';
    character.transformed = true;
    character.ownHero = hero;
    character.name = look.name;
    character.classIndex = Math.max(0, look.bodySet - 1);
    return character;
  }

  /** ReceiveChangePlayer (0x25): a player in view puts an item on or takes it off. */
  private appearanceChanged(packet: AppearanceChangedPacket): void {
    const id = packet.ChangedPlayerId & ID_MASK;
    const look = this.looks.get(id), slot = EQUIPMENT_OF_SLOT[packet.ItemSlot];
    if (!look || !slot) return; // the hero wears what its own inventory says
    const takenOff = packet.ItemGroup === 0xff;
    const item: AppearanceItem | null = takenOff ? null : {
      group: packet.ItemGroup, number: packet.ItemNumber, glowLevel: packet.ItemLevel, excellent: packet.ExcellentFlags > 0,
      ancient: packet.AncientDiscriminator > 0, variant: helperVariant(packet.ItemGroup, packet.ItemNumber, packet.ExcellentFlags),
    };
    this.looks.set(id, { ...look, equipment: { ...look.equipment, [slot]: item } });
    if (look.skin === null && this.characters.has(id)) void this.redraw(id);
  }

  /** Draws a player in view again with its present look, where it stands or walks now. */
  private async redraw(id: number): Promise<void> {
    const old = this.characters.get(id), look = this.looks.get(id);
    if (!old || !look || old.dead) return;
    let next: Character | null = null;
    try {
      next = await this.createPlayer(id, look);
      if (this.prepare) await this.prepare(next).catch(() => undefined);
      if (this.characters.get(id) !== old || old.dead || this.looks.get(id) !== look) return; // a later change draws it
      next.position.copy(old.position);
      next.cell = { ...old.cell };
      next.angle = old.angle;
      next.path = old.path;
      this.characters.set(id, next);
      next.update(0, this.world);
      this.root.remove(old.group);
      this.root.add(next.group);
      next = null;
      old.release();
      this.onChange?.();
    } catch (error) {
      console.warn(`Couldn't draw player ${id} again:`, (error as Error).message);
    } finally {
      next?.release();
    }
  }

  remove(packet: OutOfScopePacket): void {
    const now = performance.now();
    for (const { Id } of packet.Objects) {
      const id = Id & ID_MASK;
      this.onMovementPacket?.({ kind: 'outOfScope', time: now, id });
      this.pendingSpawns.delete(id);
      this.pending.delete(id);
      const type = this.npcTypes.get(id);
      // Object ids are reused (a respawn, another map): the old NPC's type must not stay behind for the next object of that id.
      this.npcTypes.delete(id);
      this.heroStates.delete(id);
      this.looks.delete(id);
      this.onEffects?.(id, null);
      const character = this.characters.get(id);
      if (!character) continue;
      if (character.kind === 'monster' && type !== undefined && !character.dead) {
        const drawn = character.currentDrawOffset;
        this.rememberShown(id, { x: character.position.x + drawn.x, y: character.position.y + drawn.y, type, at: performance.now() });
      }
      this.root.remove(character.group);
      this.characters.delete(id);
      character.release();
    }
    this.onChange?.();
  }

  /** Removes a dead entity after its death animation finishes, guarding against ID reuse. */
  removeDead(id: number, character: Character): boolean {
    if (this.characters.get(id) !== character || !character.dead) return false;
    this.root.remove(character.group);
    this.characters.delete(id);
    this.npcTypes.delete(id);
    this.onEffects?.(id, null);
    character.release();
    this.onChange?.();
    return true;
  }

  walked(packet: ObjectWalkedPacket): void {
    const id = packet.ObjectId & ID_MASK;
    this.onMovementPacket?.({ kind: 'walked', time: performance.now(), id, targetX: packet.TargetX, targetY: packet.TargetY });
    const character = this.characters.get(id);
    if (character) { character.walkStraightTo(packet.TargetX, packet.TargetY); return; }
    // Still loading: it walks there once it shows.
    const placement = this.pendingSpawns.get(id)?.placement;
    if (placement) { placement.targetX = packet.TargetX; placement.targetY = packet.TargetY; }
  }

  moved(packet: ObjectMovedPacket): void {
    const id = packet.ObjectId & ID_MASK;
    this.onMovementPacket?.({ kind: 'moved', time: performance.now(), id, x: packet.PositionX, y: packet.PositionY });
    if (id === this.playerId && this.goal) {
      // The server walks a step or two behind the hero. When the next part of a long walk starts from a cell
      // the server hasn't reached yet, it refuses it and puts the hero back where it is: right after such a
      // part, the walk goes on from there (a few times per walk). Any other correction (a knock-back, a pull,
      // the server's answer to a walk sent while changing maps) ends the walk, as before.
      const back = Math.max(Math.abs(packet.PositionX - this.hero.cell.x), Math.abs(packet.PositionY - this.hero.cell.y));
      // Within 2 s of that part, or a few frames after it: a slow machine's frame can take longer than 2 s, and the
      // server's answer is only read after it.
      const afterNextPart = performance.now() - this.continuedAt <= RESUME_WINDOW_MS || this.updates - this.continuedUpdate <= RESUME_WINDOW_UPDATES;
      if (!afterNextPart || back > RESUME_DISTANCE || this.resumesLeft <= 0) this.goal = null;
      else { this.resumesLeft--; this.resumedSinceLastPart = true; }
    }
    const character = id === this.playerId ? this.hero : this.characters.get(id);
    if (character) { character.placeAt(packet.PositionX, packet.PositionY); return; }
    // Still loading: it shows there, standing, without easing from an older place (a move is a snap).
    const pending = this.pendingSpawns.get(id);
    if (pending) {
      Object.assign(pending.placement, { x: packet.PositionX, y: packet.PositionY, targetX: packet.PositionX, targetY: packet.PositionY });
      pending.snapped = true;
    }
  }

  // A warp: to another map (the client loads it), or a teleport on the same map.
  // Mirrors ReceiveTeleport (WSclient.cpp), which ends with ClientReadyAfterMapChange.
  async mapChanged(packet: MapChangedPacket): Promise<void> {
    const token = ++this.mapChangeToken;
    this.teleports++;
    this.goal = null;
    this.followId = null;
    if (packet.IsMapChange) this.clearCharacters();
    // Until the client is ready on the new map the server has the player on no map and drops every walk (then puts
    // the hero back, which ended a walk asked for meanwhile): a walk asked for now waits and starts from the new cell.
    this.changingMap = true;
    try {
      if (packet.IsMapChange) await this.onMapChanged?.(packet.MapNumber, packet.PositionX, packet.PositionY);
      else this.hero.placeAt(packet.PositionX, packet.PositionY);
    } finally {
      if (token === this.mapChangeToken) this.changingMap = false;
    }
    if (token === this.mapChangeToken) this.connection.send('ClientToServer', 'ClientReadyAfterMapChange');
  }

  clearCharacters(): void {
    for (const [id, character] of this.characters) { this.root.remove(character.group); this.onEffects?.(id, null); character.release(); }
    this.characters.clear();
    this.npcTypes.clear();
    this.looks.clear();
    this.pending.clear();
    this.pendingSpawns.clear();
    this.lastShown.clear();
    this.onCharactersCleared?.();
    this.onChange?.();
  }

  say(text: string): void {
    this.connection.send('ClientToServer', 'PublicChatMessage', { Character: this.hero.name, Message: text });
  }

  // Talks to an NPC (vault keeper, merchants, …): walks next to it first when it's farther than
  // the server allows, then sends TalkToNpcRequest, as the client does when an NPC is clicked.
  talkTo(npc: Character): void {
    this.talkTarget = npc;
    this.talkWalksLeft = TALK_WALK_RETRIES;
    const decision = this.talkDecision(npc);
    if (decision === 'unreachable') this.refuseTalk(npc);
    else if (decision === 'walk' && !this.walkToTalk(npc) && this.npcTypes.get(npc.id) === KANTURU_GATEWAY_NPC) this.refuseTalk(npc);
  }

  /** The hero can't get within the gateway machine's range: no request goes out, the player is told. */
  private refuseTalk(npc: Character): void {
    this.talkTarget = null;
    this.onTalkRefused?.(npc);
    this.onMessage?.(GATEWAY_TOO_FAR, 'error');
  }

  private talkDecision(npc: Character): ReturnType<typeof decideTalk> {
    const type = this.npcTypes.get(npc.id);
    const dx = npc.cell.x - this.hero.cell.x;
    const dy = npc.cell.y - this.hero.cell.y;
    if (type !== KANTURU_GATEWAY_NPC) return decideTalk(type, dx, dy, true);
    // Only searched for when the hero is out of range (the walk to a cell in range needs the same search).
    return decideTalk(type, dx, dy, gatewayInRange(dx, dy) || this.gatewayStand(npc) !== null);
  }

  /** The cell in the gateway machine's range the hero walks to (a real path), or null. */
  private gatewayStand(npc: Character): Cell | null {
    return gatewayStandCell(this.world.flags, this.hero.cell, npc.cell);
  }

  /** Walks next to the NPC to talk to (the gateway machine: to a cell in its range); false when none can be reached. */
  private walkToTalk(npc: Character): boolean {
    if (this.npcTypes.get(npc.id) === KANTURU_GATEWAY_NPC) {
      const stand = this.gatewayStand(npc);
      return stand !== null && this.walkTo(stand, { keepTalk: true });
    }
    const near = this.cellNextTo(npc.cell);
    if (near !== null && this.walkTo(near, { keepTalk: true })) return true;
    // No way next to it (behind a counter): any place it can be talked to from.
    const stand = talkStandCell(this.world.flags, this.hero.cell, npc.cell);
    return stand !== null && this.walkTo(stand, { keepTalk: true });
  }

  /** In reach to talk now (the gateway machine: within 5.5 cells). */
  closeEnoughToTalk(npc: Character): boolean {
    return this.talkDecision(npc) === 'talk';
  }

  cellNextTo(cell: Cell): Cell | null {
    let best: (Cell & { distance: number }) | null = null;
    for (let dy = -1; dy <= 1; dy++) {
      for (let dx = -1; dx <= 1; dx++) {
        const candidate = { x: cell.x + dx, y: cell.y + dy };
        if ((dx || dy) && isWalkableCell(this.world.flags, candidate.x, candidate.y)) {
          const distance = Math.hypot(candidate.x - this.hero.cell.x, candidate.y - this.hero.cell.y);
          if (!best || distance < best.distance) best = { ...candidate, distance };
        }
      }
    }
    return best && { x: best.x, y: best.y };
  }

  // Walks the player to a cell and tells the server, as the client's SendRequestMove does.
  // A walk packet holds at most 15 steps; longer walks continue when a part ends.
  walkTo(cell: Cell, { keepTalk = false, keepFollow = false }: { keepTalk?: boolean; keepAttack?: boolean; keepFollow?: boolean } = {}): boolean {
    if (!keepTalk) this.talkTarget = null;
    if (!keepFollow) this.followId = null;
    this.goal = { x: cell.x, y: cell.y };
    this.resumesLeft = WALK_RESUMES;
    this.resumedSinceLastPart = false;
    this.continuedAt = -Infinity;
    this.continuedUpdate = -Infinity;
    if (this.changingMap) return true; // walks once the new map is ready (update)
    return this.walkNextPart();
  }

  /** Test-mode host-only fast click-to-move: moves directly to a walkable cell via InstantMoveRequest. */
  fastWalkTo(cell: Cell): boolean {
    if (this.changingMap || !isWalkableCell(this.world.flags, cell.x, cell.y)) return false;
    this.talkTarget = null;
    this.followId = null;
    this.goal = null;
    this.connection.send('ClientToServer', 'InstantMoveRequest', {
      TargetX: cell.x & 0xff,
      TargetY: cell.y & 0xff,
    });
    this.hero.placeAt(cell.x, cell.y);
    return true;
  }

  walkNextPart(): boolean {
    const cell = this.goal;
    if (!cell || (cell.x === this.hero.cell.x && cell.y === this.hero.cell.y)) { this.goal = null; return false; }
    // A new click while walking starts from the cell the hero is closest to now: the last cell it
    // reached is behind it, and starting there made it turn back half a step first.
    const start = this.hero.isWalking ? this.hero.nearestCell(this.world.flags) : this.hero.cell;
    const path = findPath(this.world.flags, start, cell).slice(0, MAX_STEPS_PER_WALK);
    if (!path.length) { this.goal = null; return false; }
    const directions = new Uint8Array(Math.ceil(path.length / 2));
    let previous = start;
    path.forEach((step, index) => {
      const direction = directionBetween(previous, step);
      directions[index >> 1] |= index % 2 === 0 ? direction << 4 : direction;
      previous = step;
    });
    const last = directionBetween(path.length > 1 ? path[path.length - 2] : start, path[path.length - 1]);
    this.connection.send('ClientToServer', 'WalkRequest', {
      SourceX: start.x, SourceY: start.y, StepCount: path.length, TargetRotation: last, Directions: directions,
    });
    const sameCell = start.x === this.hero.cell.x && start.y === this.hero.cell.y;
    this.hero.walk(sameCell ? path : [start, ...path]);
    return true;
  }

  ping(): void {
    this.connection.send('ClientToServer', 'Ping', { TickCount: Math.floor(performance.now()) >>> 0, AttackSpeed: 0, MagicSpeed: 0 });
  }

  update(dt: number): void {
    this.updates++;
    // Following: the hero walks to the followed player's cell whenever it stands and the player is further
    // than a cell away; the player gone from view ends it.
    if (this.followId !== null && !this.hero.isWalking && !this.goal) {
      const followed = this.characters.get(this.followId);
      if (!followed) this.followId = null;
      else if (Math.max(Math.abs(followed.cell.x - this.hero.cell.x), Math.abs(followed.cell.y - this.hero.cell.y)) > 1) {
        this.walkTo(followed.cell, { keepFollow: true });
      }
    }
    if (this.goal && !this.hero.isWalking && !this.changingMap) {
      // The limit is on corrections in a row: a slow server refuses a part now and then over a long walk, and a part
      // walked to its end (no correction since it went out) gives the walk its resumes back.
      if (!this.resumedSinceLastPart) this.resumesLeft = WALK_RESUMES;
      this.resumedSinceLastPart = false;
      if (this.walkNextPart()) { this.continuedAt = performance.now(); this.continuedUpdate = this.updates; }
    }
    if (this.talkTarget && !this.hero.isWalking && !this.goal && !this.closeEnoughToTalk(this.talkTarget)
      && this.talkWalksLeft > 0 && this.characters.get(this.talkTarget.id) === this.talkTarget) {
      // Still out of reach with nothing walking: the server put the hero back (its own position after a walk it
      // didn't take) or the path ended short. Like the desktop's clicked NPC, walk to it again from here instead of
      // dropping the talk, a few times.
      this.talkWalksLeft--;
      const target = this.talkTarget;
      if (!this.walkToTalk(target) && this.npcTypes.get(target.id) === KANTURU_GATEWAY_NPC) this.refuseTalk(target);
    }
    if (this.talkTarget && !this.hero.isWalking && !this.goal) {
      if (this.closeEnoughToTalk(this.talkTarget)) {
        if (this.interceptTalk?.(this.talkTarget) || this.beforeTalk?.(this.talkTarget)) {
          this.hero.faceTo?.(this.talkTarget.cell);
        } else {
          this.connection.send('ClientToServer', 'TalkToNpcRequest', { NpcId: this.talkTarget.id });
          this.onTalk?.(this.talkTarget);
          this.hero.faceTo?.(this.talkTarget.cell);
        }
      } else if (this.npcTypes.get(this.talkTarget.id) === KANTURU_GATEWAY_NPC) {
        // Out of the gateway machine's range with no walk left: never talk from farther than the server allows.
        this.onTalkRefused?.(this.talkTarget);
        this.onMessage?.(GATEWAY_TOO_FAR, 'error');
      }
      this.talkTarget = null;
    }
    for (const character of this.characters.values()) character.update(dt, this.world);
  }

  dispose(): void {
    clearInterval(this.pingTimer);
    this.unsubscribe();
    for (const character of this.characters.values()) this.root.remove(character.group);
    this.characters.clear();
    this.npcTypes.clear();
    this.looks.clear();
    this.pending.clear();
    this.pendingSpawns.clear(); // adds still loading release their model and show nothing
    this.lastShown.clear();
  }
}
