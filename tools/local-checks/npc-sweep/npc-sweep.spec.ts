// On-demand probe, NOT a CI test (see README.md): clicks every NPC on every Season 6 map and says, per NPC, which link of the
// chain broke: baseline -> the game picked this NPC -> TalkToNpcRequest (C3 30) with its id -> a reply that belongs to it
// (ObjectMessage C1 01 with its id, NpcWindowResponse C3 30) -> its balloon or window. What a click proved is decided by
// response-evidence.ts (unit-tested: node --test response-evidence.test.mjs); this file only warps, clicks and records.
import fs from 'node:fs';
import path from 'node:path';
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors, dismissOnboarding } from '../../../client/web/tests/e2e/helpers.js';
import {
  classifyAttempt, classifyDeferred, decodeWire, WINDOW_UI, WANDERING_NPCS, CLIENT_DIALOG_NPCS,
  type Baseline, type Observation, type Pick, type SweepClass, type Target, type Verdict, type Wire,
} from './response-evidence.ts';

const REPO_ROOT = path.resolve(process.cwd(), '../..');
const MAPCHECK_DIR = path.join(REPO_ROOT, 'docs/audit/data/probes/mapcheck');
const SEASON = 'S6';

// Each phase has its own limit, so a slow walk, a slow server and a slow first draw are told apart.
const WARP_TIMEOUT = 15_000;
const PATH_TIMEOUT = 20_000;
/** The server answers a merchant 500 ms after the request (TalkNpcAction), so the response limit is well over that. */
const RESPONSE_TIMEOUT = 5_000;
const RENDER_TIMEOUT = 5_000;
/** The hero must still be at the warp's target after this long (the server's recovery from a blocked tile takes about 0.5 s). */
const WARP_SETTLE_MS = 1_500;
/** The terrain flags that stop walking (pathfinding.ts BLOCKING). */
const BLOCKING_FLAGS = 0x0004 | 0x0008;
/** A window of a known kind: the longest the web gets to show it (the first load of a document is slow on a busy machine). */
const RENDER_WINDOW_TIMEOUT = 15_000;

interface AuditRow { number: number; name: string; kind: string }
interface SpawnEntry { npc: number; x: number; y: number }
interface MapSpawns { file: string; spawns: SpawnEntry[] }
interface SweepTarget extends Target { mapFile: string }

// Instance/event-only maps where NPCs only exist during a scheduled instance run
const INSTANCE_ONLY_MAPS = new Set([11, 12, 13, 14, 15, 16, 17, 24, 25, 26, 27, 28, 29, 36, 45, 46, 47, 48, 49, 50, 52]);

function collectMapGroups(): { mapId: number; mapFile: string; npcs: SweepTarget[]; deferred: boolean }[] {
  const auditS6 = JSON.parse(fs.readFileSync(path.join(MAPCHECK_DIR, 'audit-s6.json'), 'utf8')) as { rows: AuditRow[] };
  const spawns = JSON.parse(fs.readFileSync(path.join(MAPCHECK_DIR, 'spawns.json'), 'utf8')) as Record<string, MapSpawns>;
  const npcNames = new Map<number, string>();
  for (const row of auditS6.rows) {
    if (row.kind === 'npc') npcNames.set(row.number, row.name || `NPC #${row.number}`);
  }
  const groups: { mapId: number; mapFile: string; npcs: SweepTarget[]; deferred: boolean }[] = [];
  for (const [mapKey, entry] of Object.entries(spawns)) {
    const mapId = Number(mapKey);
    const deferred = INSTANCE_ONLY_MAPS.has(mapId);
    const seen = new Set<number>();
    const npcs: SweepTarget[] = [];
    for (const s of entry.spawns) {
      if (!npcNames.has(s.npc) || seen.has(s.npc)) continue;
      seen.add(s.npc);
      npcs.push({
        season: SEASON, map: mapId, instance: deferred ? `map ${mapId}` : null, spawnKey: `${mapId}:${s.npc}:${s.x},${s.y}`,
        x: s.x, y: s.y, npcType: s.npc, runtimeId: null, name: npcNames.get(s.npc)!, mapFile: entry.file, deferredInstance: deferred,
        wandering: WANDERING_NPCS.has(s.npc), clientDialog: CLIENT_DIALOG_NPCS[s.npc],
      });
    }
    if (npcs.length > 0) groups.push({ mapId, mapFile: entry.file, npcs, deferred });
  }
  return groups;
}

// ---------- the observer: every frame of the game connection, from before the first warp ----------

