// The live view of a character (i311): the game's own world, drawn from the stream around it, without login, interface
// or controls. It puts the same modules together as main.ts does for playing. The watched character is one of the
// characters in view, as for every other player standing there; the camera follows it.

import * as THREE from 'three';
import { TERRAIN_SIZE, TerrainFlag } from '../formats.js';
import { sampleHeight, sampleLight, setTerrainLights } from '../terrain.js';
import type { TerrainMesh } from '../terrain.js';
import { createWorld, drawsGround, loadWorldData, objectMatrix, restingBones, skyColor, updateIndoorFade, mapName, type IndoorFade, type WorldData } from '../world.js';
import { loopKeyCount, setKtx2Renderer } from '../bmd.js';
import { setSeason, type SeasonKey } from '../dataRoot.js';
import { applyMapOverrideToWorldData, loadVerifiedMapOverride } from '../ui/hostMediaLoader.js';
import type { Connection } from '../net/connection.js';
import { OnlineWorld, type Hero } from '../game/online.js';
import { cellCenter, type Character } from '../game/characters.js';
import type { Inventory } from '../game/inventory.js';
import { loadItemCatalog } from '../game/items.js';
import { loadGlowColors } from '../game/itemGlow.js';
import { loadMonsterCatalog } from '../game/monsterData.js';
import { loadSkillData, masterSkillToBaseSkill, skillEffectOf } from '../game/skills.js';
import { BuffTracker, loadBuffData } from '../game/buffs.js';
import { Combat } from '../game/combat.js';
import { isNewSkill, playNewSkillEffect } from '../game/newSkills.js';
import { ARROW_RELEASE_DELAY_SECONDS, DeathEffects, ProjectileLayer, arrowKindsForMonster, arrowKindsForWeapons, loadCombatEffectsData } from '../game/combatEffects.js';
import { GroundItems } from '../game/groundItems.js';
import { GameSounds } from '../game/gameSounds.js';
import { DarkRaven, setCompanionEffects } from '../game/pets.js';
import { playSpawnEffects } from '../game/spawnEffects.js';
import { warmObject } from '../game/prewarm.js';
import { objectFires, tickObjectFires, type ObjectFire } from '../game/objectFires.js';
import { FULL_BUDGET, MarkerEffects, REDUCED_BUDGET, markerEmitters } from '../game/markerEffects.js';
import { ObjectGlows, glowBoneTypes, objectGlows } from '../game/objectGlows.js';
import { read } from '../net/packets.js';
import { Buff, EffectSystem, WeaponTrails, debuffTint, ownerFromCharacter, playBuffEffect, playChainLightning, playMasterActiveEffect, playSkillEffect, playSkillHit } from '../render/effects/index.js';
import { applyPixelRatio, applyQuality, frameDue, performanceFlags, refreshQuality, type QualitySettings } from '../render/quality.js';
import { CombatOverlay } from '../ui/combatOverlay.js';
import { MapNameBanner } from '../ui/mapNameBanner.js';
import type { CharacterMessage, MapMessage, SpectatorLink } from './spectatorLink.js';

/** What the view is drawn with. A phone starts low: it shows a whole map beside the page around it. */
export const WATCH_QUALITY: Record<'computer' | 'phone', QualitySettings> = {
  computer: { renderScale: 1, fpsCap: 60, viewDistance: 1, effects: true, hideOtherPlayers: false, hideWingsPets: false, reducedEffects: false },
  phone: { renderScale: 0.65, fpsCap: 30, viewDistance: 0.8, effects: true, hideOtherPlayers: false, hideWingsPets: false, reducedEffects: true },
};

/** The game's seasons by realm: Arena plays with Season 6.3's files. */
export function seasonOfRealm(realm: string): SeasonKey {
  return realm === 's9' || realm === 'classic' ? realm : 's6';
}

const ID_MASK = 0x7fff;
/** An id no object in view has: nobody watching is on the map. */
const NOBODY = 0;
const FOG = { color: new THREE.Color(0x0a0d14), near: 2600, far: 4200 };
const CAMERA = { distance: 1250, pitch: 48 * Math.PI / 180, yaw: -45 * Math.PI / 180 };
const MAX_FRAME_SECONDS = 0.5;
const MAX_WALK_CATCH_UP_SECONDS = 60;
const CULL_RADIUS = 450;

