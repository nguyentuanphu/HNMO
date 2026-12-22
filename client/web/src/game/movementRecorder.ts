// Per-frame movement recorder (behind window.__game.debug, off by default): logs for the hero and
// the 5 nearest monsters their time, position, angle, action, animation time and path length, and
// counts angle snaps (> 20 degrees in one frame), brief stop<->walk flips and position jumps.
//
// A position change is judged against what the frame really moved: dt plus the walking time the frame cap left out
// (main.ts walkCatchUp), and only between consecutive samples of the same Character object on the same map (a monster
// leaving the 5 nearest, a respawn/re-add under the same id and a map change are not a step). Each event says what
// caused it: a server correction (placeAt), a new path (walk / walkStraightTo) or nothing the recorder saw; a turn the
// character's own new goal asks for is listed under events.turns and is not a reversal. Rendered group.position (rx, ry)
// is measured when available so visual easing snaps are still caught.

import type { Character } from './characters.js';
import { MonsterAction } from './monsterData.js';
import { PlayerActions } from './combatLook.js';

const RAD_TO_DEG = 180 / Math.PI;
const TWO_PI = Math.PI * 2;
const MAX_NEAREST_MONSTERS = 5;
const BRIEF_FLIP_MAX_FRAMES = 15;
/** A step never longer than this per second of movement (a run is about 300-450) and never judged below this length. */
const MAX_STEP_SPEED = 450;
const MIN_STEP_LIMIT = 18;
/** Maximum visual re-add easing speed in world units/s (online.ts: READD_MAX_OFFSET / READD_BLEND_SECONDS = 300 / 0.35). */
const MAX_READD_EASING_SPEED = Math.ceil(300 / 0.35);

export interface CharacterMovementSample {
  id: number;
  name: string;
  kind: string;
  x: number;
  y: number;
  rx?: number;
  ry?: number;
  /** Active visual draw offset (Character.currentDrawOffset) in world units. */
  ox?: number;
  oy?: number;
  angle: number;
  action: number;
  animTime: number;
  pathLength: number;
  /** Character.serverCorrections when sampled. */
  corrections?: number;
  /** Which Character object it was (a respawn or re-added character keeps its id but is a new object). */
  instance?: number;
  /** Aliases used by synthetic test fixtures. */
  generation?: number;
  placements?: number;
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
  frame: number;
  id: number;
  name: string;
  distance: number;
  /** A step back the character's own goal doesn't explain (see reversalKind); a legitimate turn is not one. */
  reversal: boolean;
  /** The kind of the character ('player', 'monster'), so a check can treat the hero and server-driven monsters apart. */
  kind: string;
  /** snap: further than the frame's budget allows; reversal; both when one step is both. */
  jumpKind: 'snap' | 'reversal' | 'snap+reversal';
  /** The server put the character at a position (ObjectMoved) in the last two samples: a correction, not a snap the client made. */
  serverCorrection: boolean;
  /** Walking time (seconds) for this step (dt + walkCatchUp budget), and the speed the step implies (units per second). */
  gap: number;
  speed: number;
  cause: MovementCause;
  /** For a reversal: backtrack = the new path starts back though its goal lies ahead; correction; unexplained = no new path. */
  reversalKind: 'backtrack' | 'correction' | 'unexplained' | null;
  /** The furthest a step may be in this frame, from its budget. */
  allowed: number;
  budget: number;
}