interface WireHook {
  seq: number;
  gen: number;
  frames: { dir: 'tx' | 'rx'; seq: number; gen: number; bytes: number[] }[];
  dispose(): void;
}
type WireWindow = Window & { __npcWire?: WireHook };

/** Installed with addInitScript, so it exists before the page opens its first connection (and before any warp). */
function installObserver(): void {
  const w = window as WireWindow;
  const Native = window.WebSocket;
  const hook: WireHook = { seq: 0, gen: 0, frames: [], dispose: () => undefined };
  const MAX_FRAMES = 40_000;
  const push = (dir: 'tx' | 'rx', gen: number, data: unknown): void => {
    let bytes: number[] | null = null;
    if (data instanceof ArrayBuffer) bytes = [...new Uint8Array(data)];
    else if (ArrayBuffer.isView(data)) bytes = [...new Uint8Array(data.buffer, data.byteOffset, data.byteLength)];
    if (!bytes) return;
    hook.frames.push({ dir, seq: ++hook.seq, gen, bytes });
    if (hook.frames.length > MAX_FRAMES) hook.frames.splice(0, hook.frames.length - MAX_FRAMES);
  };
  class Observed extends Native {
    private readonly gameGen: number;
    constructor(url: string | URL, protocols?: string | string[]) {
      super(url, protocols);
      // The game servers' relay sockets are the encrypted ones; the connect server's is not.
      this.gameGen = /[?&]encrypted=1/.test(String(url)) ? ++hook.gen : 0;
      if (this.gameGen > 0) this.addEventListener('message', (event) => push('rx', this.gameGen, event.data));
    }

    override send(data: string | ArrayBufferLike | Blob | ArrayBufferView): void {
      if (this.gameGen > 0) push('tx', this.gameGen, data);
      super.send(data);
    }
  }
  window.WebSocket = Observed;
  hook.dispose = () => { window.WebSocket = Native; delete w.__npcWire; };
  w.__npcWire = hook;
}

async function wireSince(page: Page, seq: number): Promise<Wire[]> {
  return page.evaluate((from) => {
    const hook = (window as WireWindow).__npcWire;
    return hook ? hook.frames.filter((f) => f.seq > from) : [];
  }, seq);
}

async function wireCursor(page: Page): Promise<{ seq: number; gen: number } | null> {
  return page.evaluate(() => {
    const hook = (window as WireWindow).__npcWire;
    return hook ? { seq: hook.seq, gen: hook.gen } : null;
  });
}

// ---------- the page ----------

type GameWindow = Window & {
  __game: {
    mapNumber: number | null;
    camera: import('three').PerspectiveCamera;
    chat: { entries: { text: string }[]; systemHistory?: { text: string }[] };
    itemWindows?: { closeAll(): void };
    debug: {
      lastPick: { seq: number; id: number | null; kind: string | null; monsterNumber: number | null } | null;
      speechBubbles(): { id: number; name: string; text: string }[];
    };
    online: {
      hero: { name: string; cell: { x: number; y: number }; isWalking: boolean };
      talkTarget?: unknown;
      changingMap?: boolean;
      say(text: string): void;
      world: { flags: ArrayLike<number> };
      connection: { send(group: string, name: string, values: Record<string, unknown>): void };
      characters: Map<number, {
        id: number; kind: string; name: string; monsterNumber: number | null; cell: { x: number; y: number };
        pickBounds(box: import('three').Box3): import('three').Box3;
      }>;
    };
  };
};

const HUD_CHROME = ['rml-main_frame', 'rml-system_log', 'rml-buff_strip', 'rml-mu_helper_bar', 'rml-chat_log', 'rml-chat_input', 'rml-hnmo_onboarding', 'rml-map_name'];

async function closeAnyOpenedUi(page: Page): Promise<void> {
  await page.evaluate((chrome) => {
    for (const host of document.querySelectorAll('.rml-document')) {
      const cls = [...host.classList].find((c) => c.startsWith('rml-') && c !== 'rml-document') ?? '';
      if (chrome.includes(cls)) continue;
      for (const btnSel of ['#gcd_btn_cancel', '#btn_exit', '#btn_close', '#close_bar', '.close', '#igs_close', '#frame_corner_close']) {
        host.shadowRoot?.querySelector<HTMLElement>(btnSel)?.click();
      }
    }
    for (const id of ['#hnmo-teleport-npc-panel button', '#hnmo-market-panel .close', '#hnmo-npc-dialog button']) {
      document.querySelector<HTMLElement>(id)?.click();
    }
    const g = (window as unknown as GameWindow).__game;
    g?.itemWindows?.closeAll();
    g?.online?.connection?.send('ClientToServer', 'CloseNpcRequest', {});
  }, HUD_CHROME);
  // If any non-HUD window is still open, Escape closes it cleanly without opening SysMenu.
  for (let i = 0; i < 3; i++) {
    if ((await visibleUi(page)).length === 0) break;
    await page.keyboard.press('Escape');
    await page.waitForTimeout(150);
  }
}