/** The names' height over the ground, on foot and on a pet that is ridden (Uniria, Dinorant, Dark Horse, Fenrir). */
const NAME_HEIGHT = 220, RIDER_NAME_HEIGHT = 310;
const RIDDEN_PETS: readonly number[] = [2, 3, 4, 37];
/** In a safe zone the pet isn't drawn and its rider stands on foot. */
const isRiding = ({ equipment, cell }: Character, flags: ArrayLike<number>): boolean => equipment?.pet?.group === 13
  && RIDDEN_PETS.includes(equipment.pet.number) && (flags[cell.y * TERRAIN_SIZE + cell.x] & TerrainFlag.SAFEZONE) === 0;

type LoadedWorld = WorldData & { terrain: TerrainMesh };

/**
 * The one watching, where the game's modules ask for the player's own character: it stands where the watched
 * character is, is never drawn and never does anything.
 */
function createWatcher(): Hero {
  const watcher = {
    id: NOBODY, name: '', kind: 'watcher', dead: false, isWalking: false, angle: 0, path: [], companions: [], attachments: [], classIndex: null,
    cell: { x: 0, y: 0 }, position: new THREE.Vector2(), group: new THREE.Group(),
    placeAt(x: number, y: number): void { this.cell = { x, y }; this.position.set(cellCenter(x), cellCenter(y)); },
  };
  return watcher as unknown as Hero;
}

export interface LiveWatchViewOptions {
  canvas: HTMLCanvasElement;
  /** Where the players' names go, over the picture. */
  names: HTMLElement;
  renderer: THREE.WebGLRenderer;
  quality: QualitySettings;
  onProgress: (map: number, progress: number) => void;
  /** The map is loaded and drawn. */
  onShown: (map: number) => void;
}

export class LiveWatchView {
  readonly sounds = new GameSounds();
  private readonly scene = new THREE.Scene();
  private readonly camera = new THREE.PerspectiveCamera(35, 1, 10, 9000);
  private readonly root = new THREE.Group();
  private readonly banner = new MapNameBanner();
  private readonly watcher = createWatcher();
  private world: LoadedWorld | null = null;
  private worldGroup: THREE.Group | null = null;
  private indoorFade: IndoorFade | null = null;
  private fires: ObjectFire[] = [];
  private markers: MarkerEffects | null = null;
  private glows: ObjectGlows | null = null;
  private mapNumber: number | null = null;
  private online: OnlineWorld | null = null;
  private combat: Combat | null = null;
  private ground: GroundItems | null = null;
  private overlay: CombatOverlay | null = null;
  private readonly names = new Map<Character, HTMLElement>();
  private effects: EffectSystem | null = null;
  private projectiles: ProjectileLayer | null = null;
  private deaths: DeathEffects | null = null;
  private watchedId = NOBODY;
  private readonly lookAt = new THREE.Vector2();
  private running = false;
  private lastFrame = 0;
  /** Frames drawn since the start (the measurement and the tests read it). */
  frames = 0;

  constructor(private readonly options: LiveWatchViewOptions) {
    const { renderer } = options;
    setKtx2Renderer(renderer);
    renderer.outputColorSpace = THREE.LinearSRGBColorSpace;
    this.scene.background = FOG.color;
    this.root.rotation.x = -Math.PI / 2; // game coordinates: x east, y north, z up
    this.scene.add(this.root);
    applyQuality({ renderer, scene: this.scene, camera: this.camera, effects: () => this.effects?.root }, options.quality);
    this.resize();
  }

  /** The data every map needs, for the realm's season. */
  async loadData(realm: string): Promise<void> {
    setSeason(seasonOfRealm(realm));
    await Promise.all([loadMonsterCatalog(), loadItemCatalog(), loadGlowColors(), loadSkillData(), loadBuffData(), loadCombatEffectsData()]);
  }

  /** The character is on this map now: loads it when it is another one, and starts with nobody in view. */
  async enterMap(link: SpectatorLink, message: MapMessage): Promise<void> {
    this.online?.clearCharacters();
    this.ground?.clear();
    this.watchedId = message.objectId & ID_MASK;
    if (this.mapNumber !== message.mapId || !this.world) await this.loadMap(message.mapId);
    this.watcher.placeAt(message.x, message.y);
    this.lookAt.copy(this.watcher.position);
    if (!this.online) this.connect(link);
    this.online!.world = this.world!;
    this.options.onShown(message.mapId);
    void this.banner.show(message.mapId, mapName(message.mapId));
  }

  follow(message: CharacterMessage): void {
    this.watchedId = message.objectId & ID_MASK;
    this.syncOwnHero();
  }

