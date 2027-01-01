// Decides what a click on an NPC proved. Pure functions over what the sweep observed (no browser): the baseline taken after the
// warp, the game's own pick, the packets of the connection since the baseline and the screen afterwards. A PASS needs the
// whole chain: baseline -> the right NPC picked -> TalkToNpcRequest (C3 30) with that NPC's id -> a reply that belongs to it
// (ObjectMessage C1 01 with its id, or NpcWindowResponse C3 30) -> the matching presentation (balloon with its text over the
// right speaker, or the window of that kind). Everything else is a class naming where the chain broke. Packets that belong
// to nothing (Welcome text, events, background chat, windows that were open already) are returned as noise, never as proof.

export type SweepClass =
  | 'PASS' | 'PROBE_ERROR' | 'HITBOX' | 'PATHFINDING' | 'PACKET_SEND' | 'NO_CORRELATED_REPLY'
  | 'RENDERING' | 'UNIMPLEMENTED' | 'EXPECTED_REFUSAL' | 'DEFERRED_INSTANCE' | 'WANDERING_ABSENT';

/** One frame of the game connection, as the observer saw it (a monotonic sequence number over the whole page). */
export interface Wire {
  dir: 'tx' | 'rx';
  /** Increases by one per frame, never resets: the cursor of a probe is the sequence number at its baseline. */
  seq: number;
  /** Which game connection (a reconnect starts a new one). */
  gen: number;
  bytes: ArrayLike<number>;
}

export interface Cell { x: number; y: number }

export interface Target {
  season: string;
  map: number;
  /** The instance the NPC lives in; null on a normal map. */
  instance: string | null;
  /** `${map}:${npcType}:${x},${y}`, the spawn the probe asked for. */
  spawnKey: string;
  x: number;
  y: number;
  npcType: number;
  /** The runtime object id of the NPC found in view; null when none was found at the spawn. */
  runtimeId: number | null;
  name: string;
  /** NPCs that only exist while an instance runs (not probed here). */
  deferredInstance?: boolean;
  /** A refusal this NPC gives on purpose (e.g. a level or state rule): the text must match. */
  expectedRefusal?: RegExp;
  /** The UI classes a reply may open instead of the table's (WINDOW_UI). */
  expectedUi?: string[];
  /**
   * A wandering merchant (the server spawns it on a timer, SpawnTrigger.Wandering): not being in view at its spawn is no finding.
   * See WANDERING_NPCS.
   */
  wandering?: boolean;
  /**
   * The NPC is silent on the server on purpose and the desktop opens a dialog of its own on the click (the Barracks of Balgass
   * Gatekeeper and Werewolf Quarrel): the UI classes that dialog has. See CLIENT_DIALOG_NPCS.
   */
  clientDialog?: string[];
  /** The map the NPC takes the hero to. */
  expectedTransition?: { toMap: number; toCell?: Cell; tolerance?: number };
}

export interface Baseline {
  seq: number;
  gen: number;
  mapNumber: number | null;
  heroCell: Cell | null;
  /** The warp finished: right map, the hero in place, the world and the NPC loaded. */
  worldReady: boolean;
  /** Windows open at the baseline (other than the HUD): none may be, else a new one can't be told from an old one. */
  staleUi: string[];
}

export interface Pick {
  clicked: boolean;
  /** What the game picked at the click. */
  pickedId: number | null;
  pickedKind: string | null;
  pickedNpcType: number | null;
  /** The NPC's click point is on the screen in front of the camera. */
  inView: boolean;
  reason?: string;
}

export interface Observation {
  baseline: Baseline | null;
  pick: Pick | null;
  /** The hero arrived (or was in reach already), or the walk timed out. */
  path: 'ok' | 'timeout' | 'none';
  /** Every game-connection frame since the baseline's sequence number (older ones are not given). */
  wire: Wire[];
  /** The windows open now (non-HUD). */
  uiAfter: string[];
  /** The system and chat lines added since the baseline. */
  chatAfter: string[];
  /** The speech balloons now (__game.debug.speechBubbles()). */
  balloons: { id: number; name: string; text: string }[];
  /** The balloon text found in the page over the target's label, or null when the label isn't there. */
  domBalloonText: string | null;
  mapAfter: number | null;
  heroCellAfter: Cell | null;
  /** The observer failed or was lost (the page reloaded, the hook is gone). */
  observerLost?: boolean;
}

