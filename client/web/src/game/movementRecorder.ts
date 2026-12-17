// Per-frame movement recorder (behind window.__game.debug, off by default): logs for the hero and
// the 5 nearest monsters their time, position, angle, action, animation time and path length, and
// counts angle snaps (> 20 degrees in one frame), brief stop<->walk flips and position jumps.
//
// Each step checks dt + walkCatchUp against consecutive same-map samples and tags corrections, new-path
// turns, same-map teleports, map changes, frame gaps and rendered group.position snaps.

import type { Character } from './characters.js';
import { MonsterAction } from './monsterData.js';
import { PlayerActions } from './combatLook.js';

const RAD_TO_DEG = 180 / Math.PI;
const TWO_PI = Math.PI * 2;
const MAX_NEAREST_MONSTERS = 5;
const BRIEF_FLIP_MAX_FRAMES = 15;

export interface CharacterMovementSample {
  id: number;
  name: string;
  kind: string;
  x: number;
  y: number;
  rx: number;
  ry: number;
  angle: number;
  action: number;
  animTime: number;
  pathLength: number;
  /** Character.serverCorrections when sampled. */
  corrections: number;
  /** Which Character object it was: the server can take an object out of view and add it again under the same id (a new object, placed at the server's cell). */
  instance: number;
  /** How many times a walk path was loaded (walk, walkStraightTo). */
  pathLoads?: number;
  /** Where its path ends (the goal), in world units; null when it has no path. */
  goalX?: number | null;
  goalY?: number | null;
}

export interface MovementFrameInfo {
  /** The frame's monotonic time in milliseconds (performance.now). */
  now?: number;
  /** The walking time the frame cap left out, which main.ts moved the characters on by before the frame. */
  walkCatchUp?: number;
  /** The map the frame is on. */
  map?: number | null;
  /** How many warps the server has sent so far (OnlineWorld.teleports): a placement during one is a teleport, not a correction. */
  teleports?: number;
}

export interface MovementPacketEvent {
  kind: 'addNpc' | 'outOfScope' | 'walked' | 'moved';
  time: number;
  id: number;
  x?: number;
  y?: number;
  targetX?: number;
  targetY?: number;
  type?: number;
}

const instances = new WeakMap<Character, number>();
let nextInstance = 1;
function instanceOf(c: Character): number {
  let n = instances.get(c);
  if (n === undefined) { n = nextInstance++; instances.set(c, n); }
  return n;
}

export interface MovementFrameLog {
  frame?: number;
  time: number;
  dt: number;
  now?: number | null;
  wallDt?: number | null;
  budget?: number;
  map?: number | null;
  teleports?: number;
  hero: CharacterMovementSample | null;
  monsters: CharacterMovementSample[];
}

export interface AngleSnapEvent {
  time: number;
  id: number;
  name: string;
  deltaDeg: number;
  pathLength: number;
}

export interface StopWalkFlipEvent {
  time: number;
  id: number;
  name: string;
  frames: number;
  fromAction: number;
  briefAction: number;
  toAction: number;
}

/** What moved a character between two samples, as far as the recorder can tell. */
export type MovementCause = 'correction' | 'new-path' | 'none';

export interface PositionJumpEvent {
  time: number;
  frame?: number;
  id: number;
  name: string;
  distance: number;
  reversal: boolean;
  /** The kind of the character ('player', 'monster'), so a check can treat the hero and server-driven monsters apart. */
  kind: string;
  /** The server put the character at a position (ObjectMoved) in the last two samples: a correction, not a snap the client made. */
  serverCorrection: boolean;
  /** Seconds since the previous sample of this character, and the speed the step implies (units per second). */
  gap: number;
  speed: number;
  cause?: MovementCause;
  reversalKind?: 'backtrack' | 'correction' | 'unexplained' | null;
  allowed?: number;
  budget?: number;
}

export interface TurnEvent {
  time: number;
  frame: number;
  id: number;
  name: string;
  distance: number;
  cause: MovementCause;
}

export interface RelocationEvent {
  time: number;
  frame: number;
  id: number;
  name: string;
  distance: number;
}

export interface UnverifiedEvent {
  time: number;
  frame: number;
  id: number;
  name: string;
  reason: 'frame-gap' | 'map-change' | 'new-instance';
  frames: number;
}