  private syncOwnHero(): void {
    if (!this.online) return;
    for (const character of this.online.characters.values()) {
      const isWatched = character.id === this.watchedId;
      if (character.ownHero !== isWatched) {
        character.ownHero = isWatched;
        if (this.world) character.update(0, this.world);
      }
    }
  }

  /** Reads the packets of a new stream (after the page was out of sight); what the old one showed goes away. */
  disconnect(): void {
    this.online?.clearCharacters();
    this.combat?.dispose();
    this.ground?.dispose();
    this.online?.dispose();
    this.online = null;
    this.combat = null;
    this.ground = null;
  }

  /** The watched character while it is in view (not between two maps, nor while its model loads). */
  get watched(): Character | null {
    return this.online?.characters.get(this.watchedId) ?? null;
  }

  counts(): { map: number | null; players: number; monsters: number; drops: number; effects: number } {
    const all = [...(this.online?.characters.values() ?? [])];
    return {
      map: this.mapNumber, players: all.filter((c) => c.kind === 'player').length, monsters: all.filter((c) => c.kind === 'monster').length,
      drops: this.ground?.drops.size ?? 0, effects: this.effects?.counts().effects ?? 0,
    };
  }

  start(): void {
    if (this.running) return;
    this.running = true;
    this.lastFrame = performance.now();
    requestAnimationFrame(this.frame);
  }

  stop(): void { this.running = false; }

  resize(): void {
    const { canvas, renderer } = this.options;
    const width = canvas.clientWidth || 1, height = canvas.clientHeight || 1;
    renderer.setSize(width, height, false);
    applyPixelRatio();
    this.camera.aspect = width / height;
    this.camera.updateProjectionMatrix();
  }

  private async loadMap(map: number): Promise<void> {
    const report = (progress: number): void => this.options.onProgress(map, progress);
    report(0);
    const data = await loadWorldData(map);
    const mapOverride = await loadVerifiedMapOverride(map, (this.options as { season?: string }).season ?? 's6');
    if (mapOverride) applyMapOverrideToWorldData(data, mapOverride);
    const world = await createWorld(data, FOG, (progress) => report(progress));
    const bones = await restingBones(data, glowBoneTypes(map));
    if (this.worldGroup) this.root.remove(this.worldGroup);
    this.world = { ...data, terrain: world.terrain };
    world.terrain.visible = drawsGround(map);
    FOG.color.copy(skyColor(map));
    this.worldGroup = world.group;
    this.indoorFade = world.indoorFade;
    this.fires = objectFires(map, data.objects, (x, y) => {
      const { r, g, b } = sampleLight(data.light, x, y, new THREE.Color());
      return new THREE.Vector3(r, g, b);
    });
    this.markers = new MarkerEffects(markerEmitters(map, data.objects));
    this.glows = new ObjectGlows(objectGlows(map, data.objects, (type) => bones.get(type), objectMatrix));
    this.mapNumber = map;
    this.root.add(world.group);
    refreshQuality();
  }