async function visibleUi(page: Page): Promise<string[]> {
  return page.evaluate((chrome) => {
    const out: string[] = [];
    for (const host of document.querySelectorAll('.rml-document')) {
      const panel = host.shadowRoot?.querySelector<HTMLElement>('#panel');
      if (panel && panel.offsetWidth > 0 && panel.offsetHeight > 0) {
        const cls = [...host.classList].find((c) => c.startsWith('rml-') && c !== 'rml-document') ?? host.className;
        if (!chrome.includes(cls)) out.push(cls);
      }
    }
    for (const id of ['#hnmo-teleport-npc-panel', '#hnmo-market-panel', '#hnmo-npc-dialog']) {
      const el = document.querySelector<HTMLElement>(id);
      if (el && el.offsetWidth > 0 && el.offsetHeight > 0) out.push(id);
    }
    return out;
  }, HUD_CHROME);
}

/** The chat and system lines (the system log keeps its own history). */
async function logLines(page: Page): Promise<{ chat: number; system: number; lines: string[] }> {
  return page.evaluate(() => {
    const chat = (window as unknown as GameWindow).__game.chat;
    const system = chat.systemHistory ?? [];
    return { chat: chat.entries.length, system: system.length, lines: [...chat.entries.map((e) => e.text.trim()), ...system.map((e) => e.text.trim())] };
  });
}

async function linesAfter(page: Page, before: { chat: number; system: number }): Promise<string[]> {
  return page.evaluate((b) => {
    const chat = (window as unknown as GameWindow).__game.chat;
    const system = chat.systemHistory ?? [];
    return [...chat.entries.slice(b.chat), ...system.slice(b.system)].map((e) => e.text.trim()).filter(Boolean);
  }, before);
}

/** Sends the warp (`/move` to another map, `/teleport` on the same one) and waits until the map, the hero's cell and the loaded world agree. */
async function warpToCell(page: Page, map: number, x: number, y: number): Promise<boolean> {
  const sameMap = await page.evaluate((m) => (window as unknown as GameWindow).__game.mapNumber === m, map);
  await page.evaluate(({ m, tx, ty, same }) => {
    const g = (window as unknown as GameWindow).__game;
    if (same) g.online.say(`/teleport ${tx} ${ty}`);
    else g.online.say(`/move ${g.online.hero.name} ${m} ${tx} ${ty}`);
  }, { m: map, tx: x, ty: y, same: sameMap });
  const near = () => page.evaluate(({ m, tx, ty }) => {
    const g = (window as unknown as GameWindow).__game;
    if (g.mapNumber !== m || !g.online || g.online.changingMap) return false;
    return Math.hypot(g.online.hero.cell.x - tx, g.online.hero.cell.y - ty) <= 6;
  }, { m: map, tx: x, ty: y });
  const arrived = await expect.poll(near, { timeout: WARP_TIMEOUT }).toBe(true).then(() => true, () => false);
  if (!arrived) return false;
  // The server puts a hero it placed on a blocked tile back at the map's safezone a moment later (the Barracks' Gatekeeper, 408, stands
  // on one): "near the spawn once" is not a confirmed warp, the hero has to stay there.
  await page.waitForTimeout(WARP_SETTLE_MS);
  return near();
}

/** Warps to the spawn; a spawn on a blocked tile (the server moves the hero away again) gets the nearest walkable tile instead. */
async function warpTo(page: Page, t: Target): Promise<boolean> {
  if (await warpToCell(page, t.map, t.x, t.y)) return true;
  const onMap = await page.evaluate((m) => { const g = (window as unknown as GameWindow).__game; return g.mapNumber === m && !g.online.changingMap; }, t.map);
  if (!onMap) return false;
  const alt = await page.evaluate(({ tx, ty, blocking }) => {
    const g = (window as unknown as GameWindow).__game;
    const flags = g.online.world.flags;
    let best: { x: number; y: number; d: number } | null = null;
    for (let dy = -4; dy <= 4; dy++) for (let dx = -4; dx <= 4; dx++) {
      const x = tx + dx, y = ty + dy;
      if (x < 0 || y < 0 || x > 255 || y > 255 || (flags[y * 256 + x] & blocking) !== 0 || (dx === 0 && dy === 0)) continue;
      const d = Math.hypot(dx, dy);
      if (!best || d < best.d) best = { x, y, d };
    }
    return best;
  }, { tx: t.x, ty: t.y, blocking: BLOCKING_FLAGS });
  return alt !== null && warpToCell(page, t.map, alt.x, alt.y);
}