export interface Noise { kind: string; detail: string }

export interface Verdict {
  class: SweepClass;
  reason: string;
  /** The facts the verdict rests on. */
  evidence: Record<string, unknown>;
  /** What arrived but proves nothing. */
  noise: Noise[];
}

export type Decoded =
  | { kind: 'talk'; npcId: number }
  | { kind: 'objectMessage'; objectId: number; text: string }
  | { kind: 'npcWindow'; window: number }
  | { kind: 'mapChanged' }
  | { kind: 'chat'; text: string }
  | { kind: 'notice'; text: string }
  | { kind: 'd1State' }
  | { kind: 'event'; code: number }
  | { kind: 'other'; code: number };

/**
 * Window kinds (NpcWindow of ServerToClientPackets.xml, byte 3 of C3 30) and the document the web game shows for each, as the
 * host's class (`rml-<document>`, from `ui/rml.ts`; the game's dialogs are `rml-generic_menu_dialog` / `rml-generic_confirm_dialog`)
 * or a panel id. A kind lists every UI the web may show first; the probe passes when one of them is open (the bag,
 * `rml-my_inventory`, opens beside the shop, the vault and the mix windows and is not part of the answer). Read from the code:
 *   0, 1     Merchant            ui/itemWindows.ts syncVault: bag + `npc_shop` (not `purchase_shop`: that is a player's store)
 *   2        Vault               syncVault: bag + `storage`
 *   3, 7, 17, 18 (confirm first), 19, 21, 22   ui/mixWindow.ts MIX_NPC_WINDOWS: `mix_inventory` (3 asks the method after it opens)
 *   23, 24   Seed Master / Researcher: a method menu first (`chooseInGame`), then `mix_inventory`
 *   9        Lahap: a menu (`chooseInGame`) of the jewel mixes
 *   37       Julia: a question (`confirmInGame`) "warp to Loren Market?"
 *   4, 6, 20, 33, 35, 36   the event entry windows (ui/eventWindows.ts, instanceEventWindows.ts, duelAndGens.ts)
 */
export const WINDOW_UI: Record<number, string[]> = {
  0: ['rml-npc_shop'], 1: ['rml-npc_shop'], 2: ['rml-storage'], 3: ['rml-mix_inventory'],
  4: ['rml-devil_square_enter'], 6: ['rml-blood_castle_enter'], 7: ['rml-mix_inventory'], 9: ['rml-generic_menu_dialog'],
  17: ['rml-mix_inventory'], 18: ['rml-generic_confirm_dialog', 'rml-mix_inventory'], 19: ['rml-mix_inventory'],
  20: ['rml-cursed_temple_enter'], 21: ['rml-mix_inventory'], 22: ['rml-mix_inventory'],
  23: ['rml-generic_menu_dialog', 'rml-mix_inventory'], 24: ['rml-generic_menu_dialog', 'rml-mix_inventory'],
  33: ['rml-duel_watch'], 35: ['rml-doppelganger_enter'], 36: ['rml-empire_guardian_enter'], 37: ['rml-generic_confirm_dialog'],
};

/**
 * Kinds the web answers with a chat line saying it is not supported (ui/npcWindows.ts): a real gap of the web game, not a
 * probe error. The kind and what the web does are in the verdict.
 */
export const WINDOW_NOT_SUPPORTED: Record<number, string> = {
  25: 'Stat Re-Initializer: the web only writes "not yet supported" and closes the NPC',
  38: 'Lucky Item Combination: the web only writes "not yet supported" and closes the NPC',
};

/**
 * NPC numbers the server spawns on a timer (SpawnTrigger.Wandering in Persistence/Initialization: Marlon 229, Zyro 568, the
 * Crywolf merchant 248, the Lorencia merchant 250). Out of its window the NPC is not in the world, so "not in view" is expected.
 */
export const WANDERING_NPCS: ReadonlySet<number> = new Set([229, 248, 250, 568]);