export interface MovementSummary {
  frames: number;
  durationSeconds: number;
  angleSnapsOver20Deg: number;
  stopWalkFlips: number;
  positionJumps: number;
  perMinute: {
    angleSnapsOver20Deg: number;
    stopWalkFlips: number;
    positionJumps: number;
  };
  events: {
    angleSnaps: AngleSnapEvent[];
    stopWalkFlips: StopWalkFlipEvent[];
    positionJumps: PositionJumpEvent[];
    turns: TurnEvent[];
    relocations: RelocationEvent[];
    unverified: UnverifiedEvent[];
  };
}

function wrapSignedRadians(delta: number): number {
  let d = delta % TWO_PI;
  if (d > Math.PI) d -= TWO_PI;
  else if (d < -Math.PI) d += TWO_PI;
  return d;
}

function isWalkOrRunAction(kind: string, action: number): boolean {
  if (kind !== 'player') return action === MonsterAction.WALK || action === 10;
  const A = PlayerActions;
  return (
    (action >= A.WALK_MALE && action <= A.RUN_RIDE_WEAPON) ||
    action === A.FLY_RIDE || action === A.FLY_RIDE_WEAPON ||
    action === A.DARKLORD_WALK || action === A.RUN_RIDE_HORSE ||
    (action >= A.FENRIR_RUN && action <= A.FENRIR_RUN_ONE_LEFT_ELF) ||
    (action >= A.FENRIR_WALK && action <= A.FENRIR_WALK_ONE_LEFT) ||
    action === A.WALK_TWO_HAND_SWORD_TWO || action === A.RUN_TWO_HAND_SWORD_TWO ||
    action === A.RAGE_UNI_RUN || action === A.RAGE_UNI_RUN_ONE_RIGHT ||
    (action >= A.RAGE_FENRIR_WALK && action <= A.RAGE_FENRIR_RUN_ONE_LEFT)
  );
}

function isStopAction(kind: string, action: number): boolean {
  if (kind !== 'player') return action === MonsterAction.STOP || action === 1;
  const A = PlayerActions;
  return (
    (action >= A.STOP_MALE && action <= A.STOP_RIDE_WEAPON) ||
    action === A.DARKLORD_STAND || action === A.STOP_RIDE_HORSE ||
    (action >= A.FENRIR_STAND && action <= A.FENRIR_STAND_ONE_LEFT) ||
    action === A.STOP_TWO_HAND_SWORD_TWO || action === A.RAGE_UNI_STOP_ONE_RIGHT ||
    (action >= A.RAGE_FENRIR_STAND && action <= A.RAGE_FENRIR_STAND_ONE_LEFT) ||
    action === A.STOP_RAGEFIGHTER
  );
}

function sampleCharacter(c: Character): CharacterMovementSample {
  const gp = (c as unknown as { group?: { position?: { x: number; y: number } } }).group?.position;
  const end = c.path.length > 0 ? c.path[c.path.length - 1] : null;
  return {
    id: c.id,
    name: c.name,
    kind: c.kind,
    x: Math.round(c.position.x * 100) / 100,
    y: Math.round(c.position.y * 100) / 100,
    rx: Math.round((gp?.x ?? c.position.x) * 100) / 100,
    ry: Math.round((gp?.y ?? c.position.y) * 100) / 100,
    angle: Math.round(c.angle * 10000) / 10000,
    action: c.action,
    animTime: Math.round(c.time * 1000) / 1000,
    pathLength: c.path.length,
    corrections: c.serverCorrections ?? 0,
    instance: instanceOf(c),
    pathLoads: c.pathLoads ?? 0,
    goalX: end ? end.x * 100 + 50 : null,
    goalY: end ? end.y * 100 + 50 : null,
  };
}

export class MovementRecorder {
  enabled = false;
  readonly logs: MovementFrameLog[] = [];
  readonly packets: MovementPacketEvent[] = [];
  private elapsed = 0;
  private frameNumber = 0;
  private lastNow: number | null = null;

  start(): void {
    this.logs.length = 0;
    this.packets.length = 0;
    this.elapsed = 0;
    this.frameNumber = 0;
    this.lastNow = null;
    this.enabled = true;
  }

  stop(): MovementSummary {
    this.enabled = false;
    return this.summarize();
  }

  clear(): void {
    this.logs.length = 0;
    this.packets.length = 0;
    this.elapsed = 0;
    this.frameNumber = 0;
    this.lastNow = null;
  }

  recordPacket(event: MovementPacketEvent): void {
    if (!this.enabled) return;
    this.packets.push(event);
  }