/** The NPC of this type nearest to the spawn's cell (within 4 cells), by the game's own object id. */
async function findNpc(page: Page, t: Target): Promise<number | null> {
  const find = () => page.evaluate(({ type, x, y }) => {
    const g = (window as unknown as GameWindow).__game;
    let best: { id: number; distance: number } | null = null;
    for (const c of g.online.characters.values()) {
      if (c.kind !== 'npc' || c.monsterNumber !== type) continue;
      const distance = Math.hypot(c.cell.x - x, c.cell.y - y);
      if (distance <= 4 && (!best || distance < best.distance)) best = { id: c.id, distance };
    }
    return best?.id ?? null;
  }, { type: t.npcType, x: t.x, y: t.y });
  let id = await find();
  for (let i = 0; id === null && i < 10; i++) { await page.waitForTimeout(300); id = await find(); }
  return id;
}

interface ClickPoint { ok: boolean; x: number; y: number; inView: boolean; reason?: string }

async function clickPointOf(page: Page, id: number): Promise<ClickPoint> {
  return page.evaluate(async (npcId) => {
    const THREE = await import('three');
    const g = (window as unknown as GameWindow).__game;
    const canvas = document.querySelector<HTMLCanvasElement>('#view');
    if (!canvas) return { ok: false, x: 0, y: 0, inView: false, reason: 'no_canvas' };
    const rect = canvas.getBoundingClientRect();
    const npc = g.online.characters.get(npcId);
    if (!npc) return { ok: false, x: 0, y: 0, inView: false, reason: 'missing' };
    const box = new THREE.Box3();
    npc.pickBounds(box);
    const finite = !box.isEmpty() && [box.min.x, box.min.y, box.min.z, box.max.x, box.max.y, box.max.z].every(Number.isFinite);
    if (!finite) return { ok: false, x: 0, y: 0, inView: false, reason: 'invalid_bounds' };
    const center = box.getCenter(new THREE.Vector3()).project(g.camera);
    const x = rect.left + ((center.x + 1) / 2) * rect.width;
    const y = rect.top + ((1 - center.y) / 2) * rect.height;
    const inView = center.z >= -1 && center.z <= 1 && x >= rect.left && x <= rect.right && y >= rect.top && y <= rect.bottom;
    return inView ? { ok: true, x, y, inView } : { ok: false, x, y, inView, reason: 'off_camera' };
  }, id);
}

/** What the page shows over the NPC's label: its speech text (several same-named labels: the one nearest the click). */
async function domBalloon(page: Page, name: string, clickX: number): Promise<string | null> {
  return page.evaluate(({ label, x }) => {
    let best: { text: string; distance: number } | null = null;
    for (const el of document.querySelectorAll<HTMLElement>('.label.npc')) {
      const speech = el.querySelector<HTMLElement>('.label-speech');
      if (!speech) continue;
      const own = [...el.childNodes].filter((n) => n.nodeType === Node.TEXT_NODE).map((n) => n.textContent ?? '').join('').trim();
      if (own !== label) continue;
      const box = el.getBoundingClientRect();
      const distance = Math.abs((box.left + box.right) / 2 - x);
      if (!best || distance < best.distance) best = { text: speech.textContent ?? '', distance };
    }
    return best?.text ?? null;
  }, { label: name, x: clickX });
}

const sleep = (page: Page, ms: number) => page.waitForTimeout(ms);

interface Attempt { verdict: Verdict; phases: string }