/** Selects unexpected monster jumps that exceeded the frame's step budget ('snap' or 'snap+reversal'), excluding short non-snap reversals and server corrections. */
export function selectMonsterSnapJumps(positionJumps: readonly PositionJumpEvent[]): PositionJumpEvent[] {
  return positionJumps.filter(
    (j) => j.kind === 'monster' && !j.serverCorrection && (j.jumpKind === 'snap' || j.jumpKind === 'snap+reversal'),
  );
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

function sampleCharacter(c: Character, instance: number): CharacterMovementSample {
  const gp = (c as unknown as { group?: { position?: { x: number; y: number } } }).group?.position;
  const drawOffset = (c as unknown as { currentDrawOffset?: { x: number; y: number } }).currentDrawOffset;
  const end = c.path.length > 0 ? c.path[c.path.length - 1] : null;
  return {
    id: c.id,
    name: c.name,
    kind: c.kind,
    x: Math.round(c.position.x * 100) / 100,
    y: Math.round(c.position.y * 100) / 100,
    rx: Math.round((gp?.x ?? c.position.x) * 100) / 100,
    ry: Math.round((gp?.y ?? c.position.y) * 100) / 100,
    ox: drawOffset ? Math.round(drawOffset.x * 100) / 100 : 0,
    oy: drawOffset ? Math.round(drawOffset.y * 100) / 100 : 0,
    angle: Math.round(c.angle * 10000) / 10000,
    action: c.action,
    animTime: Math.round(c.time * 1000) / 1000,
    pathLength: c.path.length,
    corrections: c.serverCorrections ?? 0,
    instance,
    pathLoads: c.pathLoads ?? 0,
    goalX: end ? end.x * 100 + 50 : null,
    goalY: end ? end.y * 100 + 50 : null,
  };
}

const sampleInstance = (s: CharacterMovementSample): number => s.instance ?? s.generation ?? 0;
const samplePlacements = (s: CharacterMovementSample): number => s.corrections ?? s.placements ?? 0;
const sampleRx = (s: CharacterMovementSample): number => s.rx ?? s.x;
const sampleRy = (s: CharacterMovementSample): number => s.ry ?? s.y;
const sampleOx = (s: CharacterMovementSample): number => s.ox ?? 0;
const sampleOy = (s: CharacterMovementSample): number => s.oy ?? 0;

export class MovementRecorder {
  enabled = false;
  readonly logs: MovementFrameLog[] = [];
  readonly packets: MovementPacketEvent[] = [];
  private elapsed = 0;
  private frameNumber = 0;
  private lastNow: number | null = null;
  private readonly instances = new WeakMap<Character, number>();
  private nextInstance = 1;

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

  private instanceOf(c: Character): number {
    let n = this.instances.get(c);
    if (n === undefined) { n = this.nextInstance++; this.instances.set(c, n); }
    return n;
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
    const heroSample = hero ? sampleCharacter(hero, this.instanceOf(hero)) : null;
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
      monsters: monsters.slice(0, MAX_NEAREST_MONSTERS).map((m) => sampleCharacter(m.character, this.instanceOf(m.character))),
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
    // One history per Character object (a respawn or re-add under the same id is another one).
    const byInstance = new Map<string, Entry[]>();
    this.logs.forEach((frame, index) => {
      const pushSample = (sample: CharacterMovementSample | null) => {
        if (!sample) return;
        const key = `${sampleInstance(sample)}:${sample.id}`;
        let list = byInstance.get(key);
        if (!list) { list = []; byInstance.set(key, list); }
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
      pushSample(frame.hero);
      for (const m of frame.monsters) pushSample(m);
    });
    // The same id in another object (respawn, rebuilt hero): the old history ends there, the new one starts unverified.
    const firstOfId = new Map<number, number>();
    for (const [, entries] of byInstance) {
      const first = entries[0];
      const seen = firstOfId.get(first.sample.id);
      if (seen === undefined || first.index < seen) firstOfId.set(first.sample.id, first.index);
    }

    const angleSnaps: AngleSnapEvent[] = [];
    const stopWalkFlips: StopWalkFlipEvent[] = [];
    const positionJumps: PositionJumpEvent[] = [];
    const turns: TurnEvent[] = [];
    const relocations: RelocationEvent[] = [];
    const unverified: UnverifiedEvent[] = [];

    for (const [, entries] of byInstance) {
      const id = entries[0].sample.id;
      let prevVx = 0, prevVy = 0, prevStep = 0;
      let runAction = entries[0]?.sample.action ?? -1;
      let prevRunAction = -1;
      let runFrames = 0;
      if (entries[0].index > (firstOfId.get(id) ?? 0)) {
        unverified.push({ time: entries[0].time, frame: entries[0].frame, id, name: entries[0].sample.name, reason: 'new-instance', frames: 0 });
      }

      for (let i = 0; i < entries.length; i++) {
        const entry = entries[i];
        const { time, sample } = entry;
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
        // Only two samples of neighbouring frames on one map are a step. A monster which left the 5 nearest for a while
        // or a map change leaves no step to judge: the history starts again, and the gap is kept as an event.
        if (entry.map !== prev.map) {
          prevVx = 0; prevVy = 0; prevStep = 0;
          unverified.push({ time, frame: entry.frame, id, name: sample.name, reason: 'map-change', frames: 0 });
          continue;
        }
        const missingFrames = entry.index - prev.index - 1;
        if (missingFrames > 0) {
          prevVx = 0; prevVy = 0; prevStep = 0;
          unverified.push({ time, frame: entry.frame, id, name: sample.name, reason: 'frame-gap', frames: missingFrames });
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

        const rx = sampleRx(sample), ry = sampleRy(sample);
        const dx = rx - sampleRx(prev.sample);
        const dy = ry - sampleRy(prev.sample);
        const step = Math.hypot(dx, dy);
        // Re-add visual easing (Character.drawOffset) shrinks toward 0 over dt at up to READD_MAX_OFFSET / READD_BLEND_SECONDS,
        // independently of walking (budget = dt + walkCatchUp).
        const easingStep = Math.hypot(sampleOx(sample) - sampleOx(prev.sample), sampleOy(sample) - sampleOy(prev.sample));
        const easingAllowance = easingStep > 0
          ? Math.min(easingStep + 0.05, MAX_READD_EASING_SPEED * Math.max(entry.dt, 0) + 0.05)
          : 0;
        // The frame moved the walks on by dt plus the time the frame cap left out (main.ts walkCatchUp).
        const budget = entry.budget;
        const allowed = Math.max(MIN_STEP_LIMIT, MAX_STEP_SPEED * Math.max(budget, 1 / 60) + easingAllowance);
        const snap = step > allowed;
        const placed = samplePlacements(sample) !== samplePlacements(prev.sample);
        if (placed && entry.teleports !== prev.teleports) {
          // The server warped it on this map: it stands somewhere else, which is no step to judge.
          relocations.push({ time, frame: entry.frame, id, name: sample.name, distance: Math.round(step * 100) / 100 });
          prevVx = 0; prevVy = 0; prevStep = 0;
          continue;
        }

        const serverCorrection = placed
          || samplePlacements(sample) !== samplePlacements((entries[i - 2] ?? prev).sample);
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
            // A new goal behind the character is a turn (the player clicked behind, the monster has a new target behind);
            // a new path which starts back though its goal lies ahead is a step to an old waypoint.
            const ahead = (sample.goalX - rx) * prevVx + (sample.goalY - ry) * prevVy >= 0;
            if (ahead) { reversal = true; reversalKind = 'backtrack'; }
          } else if (cause === 'correction') {
            reversal = true; reversalKind = 'correction';
          } else {
            reversal = true; reversalKind = 'unexplained';
          }
          if (!reversal && !snap) {
            turns.push({ time, frame: entry.frame, id, name: sample.name, distance: Math.round(step * 100) / 100, cause });
          }
        }

        if (snap || reversal) {
          // Use the step's walking budget (dt + walkCatchUp) so catch-up frames don't inflate speed above MAX_STEP_SPEED.
          const gap = budget > 0 ? budget : time - prev.time;
          positionJumps.push({
            time, frame: entry.frame, id, name: sample.name,
            distance: Math.round(step * 100) / 100,
            reversal,
            kind: sample.kind,
            jumpKind: snap && reversal ? 'snap+reversal' : snap ? 'snap' : 'reversal',
            serverCorrection,
            gap: Math.round(gap * 10000) / 10000,
            speed: gap > 0 ? Math.round(step / gap) : 0,
            cause,
            reversalKind,
            allowed: Math.round(allowed * 100) / 100,
            budget,
          });
        }
        // The step after a correction is the walk going on from where the server put the character, not a reversal of its own.
        if (cause === 'correction') { prevVx = 0; prevVy = 0; prevStep = 0; }
        else { prevVx = dx; prevVy = dy; prevStep = step; }
      }
    }

    positionJumps.sort((a, b) => a.time - b.time || a.id - b.id);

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