/**
 * NPCs whose click the desktop answers with a local dialog and the server with nothing (ZzzInterface.cpp, the third class change
 * quest: Quarrel 407 asks to enter the Barracks, the Gatekeeper 408 asks to enter the Refuge; the server plug-ins only mark the
 * talk as handled). The web has to open the same confirm dialog.
 */
export const CLIENT_DIALOG_NPCS: Readonly<Record<number, string[]>> = {
  407: ['rml-generic_confirm_dialog'],
  408: ['rml-generic_confirm_dialog'],
};

const text = (bytes: ArrayLike<number>, from: number): string => {
  let out = '';
  for (let i = from; i < bytes.length && bytes[i] !== 0; i++) out += String.fromCharCode(bytes[i]);
  try { return decodeURIComponent(escape(out)); } catch { return out; }
};

export const normalizeText = (value: string): string => value.replace(/\s+/g, ' ').trim().toLowerCase();

/** Reads a frame by its header: C1/C3 have a one-byte length, C2/C4 two. */
export function decodeWire(frame: Wire): Decoded {
  const b = frame.bytes;
  const long = b[0] === 0xc2 || b[0] === 0xc4;
  const code = b[long ? 3 : 2];
  const sub = b[long ? 4 : 3];
  if (frame.dir === 'tx') {
    if (b[0] === 0xc3 && code === 0x30 && b.length >= 5) return { kind: 'talk', npcId: (b[3] << 8) | b[4] };
    return { kind: 'other', code };
  }
  if (b[0] === 0xc1 && code === 0x01 && b.length >= 6) return { kind: 'objectMessage', objectId: ((b[3] << 8) | b[4]) & 0x7fff, text: text(b, 5) };
  if (b[0] === 0xc3 && code === 0x30) return { kind: 'npcWindow', window: sub };
  if (b[0] === 0xc3 && code === 0x1c && sub === 0x0f) return { kind: 'mapChanged' };
  if (b[0] === 0xc1 && code === 0xd1 && sub === 0x00) return { kind: 'd1State' };
  if (b[0] === 0xc1 && (code === 0x00 || code === 0x04)) return { kind: 'chat', text: text(b, code === 0x00 ? 13 : 5) };
  if (b[0] === 0xc1 && code === 0x0d) return { kind: 'notice', text: text(b, 5) };
  if ([0xbf, 0xf9, 0xf6, 0xa1, 0xa2, 0x54, 0x55, 0x31, 0xbc].includes(code)) return { kind: 'event', code };
  return { kind: 'other', code };
}

const noiseOf = (frame: Wire, decoded: Decoded): Noise | null => {
  switch (decoded.kind) {
    case 'chat': return { kind: /^welcome to /i.test(decoded.text.trim()) ? 'welcome' : 'background chat', detail: decoded.text };
    case 'notice': return { kind: 'notice', detail: decoded.text };
    case 'event': return { kind: 'event', detail: `code ${decoded.code.toString(16)} seq ${frame.seq}` };
    case 'mapChanged': return { kind: 'warp', detail: `seq ${frame.seq}` };
    case 'objectMessage': return { kind: 'objectMessage', detail: `object ${decoded.objectId}: ${decoded.text}` };
    case 'npcWindow': return { kind: 'npcWindow', detail: `kind ${decoded.window} seq ${frame.seq}` };
    default: return null;
  }
};

const verdict = (cls: SweepClass, reason: string, evidence: Record<string, unknown>, noise: Noise[]): Verdict => ({ class: cls, reason, evidence, noise });

/** Which class an NPC that only exists in an instance gets, without a probe. */
export function classifyDeferred(target: Target): Verdict | null {
  return target.deferredInstance || target.instance !== null
    ? verdict('DEFERRED_INSTANCE', `the NPC lives in instance ${target.instance ?? '(event)'}, which this sweep doesn't run`, { spawnKey: target.spawnKey }, [])
    : null;
}