/** One NPC: the baseline once the warp is confirmed, then click, request, reply and presentation, each with its own limit. */
async function probeNpc(page: Page, t: SweepTarget): Promise<Attempt> {
  const phases: string[] = [];
  const deferred = classifyDeferred(t);
  if (deferred) return { verdict: deferred, phases: 'not probed' };

  await closeAnyOpenedUi(page);
  const moved = await warpTo(page, t);
  const base: Observation = {
    baseline: null, pick: null, path: 'none', wire: [], uiAfter: [], chatAfter: [], balloons: [], domBalloonText: null, mapAfter: null, heroCellAfter: null,
  };
  if (!moved) return { verdict: classifyAttempt(t, base), phases: 'warp not confirmed' };

  // The NPC must be in the loaded world, and the old windows closed, before the baseline: only then is everything that comes
  // after it the click's own doing.
  const runtimeId = await findNpc(page, t);
  const target: SweepTarget = { ...t, runtimeId };
  await closeAnyOpenedUi(page);
  await dismissOnboarding(page);
  await sleep(page, 400);
  const staleUi = await visibleUi(page);
  const cursor = await wireCursor(page);
  const state = await page.evaluate(() => {
    const g = (window as unknown as GameWindow).__game;
    return { map: g.mapNumber, cell: { ...g.online.hero.cell }, ready: !g.online.changingMap && document.querySelector('#view') !== null };
  });
  const log = await logLines(page);
  if (!cursor) return { verdict: classifyAttempt(target, { ...base, observerLost: true }), phases: 'observer missing' };
  const baseline: Baseline = { seq: cursor.seq, gen: cursor.gen, mapNumber: state.map, heroCell: state.cell, worldReady: state.ready && runtimeId !== null, staleUi };
  const obs: Observation = { ...base, baseline };
  if (runtimeId === null) return { verdict: classifyAttempt(target, obs), phases: 'npc not found' };

  // The click: the game's own pick is read back, not assumed.
  const point = await clickPointOf(page, runtimeId);
  let pick: Pick = { clicked: false, pickedId: null, pickedKind: null, pickedNpcType: null, inView: point.inView, reason: point.reason };
  if (point.ok) {
    const before = await page.evaluate(() => (window as unknown as GameWindow).__game.debug.lastPick?.seq ?? 0);
    await page.mouse.click(point.x, point.y);
    const picked = await expect.poll(
      () => page.evaluate((seq) => {
        const last = (window as unknown as GameWindow).__game.debug.lastPick;
        return last && last.seq > seq ? last : null;
      }, before),
      { timeout: 3_000 },
    ).not.toBeNull().then(() => page.evaluate(() => (window as unknown as GameWindow).__game.debug.lastPick), () => null);
    pick = {
      clicked: picked !== null, pickedId: picked?.id ?? null, pickedKind: picked?.kind ?? null, pickedNpcType: picked?.monsterNumber ?? null,
      inView: point.inView, reason: picked ? undefined : 'the click was never seen by the game',
    };
  }
  obs.pick = pick;

  // Path: until the hero stands still with no talk pending (the request goes out when it is within reach).
  const pathDone = await expect.poll(
    () => page.evaluate(() => { const o = (window as unknown as GameWindow).__game.online; return !o.hero.isWalking && !o.talkTarget; }),
    { timeout: PATH_TIMEOUT },
  ).toBe(true).then(() => true, () => false);
  obs.path = pathDone ? 'ok' : 'timeout';
  phases.push(`path ${obs.path}`);

  // Response: a reply that belongs to this NPC, after its own request.
  const waitFor = async (what: 'response' | 'render', limit: number, done: () => Promise<boolean>): Promise<boolean> => {
    const end = Date.now() + limit;
    while (Date.now() < end) { if (await done()) return true; await sleep(page, 100); }
    phases.push(`${what} timeout`);
    return false;
  };
  const repliedTo = async (): Promise<boolean> => {
    const frames = await wireSince(page, baseline.seq);
    const talk = frames.find((f) => f.dir === 'tx' && decodeWire(f).kind === 'talk');
    if (!talk) return false;
    return frames.some((f) => {
      if (f.dir !== 'rx' || f.seq <= talk.seq) return false;
      const d = decodeWire(f);
      return (d.kind === 'objectMessage' && d.objectId === runtimeId) || d.kind === 'npcWindow' || d.kind === 'd1State';
    });
  };
  const answered = await waitFor('response', RESPONSE_TIMEOUT, repliedTo);
  phases.push(`response ${answered ? 'ok' : 'timeout'}`);

  // Render: the balloon or the window that goes with it.
  if (answered) {
    // A window answer is only done when the UI that kind opens is there: the bag opens first beside a shop, the vault and the
    // mix windows, so "any new window" ended the wait too early (Christine 545, 29 Nov: a tool error, the shop came 1-2 s later).
    const answer = (await wireSince(page, baseline.seq)).map((f) => (f.dir === 'rx' ? decodeWire(f) : null)).find((d) => d?.kind === 'npcWindow');
    const wanted = target.expectedUi ?? (answer?.kind === 'npcWindow' ? WINDOW_UI[answer.window] : undefined);
    await waitFor('render', wanted ? RENDER_WINDOW_TIMEOUT : RENDER_TIMEOUT, async () => {
      const [bubbles, ui] = await Promise.all([
        page.evaluate(() => (window as unknown as GameWindow).__game.debug.speechBubbles().length),
        visibleUi(page),
      ]);
      if (wanted) return ui.some((u) => wanted.includes(u));
      return bubbles > 0 || ui.some((u) => !staleUi.includes(u));
    });
    await sleep(page, 300); // the label follows the balloon by a frame
  }

  obs.wire = await wireSince(page, baseline.seq);
  obs.uiAfter = await visibleUi(page);
  obs.chatAfter = await linesAfter(page, log);
  obs.balloons = await page.evaluate(() => (window as unknown as GameWindow).__game.debug.speechBubbles().map((b) => ({ id: b.id, name: b.name, text: b.text })));
  const name = await page.evaluate((id) => (window as unknown as GameWindow).__game.online.characters.get(id)?.name ?? '', runtimeId);
  obs.domBalloonText = pick.inView ? await domBalloon(page, name, point.x) : null;
  const after = await page.evaluate(() => { const g = (window as unknown as GameWindow).__game; return { map: g.mapNumber, cell: { ...g.online.hero.cell } }; });
  obs.mapAfter = after.map;
  obs.heroCellAfter = after.cell;
  return { verdict: classifyAttempt(target, obs), phases: phases.join(', ') };
}