  recordFrame(dt: number, hero: Character | null, others: Iterable<Character> | undefined, info: MovementFrameInfo = {}): void {
    if (!this.enabled) return;
    this.elapsed += dt;
    const now = info.now ?? null;
    const wallDt = now !== null && this.lastNow !== null ? Math.round((now - this.lastNow) / 10) / 100 : null;
    if (now !== null) this.lastNow = now;
    const heroSample = hero ? sampleCharacter(hero) : null;
    const monsters: { character: Character; distSq: number }[] = [];
    if (others && hero) {
      const hx = hero.position.x, hy = hero.position.y;
      for (const c of others) {
        if (c.kind !== 'monster' || c.dead) continue;
        const dx = c.position.x - hx, dy = c.position.y - hy;
        monsters.push({ character: c, distSq: dx * dx + dy * dy });
      }
      monsters.sort((a, b) => a.distSq - b.distSq);
    }
    this.logs.push({
      frame: this.frameNumber++,
      time: Math.round(this.elapsed * 1000) / 1000,
      dt: Math.round(dt * 10000) / 10000,
      now: now === null ? null : Math.round(now * 10) / 10,
      wallDt,
      budget: Math.round((dt + Math.max(0, info.walkCatchUp ?? 0)) * 10000) / 10000,
      map: info.map ?? null,
      teleports: info.teleports ?? 0,
      hero: heroSample,
      monsters: monsters.slice(0, MAX_NEAREST_MONSTERS).map((m) => sampleCharacter(m.character)),
    });
  }