/** Whether the baseline can be trusted as the point everything after it is read from. */
export function baselineProblem(target: Target, baseline: Baseline | null): string | null {
  if (!baseline) return 'no baseline: the warp was never confirmed';
  if (!baseline.worldReady) return 'baseline taken before the world and the NPC were ready';
  if (baseline.mapNumber !== target.map) return `baseline on map ${baseline.mapNumber}, expected ${target.map}`;
  if (baseline.staleUi.length > 0) return `windows still open at the baseline: ${baseline.staleUi.join(', ')}`;
  return null;
}

/** The chain of one click. See the file's header for the order of the checks. */
export function classifyAttempt(target: Target, obs: Observation): Verdict {
  const deferred = classifyDeferred(target);
  if (deferred) return deferred;
  const noise: Noise[] = [];
  const evidence: Record<string, unknown> = { spawnKey: target.spawnKey, runtimeId: target.runtimeId, npcType: target.npcType };

  // 1. Can the probe be trusted at all?
  if (obs.observerLost) return verdict('PROBE_ERROR', 'the packet observer was lost during the probe', evidence, noise);
  // A wandering merchant that is not there after a confirmed warp is no finding (a warp that never happened still is).
  if (target.runtimeId === null && target.wandering && obs.baseline && obs.baseline.mapNumber === target.map) {
    return verdict('WANDERING_ABSENT', `wandering NPC ${target.npcType} is not in the world at this moment (the server spawns it on a timer)`, evidence, noise);
  }
  const problem = baselineProblem(target, obs.baseline);
  if (problem) return verdict('PROBE_ERROR', problem, evidence, noise);
  const baseline = obs.baseline as Baseline;
  if (target.runtimeId === null) return verdict('PROBE_ERROR', `no NPC ${target.npcType} found in view at spawn ${target.spawnKey}`, evidence, noise);
  const runtimeId = target.runtimeId;

  // The cursor: only frames after the baseline, only of its connection. A new connection (reconnect) breaks the probe.
  const frames = obs.wire.filter((f) => f.seq > baseline.seq);
  if (frames.some((f) => f.gen !== baseline.gen)) {
    return verdict('PROBE_ERROR', 'the game connection changed after the baseline (a reconnect)', { ...evidence, generations: [...new Set(frames.map((f) => f.gen))] }, noise);
  }
  for (let i = 1; i < frames.length; i++) {
    if (frames[i].seq <= frames[i - 1].seq) return verdict('PROBE_ERROR', 'the observer\'s sequence numbers are not increasing', evidence, noise);
  }
  const decoded = frames.map((frame) => ({ frame, d: decodeWire(frame) }));

  // 2. The click: did the game pick this NPC?
  const pick = obs.pick;
  evidence.pick = pick;
  if (!pick || !pick.clicked) return verdict('HITBOX', pick?.reason ?? 'no click point (no pick box in view)', evidence, noise);
  if (pick.pickedId !== runtimeId || pick.pickedKind !== 'npc' || pick.pickedNpcType !== target.npcType) {
    return verdict('HITBOX', `the click picked ${pick.pickedKind ?? 'nothing'} #${pick.pickedId ?? '-'} (type ${pick.pickedNpcType ?? '-'}), not NPC #${runtimeId} (type ${target.npcType})`, evidence, noise);
  }

  // 3. The request: a TalkToNpcRequest with this NPC's id.
  const talks = decoded.filter((x) => x.d.kind === 'talk') as { frame: Wire; d: Extract<Decoded, { kind: 'talk' }> }[];
  const right = talks.filter((x) => x.d.npcId === runtimeId);
  const wrong = talks.filter((x) => x.d.npcId !== runtimeId);
  evidence.talkRequests = talks.map((x) => ({ seq: x.frame.seq, npcId: x.d.npcId }));
  if (right.length > 0 && wrong.length > 0) {
    return verdict('PROBE_ERROR', `talk requests to other NPCs (${wrong.map((x) => x.d.npcId).join(', ')}) mixed with this one: the reply can't be attributed`, evidence, noise);
  }
  if (right.length === 0) {
    if (obs.path === 'timeout') return verdict('PATHFINDING', 'the hero never got within reach (the walk timed out) and no talk request went out', evidence, noise);
    return verdict('PACKET_SEND', wrong.length > 0 ? `TalkToNpcRequest went to NPC id ${wrong[0].d.npcId}, not ${runtimeId}` : 'no TalkToNpcRequest (C3 30) was sent', evidence, noise);
  }
  if (obs.path === 'timeout') noise.push({ kind: 'path', detail: 'the walk timed out, but the request was sent' });
  const sentAt = right[0].frame.seq;
  evidence.sentAt = sentAt;

  // 4. The reply: only frames after the request count. A window answer before it can't be told from a late one of an earlier probe.
  const before = decoded.filter((x) => x.frame.dir === 'rx' && x.frame.seq < sentAt);
  const lateWindow = before.find((x) => x.d.kind === 'npcWindow' || x.d.kind === 'd1State');
  if (lateWindow) return verdict('PROBE_ERROR', `a window answer (seq ${lateWindow.frame.seq}) arrived before this probe's request (seq ${sentAt}): a late reply of an earlier click`, evidence, noise);
  for (const x of before) { const n = noiseOf(x.frame, x.d); if (n) noise.push(n); }

  const after = decoded.filter((x) => x.frame.dir === 'rx' && x.frame.seq > sentAt);
  const mine = after.filter((x) => x.d.kind === 'objectMessage' && x.d.objectId === runtimeId && x.d.text.trim() !== '');
  const windows = after.filter((x) => x.d.kind === 'npcWindow' || x.d.kind === 'd1State');
  const moved = after.filter((x) => x.d.kind === 'mapChanged' && target.expectedTransition !== undefined);
  for (const x of after) {
    const n = noiseOf(x.frame, x.d);
    const isProof = mine.includes(x) || windows.includes(x) || (moved.includes(x) && target.expectedTransition !== undefined);
    if (n && !isProof) noise.push(n);
  }

  // The system lines are checked for refusals this NPC gives on purpose, and for "not implemented".
  const notImplemented = obs.chatAfter.find((line) => /not implemented|has nothing to say right now|not available right now/i.test(line));
  const refusal = target.expectedRefusal ? obs.chatAfter.find((line) => (target.expectedRefusal as RegExp).test(line)) : undefined;
  evidence.replies = { objectMessages: mine.length, windows: windows.length, transitions: moved.length };

  if (mine.length === 0 && windows.length === 0 && !(target.expectedTransition && moved.length > 0)) {
    if (target.clientDialog) {
      const opened = obs.uiAfter.filter((ui) => !baseline.staleUi.includes(ui));
      evidence.openedUi = opened;
      return opened.some((ui) => (target.clientDialog as string[]).includes(ui))
        ? verdict('PASS', `client-side dialog ${opened.join(', ')} (the server stays silent, as for the desktop)`, evidence, noise)
        : verdict('UNIMPLEMENTED', `the desktop opens its own dialog (${target.clientDialog.join(' or ')}) and the server says nothing; the web opened ${opened.length > 0 ? opened.join(', ') : 'nothing'}`, evidence, noise);
    }
    if (refusal) return verdict('EXPECTED_REFUSAL', `refused as expected: "${refusal}"`, evidence, noise);
    if (notImplemented) return verdict('UNIMPLEMENTED', `the server says: "${notImplemented}"`, evidence, noise);
    return verdict('NO_CORRELATED_REPLY', `no reply that belongs to NPC #${runtimeId} after the request (the page's own lines and other packets don't count)`, evidence, noise);
  }

  // 5. The presentation.
  if (windows.length > 0) {
    const first = windows[0].d;
    if (first.kind === 'd1State' && !target.expectedUi) return verdict('PROBE_ERROR', 'a D1 00 dialog answer without an expected UI in the target', evidence, noise);
    const kind = first.kind === 'npcWindow' ? first.window : -1;
    evidence.windowKind = kind;
    if (!target.expectedUi && WINDOW_NOT_SUPPORTED[kind]) {
      return verdict('UNIMPLEMENTED', `window kind ${kind}: ${WINDOW_NOT_SUPPORTED[kind]}`, evidence, noise);
    }
    const expected = target.expectedUi ?? WINDOW_UI[kind];
    const opened = obs.uiAfter.filter((ui) => !baseline.staleUi.includes(ui));
    evidence.openedUi = opened;
    if (!expected) {
      return opened.length > 0
        ? verdict('UNIMPLEMENTED', `no UI expectation recorded for window kind ${kind}; opened ${opened.join(', ')}: add it to WINDOW_UI after reading it`, evidence, noise)
        : verdict('UNIMPLEMENTED', `window kind ${kind} answered, no UI opened`, evidence, noise);
    }
    if (opened.length === 0) return verdict('RENDERING', `right packet (window kind ${kind}) but no new UI opened; expected ${expected.join(' or ')}`, evidence, noise);
    if (!opened.some((ui) => expected.includes(ui))) return verdict('RENDERING', `right packet (window kind ${kind}) but the UI opened is ${opened.join(', ')}; expected ${expected.join(' or ')}`, evidence, noise);
    const shown = `window kind ${kind} -> ${opened.join(', ')}`;
    return moved.length > 0 ? transitionOr(target, obs, baseline, true, evidence, noise, shown) : verdict('PASS', shown, evidence, noise);
  }

  if (mine.length > 0) {
    const message = (mine[0].d as Extract<Decoded, { kind: 'objectMessage' }>).text;
    evidence.message = message;
    const balloon = obs.balloons.find((b) => normalizeText(b.text) === normalizeText(message));
    if (!balloon) return verdict('RENDERING', `ObjectMessage "${message}" arrived but no balloon shows that text`, { ...evidence, balloons: obs.balloons }, noise);
    if (balloon.id !== runtimeId) return verdict('RENDERING', `the balloon with that text is over #${balloon.id} (${balloon.name}), not the speaker #${runtimeId}`, { ...evidence, balloons: obs.balloons }, noise);
    if (pick.inView && (obs.domBalloonText === null || normalizeText(obs.domBalloonText) !== normalizeText(message))) {
      return verdict('RENDERING', `the NPC is in view but the page shows ${obs.domBalloonText === null ? 'no balloon' : `"${obs.domBalloonText}"`} over it`, evidence, noise);
    }
    const shown = `balloon "${message}" over #${runtimeId}`;
    return moved.length > 0 ? transitionOr(target, obs, baseline, true, evidence, noise, shown) : verdict('PASS', shown, evidence, noise);
  }

  // A transition without a window or a message (the NPC warps at once).
  return transitionOr(target, obs, baseline, true, evidence, noise, 'transition');
}