  private connect(link: SpectatorLink): void {
    const { canvas, renderer } = this.options;
    const { root, camera, scene, sounds, watcher } = this;
    // The link has what these modules use of a connection: onPacket, and a send() that does nothing.
    const connection = link as unknown as Connection;
    const heightAt = (x: number, y: number): number => (this.world ? sampleHeight(this.world.heights, x, y) : 0);
    const center = (): { x: number; y: number } => this.lookAt;

    const effects = this.effects ??= this.createEffects(heightAt, center);
    const buffs = new BuffTracker(connection, () => NOBODY);
    const online = new OnlineWorld({ connection, root, world: this.world!, hero: watcher, playerId: NOBODY, isHero: (id) => id === this.watchedId });
    clearInterval(online.pingTimer); // nobody answers a ping here
    this.online = online;
    online.prepare = (character) => warmObject({ renderer, camera, scene }, character.group);
    online.onEffects = (id, on) => { if (on) buffs.replace(id, on); else buffs.forget(id); };
    const owner = (who: Character) => {
      const has = (buff: number): boolean => buffs.has(who.id, buff);
      return ownerFromCharacter(who, { hasAura: () => [1, 2, 3].some(has), hasBuff: has });
    };
    online.onAdded = (who) => {
      who.ownHero = who.id === this.watchedId;
      if (who.ownHero && this.world) who.update(0, this.world);
      if (who.look?.setup.spawnEffects) void playSpawnEffects(effects, who, owner(who));
      showBuffs(who.id);
    };

    // The buffs' looks, as main.ts shows them on the other characters.
    const knownBuffs = new Map<number, number[]>();
    const showBuffs = (id: number): void => {
      const who = online.characters.get(id);
      const now = buffs.of(id), before = knownBuffs.get(id) ?? [];
      if (!who) { knownBuffs.delete(id); return; } // shown when it is there (onAdded)
      knownBuffs.set(id, [...now]);
      const player = who.kind === 'player';
      const has = (buff: number): boolean => now.includes(buff);
      const tint = debuffTint(has, player);
      who.bodyTint = tint ? new THREE.Color(tint[0], tint[1], tint[2]) : null;
      who.slowedBy = has(Buff.FREEZE) ? 'freeze' : has(Buff.BLOW_OF_DESTRUCTION) ? 'blowOfDestruction' : null;
      const glowing = !player && tint !== null && (has(Buff.FREEZE) || has(Buff.BLOW_OF_DESTRUCTION));
      who.setBodyGlow(glowing ? new THREE.Color(...(has(Buff.FREEZE) ? tint : [0.3, 0.5, 1] as const)) : null);
      who.setItemLooks({ debuffed: player && tint !== null, hardened: player && has(Buff.HARDEN), cloaked: player && has(Buff.CLOAKING) });
      for (const buff of now) if (!before.includes(buff)) playBuffEffect(effects, buff, owner(who), true, player);
      for (const buff of before) if (!has(buff)) playBuffEffect(effects, buff, owner(who), false, player);
    };
    buffs.onChange(showBuffs);

    const overlay = this.overlay ??= new CombatOverlay(camera, canvas, root);
    this.ground = new GroundItems(connection, root, camera, canvas, { hero: () => watcher, walkTo: () => undefined, send: () => undefined });
    this.ground.setNamesToggled(true); // there is no Alt key to hold here
    const projectiles = this.projectiles = new ProjectileLayer(root, { heightAt, characters: () => online.characters.values() });
    const deaths = this.deaths = new DeathEffects(root, { heightAt, map: () => this.mapNumber ?? 0, onDespawn: (id, character) => { online.removeDead(id, character); } });

    // The Dark Raven's attacks (C1 A8).
    connection.onPacket((bytes) => {
      if (bytes[0] !== 0xc1 || bytes[2] !== 0xa8 || bytes.length < 9) return;
      const packet = read<{ SkillType: number; OwnerId: number; TargetId: number }>('ServerToClient', 'PetAttack', bytes);
      const target = online.characters.get(packet.TargetId & ID_MASK);
      const raven = online.characters.get(packet.OwnerId & ID_MASK)?.companions.find((c): c is DarkRaven => c instanceof DarkRaven);
      if (!raven || !target) return;
      raven.attack({
        target: () => (target.group.parent ? new THREE.Vector3(target.position.x, target.position.y, target.group.position.z) : null),
        magic: packet.SkillType === 1,
        sound: (id) => sounds.audio.play(id),
      });
    });

    // On a phone only the watched character's skills are drawn with their effects.
    const drawsSkillsOf = (caster: Character): boolean => caster.kind !== 'player' || caster.id === this.watchedId || !performanceFlags().reducedEffects;
    const hand = (item: { group: number; number: number } | null | undefined): { group: number; number: number } | null => (item ? { group: item.group, number: item.number } : null);
    const nothingWorn = { items: new Map() } as unknown as Inventory; // the one watching has no bag
    this.combat = new Combat(connection, online, nothingWorn, 0, {
      onDamage: (target, texts) => {
        overlay.addNumbers(() => Combat.anchorOf(target, 0), texts);
        if (target.dead) return;
        if (target.kind === 'player') sounds.playerHurt(target.classIndex ?? 0, false);
        else {
          if (target.skeletonShape) sounds.play('SOUND_BONE1');
          else if (target.playerShaped) sounds.playerHurt(target.classIndex ?? 0, false);
          sounds.monster(target, { moment: 'hit', animation: 'shock' }, watcher);
        }
      },
      onSwing: (actor, target) => {
        const right = hand(actor.equipment?.rightHand), left = hand(actor.equipment?.leftHand);
        if (actor.skeletonShape) sounds.play(Math.random() < 0.5 ? 'SOUND_BRANDISH_SWORD01' : 'SOUND_BRANDISH_SWORD02');
        else if (actor.playerShaped || actor.kind === 'player') sounds.swing(right, left);
        if (actor.kind === 'monster' || actor.playerShaped) sounds.monster(actor, { moment: 'attack', animation: 'attack1' }, watcher);
        const kinds = actor.kind === 'player' ? arrowKindsForWeapons(right, left)
          : actor.monsterNumber !== null ? arrowKindsForMonster(actor.monsterNumber, target !== null) : [];
        if (!kinds.length || !target) return;
        setTimeout(() => { for (const kind of kinds) void projectiles.shoot(actor, target, kind); }, ARROW_RELEASE_DELAY_SECONDS * 1000);
      },
      onKilled: (dead) => {
        deaths.died(dead, dead.kind === 'player' ? null : dead.monsterNumber);
        if (dead.kind === 'player') { sounds.playerHurt(dead.classIndex ?? 0, true); return; }
        if (dead.skeletonShape || dead.monsterModel === 'MONSTER_MODEL_DEATH_COW') {
          dead.group.visible = false;
          const at = dead.group.position.clone(), light = new THREE.Vector3(dead.light.r, dead.light.g, dead.light.b);
          const angle = (): THREE.Vector3 => new THREE.Vector3(0, 0, THREE.MathUtils.radToDeg(dead.angle));
          effects.createEffect('bone1', at, angle(), light.clone());
          for (let j = 0; j < 10; j++) effects.createEffect('bone2', at, angle(), light.clone());
          sounds.play('SOUND_BONE2');
        } else if (dead.playerShaped) sounds.playerHurt(dead.classIndex ?? 0, true);
        sounds.monster(dead, { moment: 'death', animation: 'die' }, watcher);
      },
      onSkill: (caster, number, target, cell) => {
        sounds.skill(number);
        if (!drawsSkillsOf(caster)) return;
        const skill = skillEffectOf(number);
        const from = owner(caster), at = target ? owner(target) : null;
        if (playMasterActiveEffect(effects, number, from, at, cell)) return;
        if (isNewSkill(skill)) { playNewSkillEffect(effects, skill, from, at); return; }
        const right = hand(caster.equipment?.rightHand), left = hand(caster.equipment?.leftHand);
        const kinds = arrowKindsForWeapons(right, left);
        playSkillEffect(effects, skill, from, at, {
          shootArrow: (angleOffsetDegrees) => { if (target) for (const kind of kinds) void projectiles.shoot(caster, target, kind, { angleOffsetDegrees }); },
          bowNumbers: { rightHand: right?.number, leftHand: left?.number },
          cell,
          casterIsHero: caster.id === this.watchedId,
          summonBookLevel: caster.equipment?.leftHand?.glowLevel ?? 0,
          fenrirColor: [1, 0, 2, 3][caster.equipment?.pet?.variant ?? 0] ?? 1,
        });
      },
      onSkillHit: (caster, number, target) => { if (drawsSkillsOf(caster)) playSkillHit(effects, masterSkillToBaseSkill(number), owner(caster), owner(target)); },
      onChainLightning: (caster, _skill, targets) => { if (drawsSkillsOf(caster)) playChainLightning(effects, owner(caster), targets.map(owner)); },
    });
  }