  summarize(): MovementSummary {
    interface Entry {
      index: number;
      frame: number;
      time: number;
      dt: number;
      budget: number;
      map: number | null;
      teleports: number;
      sample: CharacterMovementSample;
    }
    const byId = new Map<number, Entry[]>();
    this.logs.forEach((frame, index) => {
      const pushSample = (sample: CharacterMovementSample) => {
        let list = byId.get(sample.id);
        if (!list) { list = []; byId.set(sample.id, list); }
        list.push({
          index,
          frame: frame.frame ?? index,
          time: frame.time,
          dt: frame.dt,
          budget: frame.budget ?? frame.dt,
          map: frame.map ?? null,
          teleports: frame.teleports ?? 0,
          sample,
        });
      };
      if (frame.hero) pushSample(frame.hero);
      for (const m of frame.monsters) pushSample(m);
    });

    const angleSnaps: AngleSnapEvent[] = [];
    const stopWalkFlips: StopWalkFlipEvent[] = [];
    const positionJumps: PositionJumpEvent[] = [];
    const turns: TurnEvent[] = [];
    const relocations: RelocationEvent[] = [];
    const unverified: UnverifiedEvent[] = [];

    for (const [id, entries] of byId) {
      let prevVx = 0, prevVy = 0, prevStep = 0;
      let runAction = entries[0]?.sample.action ?? -1;
      let prevRunAction = -1;
      let runFrames = 0;

      for (let i = 0; i < entries.length; i++) {
        const entry = entries[i];
        const { time, dt, sample } = entry;
        if (sample.action === runAction) {
          runFrames++;
        } else {
          // Check if the completed run was a brief stop<->walk flip between walk and stop.
          const prevIsWalk = isWalkOrRunAction(sample.kind, prevRunAction);
          const prevIsStop = isStopAction(sample.kind, prevRunAction);
          const briefIsWalk = isWalkOrRunAction(sample.kind, runAction);
          const briefIsStop = isStopAction(sample.kind, runAction);
          const nextIsWalk = isWalkOrRunAction(sample.kind, sample.action);
          const nextIsStop = isStopAction(sample.kind, sample.action);
          if (
            prevRunAction >= 0 &&
            runFrames > 0 &&
            runFrames <= BRIEF_FLIP_MAX_FRAMES &&
            ((prevIsWalk && briefIsStop && nextIsWalk) || (prevIsStop && briefIsWalk && nextIsStop))
          ) {
            stopWalkFlips.push({
              time, id, name: sample.name, frames: runFrames,
              fromAction: prevRunAction, briefAction: runAction, toAction: sample.action,
            });
          }
          prevRunAction = runAction;
          runAction = sample.action;
          runFrames = 1;
        }

        if (i === 0) continue;
        const prev = entries[i - 1];
        if (sample.instance !== prev.sample.instance) {
          unverified.push({ time, frame: entry.frame, id, name: sample.name, reason: 'new-instance', frames: 0 });
        }
        if (entry.map !== null && prev.map !== null && entry.map !== prev.map) {
          unverified.push({ time, frame: entry.frame, id, name: sample.name, reason: 'map-change', frames: 0 });
          prevVx = 0; prevVy = 0; prevStep = 0;
          continue;
        }
        // Skip gaps where a monster left and re-entered the top-5 list later.
        const missingFrames = entry.index - prev.index - 1;
        if (missingFrames > 0 || time - prev.time > Math.max(0.25, dt * 4)) {
          if (missingFrames > 0) unverified.push({ time, frame: entry.frame, id, name: sample.name, reason: 'frame-gap', frames: missingFrames });
          prevVx = 0; prevVy = 0; prevStep = 0;
          continue;
        }

        const deltaDeg = Math.abs(wrapSignedRadians(sample.angle - prev.sample.angle)) * RAD_TO_DEG;
        if (deltaDeg > 20) {
          angleSnaps.push({
            time, id, name: sample.name,
            deltaDeg: Math.round(deltaDeg * 10) / 10,
            pathLength: sample.pathLength,
          });
        }

        const dx = sample.rx - prev.sample.rx;
        const dy = sample.ry - prev.sample.ry;
        const step = Math.hypot(dx, dy);
        const placed = sample.corrections !== prev.sample.corrections;
        if (placed && entry.teleports !== prev.teleports) {
          relocations.push({ time, frame: entry.frame, id, name: sample.name, distance: Math.round(step * 100) / 100 });
          prevVx = 0; prevVy = 0; prevStep = 0;
          continue;
        }

        const allowed = Math.max(18, 450 * Math.max(entry.budget, 1 / 60));
        const snap = step > allowed;
        const serverCorrection = placed
          || sample.corrections !== (entries[i - 2] ?? prev).sample.corrections
          || sample.instance !== (entries[i - 2] ?? prev).sample.instance;
        const newPath = (sample.pathLoads ?? 0) !== (prev.sample.pathLoads ?? 0);
        const cause: MovementCause = placed ? 'correction' : newPath ? 'new-path' : 'none';
        const backwards =
          prevStep > 0.5 && step > 0.5 &&
          prev.sample.pathLength > 0 && sample.pathLength > 0 &&
          dx * prevVx + dy * prevVy < -0.5 * step * prevStep;

        let reversal = false;
        let reversalKind: PositionJumpEvent['reversalKind'] = null;
        if (backwards) {
          if (cause === 'new-path' && sample.goalX != null && sample.goalY != null) {
            const ahead = (sample.goalX - sample.rx) * prevVx + (sample.goalY - sample.ry) * prevVy >= 0;
            if (ahead) { reversal = true; reversalKind = 'backtrack'; }
          } else if (cause === 'correction' || serverCorrection) {
            reversal = true; reversalKind = 'correction';
          } else {
            reversal = true; reversalKind = 'unexplained';
          }
          if (!reversal && !snap) {
            turns.push({ time, frame: entry.frame, id, name: sample.name, distance: Math.round(step * 100) / 100, cause });
          }
        }

        if (snap || reversal) {
          const gap = time - prev.time;
          positionJumps.push({
            time, frame: entry.frame, id, name: sample.name,
            distance: Math.round(step * 100) / 100,
            reversal,
            kind: sample.kind,
            serverCorrection,
            gap: Math.round(gap * 10000) / 10000,
            speed: gap > 0 ? Math.round(step / gap) : 0,
            cause,
            reversalKind,
            allowed: Math.round(allowed * 100) / 100,
            budget: entry.budget,
          });
        }
        if (placed) { prevVx = 0; prevVy = 0; prevStep = 0; }
        else { prevVx = dx; prevVy = dy; prevStep = step; }
      }
    }

    const durationSeconds = this.logs.length > 1 ? this.logs[this.logs.length - 1].time - this.logs[0].time : 0;
    const perMin = (count: number) => (durationSeconds > 0 ? Math.round((count * 60 / durationSeconds) * 10) / 10 : 0);
    return {
      frames: this.logs.length,
      durationSeconds: Math.round(durationSeconds * 100) / 100,
      angleSnapsOver20Deg: angleSnaps.length,
      stopWalkFlips: stopWalkFlips.length,
      positionJumps: positionJumps.length,
      perMinute: {
        angleSnapsOver20Deg: perMin(angleSnaps.length),
        stopWalkFlips: perMin(stopWalkFlips.length),
        positionJumps: perMin(positionJumps.length),
      },
      events: { angleSnaps, stopWalkFlips, positionJumps, turns, relocations, unverified },
    };
  }
}