const GREEN: SweepClass[] = ['PASS', 'EXPECTED_REFUSAL', 'DEFERRED_INSTANCE', 'WANDERING_ABSENT'];

function line(t: Target, a: Attempt): string {
  const noise = a.verdict.noise.length > 0 ? ` noise=${JSON.stringify(a.verdict.noise.map((n) => `${n.kind}:${n.detail}`))}` : '';
  return `${a.verdict.class.padEnd(19)} map=${t.map} npc=${t.npcType} (${t.name}) id=${t.runtimeId ?? '-'} key=${t.spawnKey} :: ${a.verdict.reason} [${a.phases}]${noise}`;
}

const groups = collectMapGroups();

for (const group of groups.filter((g) => !g.deferred)) {
  test(`NPC clicks on map ${group.mapId} (${group.mapFile})`, async ({ page }, testInfo) => {
    test.setTimeout(10 * 60_000);
    const errors: string[] = [];
    page.on('pageerror', (e) => errors.push(e.message));
    await page.addInitScript(installObserver); // before the first page and so before any connection or warp

    const rows: { target: SweepTarget; attempt: Attempt }[] = [];
    try {
      await enterWorld(page, 'testgm');
      await dismissOnboarding(page);
      for (const t of group.npcs) {
        const attempt = await probeNpc(page, t).catch((error: unknown): Attempt => ({
          verdict: { class: 'PROBE_ERROR', reason: `the probe threw: ${error instanceof Error ? error.message : String(error)}`, evidence: {}, noise: [] },
          phases: 'exception',
        }));
        rows.push({ target: t, attempt });
        console.log(line(t, attempt));
      }
    } finally {
      await page.evaluate(() => (window as WireWindow).__npcWire?.dispose()).catch(() => undefined);
      fs.writeFileSync(testInfo.outputPath('npc-sweep-map.json'), JSON.stringify(rows.map((r) => ({ target: { ...r.target }, verdict: r.attempt.verdict, phases: r.attempt.phases })), null, 2));
    }

    const red = rows.filter((r) => !GREEN.includes(r.attempt.verdict.class));
    expect(red.map((r) => line(r.target, r.attempt)), `NPCs that did not pass on map ${group.mapId}`).toEqual([]);
    await expectNoPageErrors(errors);
  });
}

// The NPCs of instance-only maps are listed, not probed (they only exist while an event runs).
test('instance-only maps are deferred', () => {
  const rows = groups.filter((g) => g.deferred).flatMap((g) => g.npcs.map((t) => ({ t, v: classifyDeferred(t) })));
  for (const { t, v } of rows) console.log(line(t, { verdict: v as Verdict, phases: 'not probed' }));
  expect(rows.every((r) => r.v?.class === 'DEFERRED_INSTANCE')).toBe(true);
});