  private createEffects(heightAt: (x: number, y: number) => number, center: () => { x: number; y: number }): EffectSystem {
    const effects = new EffectSystem(this.root, { camera: this.camera, heightAt, heroPosition: center });
    effects.schedule((tick) => {
      const { x, y } = center();
      const budget = performanceFlags().reducedEffects ? REDUCED_BUDGET : FULL_BUDGET;
      if (this.fires.length) tickObjectFires(effects, this.fires, x, y);
      this.markers?.tick(effects, x, y, tick, budget);
      this.glows?.tick(effects, x, y, tick, budget);
      return true;
    });
    setCompanionEffects(effects);
    effects.addLayer(new WeaponTrails(() => (performanceFlags().reducedEffects ? [] : this.online?.characters.values() ?? [])));
    return effects;
  }

  private readonly frame = (now: number): void => {
    if (!this.running) return;
    requestAnimationFrame(this.frame);
    if (!frameDue(now)) return;
    const elapsed = Math.max(0, now - this.lastFrame) / 1000;
    this.lastFrame = now;
    this.step(Math.min(elapsed, MAX_FRAME_SECONDS), Math.min(elapsed, MAX_WALK_CATCH_UP_SECONDS));
  };

  private step(dt: number, elapsed: number): void {
    const { online, world } = this;
    if (online && world) {
      // A slow device's walks keep up with the server's.
      if (elapsed > dt) for (const character of online.characters.values()) character.advance(elapsed - dt, world);
      this.cull(online);
      online.update(dt);
      this.standWithWatched(dt);
      this.ground?.update(world);
      this.deaths?.update(dt);
      this.projectiles?.update(dt);
      this.effects?.update(dt);
      this.playSounds(world, dt);
      this.banner.update(dt);
      this.updateCamera(world);
      this.overlay?.update(dt);
      this.showNames(online);
    }
    this.options.renderer.render(this.scene, this.camera);
    this.frames++;
  }