function transitionOr(target: Target, obs: Observation, baseline: Baseline, sawWarp: boolean, evidence: Record<string, unknown>, noise: Noise[], what: string): Verdict {
  const expected = target.expectedTransition;
  if (!expected) return verdict('PASS', what, evidence, noise);
  evidence.transition = { toMap: expected.toMap, mapBefore: baseline.mapNumber, mapAfter: obs.mapAfter, cellAfter: obs.heroCellAfter, serverWarp: sawWarp };
  if (baseline.mapNumber === expected.toMap) {
    return verdict('PROBE_ERROR', `the baseline is already on map ${expected.toMap}: nothing proves the NPC took the hero there`, evidence, noise);
  }
  if (!sawWarp) return verdict('NO_CORRELATED_REPLY', `no MapChanged (C3 1C 0F) from the server after the request; the map is ${obs.mapAfter}`, evidence, noise);
  if (obs.mapAfter !== expected.toMap) return verdict('NO_CORRELATED_REPLY', `the server warped, but to map ${obs.mapAfter}, not ${expected.toMap}`, evidence, noise);
  const cell = expected.toCell;
  if (cell && obs.heroCellAfter) {
    const tolerance = expected.tolerance ?? 2;
    if (Math.hypot(obs.heroCellAfter.x - cell.x, obs.heroCellAfter.y - cell.y) > tolerance) {
      return verdict('NO_CORRELATED_REPLY', `arrived at (${obs.heroCellAfter.x},${obs.heroCellAfter.y}), not within ${tolerance} of (${cell.x},${cell.y})`, evidence, noise);
    }
  }
  return verdict('PASS', `${what}; warped to map ${expected.toMap}`, evidence, noise);
}