  private standWithWatched(dt: number): void {
    const watched = this.watched;
    if (!watched) return; // the camera stays where it was last seen
    this.watcher.cell = { ...watched.cell };
    this.watcher.position.copy(watched.position);
    // A warp on the same map is a cut; everything else is where the character is drawn.
    this.lookAt.copy(watched.position);
    if (this.indoorFade && this.world) updateIndoorFade(this.indoorFade, this.world.mapping.layer1[watched.cell.y * TERRAIN_SIZE + watched.cell.x] ?? 0, dt);
  }

  private playSounds(world: LoadedWorld, _dt: number): void {
    const who = this.watched;
    if (!who) return;
    const index = who.cell.y * TERRAIN_SIZE + who.cell.x;
    const keys = who.model.skeleton.actions[who.action] ? loopKeyCount(who.model.skeleton, who.action) : 0;
    this.sounds.frame(this.mapNumber, who, world.mapping.layer1[index] ?? 0, (world.flags[index] & TerrainFlag.SAFEZONE) !== 0, keys);
  }

  private updateCamera(world: LoadedWorld): void {
    const { x, y } = this.lookAt;
    const z = sampleHeight(world.heights, x, y);
    const horizontal = Math.cos(CAMERA.pitch) * CAMERA.distance;
    this.camera.position.set(x + Math.sin(CAMERA.yaw) * horizontal, z + Math.sin(CAMERA.pitch) * CAMERA.distance, -(y - Math.cos(CAMERA.yaw) * horizontal));
    this.camera.lookAt(x, z + 100, -y);
    if (!this.effects) return;
    if (this.effects.earthQuake !== 0) this.camera.rotateX(this.effects.earthQuake * Math.PI / 180);
    setTerrainLights(world.terrain, this.effects.terrainLights);
  }

  /** The players' names over their heads; there is no pointer here to ask for them one by one. */
  private showNames(online: OnlineWorld): void {
    const { canvas, names } = this.options;
    const width = canvas.clientWidth, height = canvas.clientHeight;
    const shown = new Set<Character>();
    for (const character of online.characters.values()) {
      if (character.kind !== 'player' || character.culled || !character.name || character.dead) continue;
      const { x, y, z } = character.group.position;
      const over = isRiding(character, online.world.flags) ? RIDER_NAME_HEIGHT : NAME_HEIGHT;
      const point = new THREE.Vector3(x, z + over * character.group.scale.z, -y).project(this.camera);
      if (point.z > 1) continue;
      let element = this.names.get(character);
      if (!element) {
        element = document.createElement('span');
        element.textContent = character.name;
        names.append(element);
        this.names.set(character, element);
      }
      element.classList.toggle('watched', character.id === this.watchedId);
      element.style.transform = `translate(${(point.x + 1) / 2 * width}px, ${(1 - point.y) / 2 * height}px) translate(-50%, -100%)`;
      shown.add(character);
    }
    for (const [character, element] of this.names) {
      if (shown.has(character)) continue;
      element.remove();
      this.names.delete(character);
    }
  }

  private readonly frustum = new THREE.Frustum();
  private readonly matrix = new THREE.Matrix4();
  private readonly sphere = new THREE.Sphere();

  /** Characters out of the last frame's view are neither posed nor drawn (main.ts cullCharacters). */
  private cull(online: OnlineWorld): void {
    this.matrix.multiplyMatrices(this.camera.projectionMatrix, this.camera.matrixWorldInverse).multiply(this.root.matrixWorld);
    this.frustum.setFromProjectionMatrix(this.matrix);
    for (const character of online.characters.values()) {
      const { group } = character;
      this.sphere.center.copy(group.position);
      this.sphere.center.z += 120 * group.scale.z;
      this.sphere.radius = CULL_RADIUS * Math.max(1, group.scale.x);
      character.culled = !this.frustum.intersectsSphere(this.sphere);
    }
  }
}
