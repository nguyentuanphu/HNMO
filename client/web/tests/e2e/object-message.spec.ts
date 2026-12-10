// NPC speech (ObjectMessage, C1 01): a balloon over the speaker, nothing in the chat window.
import { test, expect, type Page, type TestInfo } from '@playwright/test';
import { enterWorld, expectNoPageErrors, chatText } from './helpers.js';

interface Bubble { id: number; name: string; kind: string; lines: string[]; text: string; remainingMs: number }
interface Game {
  mapNumber: number | null;
  camera: import('three').PerspectiveCamera;
  online: {
    hero: { name: string; cell: { x: number; y: number }; isWalking: boolean };
    walkTo(cell: { x: number; y: number }): boolean;
    characters: Map<number, { id: number; name: string; kind: string; monsterNumber: number | null; cell: { x: number; y: number }; pickBounds(box: import('three').Box3): import('three').Box3 }>;
    connection: { dispatch(bytes: Uint8Array): void };
    say(text: string): void;
  };
  debug: { speechBubbles(): Bubble[]; lastPick: { seq: number; id: number | null; kind: string | null } | null };
}

/** The game's label range (main.ts LABEL_RANGE_CELLS): a balloon is only drawn over a speaker this near the hero. */
const LABEL_RANGE = 18;

async function nearestNpc(page: Page): Promise<{ id: number; name: string }> {
  return await page.waitForFunction((range) => {
    const g = (window as unknown as { __game: Game }).__game;
    const hero = g.online?.hero;
    if (!hero) return null;
    let best: { id: number; name: string; d: number } | null = null;
    for (const c of g.online.characters.values()) {
      if (c.kind !== 'npc') continue;
      const d = Math.hypot(c.cell.x - hero.cell.x, c.cell.y - hero.cell.y);
      if (d <= range && (!best || d < best.d)) best = { id: c.id, name: c.name, d };
    }
    return best ? { id: best.id, name: best.name } : null;
  }, LABEL_RANGE, { timeout: 90_000 }).then((h) => h.jsonValue()) as { id: number; name: string };
}

/**
 * The nearest NPC in the label range whose centre is in the view, so its label is on the screen (timed tests), with the
 * hero standing still. When none is on screen (a fresh character's spot, e.g. Season 9's Lorencia start), the hero
 * walks to a few cells from the nearest NPC in range first.
 */
async function nearestNpcOnScreen(page: Page): Promise<{ id: number; name: string }> {
  const nearest = await nearestNpc(page); // the world and its NPCs are there
  const pick = () => page.evaluate(async ({ range, near }) => {
    const THREE = await import('three');
    const g = (window as unknown as { __game: Game }).__game;
    const hero = g.online.hero;
    if (hero.isWalking) return null;
    const box = new THREE.Box3();
    let best: { id: number; name: string; d: number } | null = null;
    for (const c of g.online.characters.values()) {
      if (c.kind !== 'npc') continue;
      const d = Math.hypot(c.cell.x - hero.cell.x, c.cell.y - hero.cell.y);
      if (d > range || (best && d >= best.d)) continue;
      c.pickBounds(box);
      const p = box.getCenter(new THREE.Vector3()).project(g.camera);
      // The label sits over the head: the top of the body must leave room for it under the top of the view.
      let top = -Infinity;
      for (const x of [box.min.x, box.max.x]) for (const y of [box.min.y, box.max.y]) for (const z of [box.min.z, box.max.z]) {
        top = Math.max(top, new THREE.Vector3(x, y, z).project(g.camera).y);
      }
      if (p.z <= 1 && Math.abs(p.x) <= 0.8 && p.y >= -0.8 && top <= 0.4) best = { id: c.id, name: c.name, d };
    }
    if (best) return { id: best.id, name: best.name };
    // None with room for its label: stand a few cells off the nearest NPC. Each poll starts at the next spot and walks
    // to the first one with a path (walkTo is false for a blocked cell or no path, e.g. an NPC beside a wall or a house:
    // trying only fixed diagonals left the hero standing where it was until the poll ran out).
    const target = g.online.characters.get(near);
    if (target) {
      const spots = [[3, 3], [-3, -3], [3, -3], [-3, 3], [0, 3], [3, 0], [0, -3], [-3, 0],
        [2, 2], [-2, -2], [2, -2], [-2, 2], [4, 4], [-4, -4], [4, -4], [-4, 4], [0, 4], [4, 0], [0, -4], [-4, 0]];
      const w = window as unknown as { __balloonWalks?: number };
      const start = w.__balloonWalks ?? 0;
      for (let i = 0; i < spots.length; i++) {
        const [dx, dy] = spots[(start + i) % spots.length];
        const goal = { x: target.cell.x + dx, y: target.cell.y + dy };
        const walked = g.online.walkTo(goal);
        const log = (window as unknown as { __balloonWalkLog?: string[] }).__balloonWalkLog ??= [];
        log.push(`hero ${hero.cell.x},${hero.cell.y} -> ${goal.x},${goal.y} (${target.name} ${target.cell.x},${target.cell.y}): ${walked ? 'walking' : 'no path'}`);
        if (walked) {
          w.__balloonWalks = start + i + 1;
          break;
        }
      }
    }
    return null;
  }, { range: LABEL_RANGE, near: nearest.id });
  let found: { id: number; name: string } | null = null;
  try {
    await expect.poll(async () => (found = await pick()) !== null, { message: 'an NPC on the screen near the standing hero', timeout: 90_000, intervals: [1_000, 2_000] }).toBe(true);
  } catch (error) {
    // Where the hero stood and every walk it tried, so a failure says why no NPC came into view.
    const log: string[] = await page.evaluate(() => (window as unknown as { __balloonWalkLog?: string[] }).__balloonWalkLog ?? []).catch(() => []);
    throw new Error(`${(error as Error).message}\nwalks tried (last 12 of ${log.length}):\n${log.slice(-12).join('\n')}`);
  }
  return found!;
}

/**
 * Feeds the game ObjectMessage packets as if the server sent them, all in one go, and returns the balloon's remaining
 * lifetime read right after: on a slow test machine a page round trip can take longer than a balloon lives (7 s).
 */
function dispatchObjectMessage(page: Page, id: number, text: string | string[]): Promise<number> {
  return page.evaluate(async ({ id: objectId, texts }) => {
    const { write } = await import('/js/net/packets.js' as string) as { write(g: string, n: string, v: Record<string, unknown>): Uint8Array };
    const g = (window as unknown as { __game: Game }).__game;
    for (const message of texts) g.online.connection.dispatch(write('ServerToClient', 'ObjectMessage', { ObjectId: 0x8000 | objectId, Message: message }));
    return g.debug.speechBubbles().find((b) => b.id === objectId)?.remainingMs ?? 0;
  }, { id, texts: Array.isArray(text) ? text : [text] });
}

const bubbleOf = (page: Page, id: number) =>
  page.evaluate((objectId) => (window as unknown as { __game: Game }).__game.debug.speechBubbles().find((b) => b.id === objectId) ?? null, id);

// ---------- the balloon timed in the page ----------

/**
 * How long a balloon line stays, worked out here from the trimmed text (the desktop's AddChat: 160 + 2 x length ticks
 * of 40 ms) — not the game's own helper or its remainingMs, so a wrong lifetime in the game can't move the expectation.
 */
const expectedLifetimeMs = (line: string): number => (160 + 2 * line.trim().length) * 40;

/** One look at the balloon, in the page: its state (debug.speechBubbles) and its `.label-speech` element. */
interface Sample {
  /** ms after t0 (performance.now() right before the dispatch). */
  t: number;
  /** what took the sample: an animation frame, a 10 ms timer, or a DOM mutation. */
  by: 'raf' | 'timer' | 'mo';
  /** the speaker has a balloon in the state, and its text */
  state: boolean;
  text: string | null;
  /** `.label-speech` elements with exactly the balloon's text, under the speaker's name box; how many of them have a box */
  labels: number;
  visible: number;
  /** `.label-speech` elements with that text anywhere */
  anywhere: number;
  map: number | null;
  /** the speaker is in the world, within the label range, and its centre projects onto the view */
  speaker: boolean;
  near: boolean;
  onScreen: boolean;
  vis: DocumentVisibilityState;
}

interface Observation {
  ttlExpected: number;
  /** ms the page waited for steady frames before t0 */
  warmupMs: number;
  /** ms the synchronous dispatch took (the game's deadline is t0 + TTL + up to this). */
  dispatchMs: number;
  /** the state read right after the dispatch, in the same task */
  snapshot: Bubble | null;
  season: string;
  samples: Sample[];
  /** ms after t0 of each animation frame seen */
  frames: number[];
  /** with `moveTo`: when the /move was sent, and the first sample on the new map (ms after t0) */
  movedAt?: number | null;
  arrivedAt?: number | null;
}

/**
 * In one page call: builds the packets, starts watching (animation frames, a 10 ms timer and a MutationObserver), takes
 * t0, dispatches the lines synchronously, reads the state at once, then samples until `untilMs` after t0 — or, with
 * `stopWhenShown`, until the label is first seen with a box. Everything is stopped in `finally`, also when it throws.
 */
function observeBalloon(page: Page, id: number, lines: string[], untilMs: number, stopWhenShown: boolean, moveTo: number | null = null): Promise<Observation> {
  return page.evaluate(async ({ id: objectId, lines: texts, untilMs: until, stopWhenShown: stopShown, moveTo: target, range, ttl }) => {
    const { write } = await import('/js/net/packets.js' as string) as { write(g: string, n: string, v: Record<string, unknown>): Uint8Array };
    const { currentSeason } = await import('/js/dataRoot.js' as string) as { currentSeason(): string };
    const THREE = await import('three');
    const g = (window as unknown as { __game: Game }).__game;
    const packets = texts.map((message) => write('ServerToClient', 'ObjectMessage', { ObjectId: 0x8000 | objectId, Message: message }));
    const want = texts.map((t) => t.trim()).join('\n');
    const name = g.online.characters.get(objectId)?.name ?? '';
    const box = new THREE.Box3();
    const centre = new THREE.Vector3();
    const samples: Sample[] = [];
    const frames: number[] = [];
    let t0 = 0;
    let shown = false;
    let movedAt: number | null = null;
    let arrivedAt: number | null = null;
    const look = (by: Sample['by']): void => {
      const t = performance.now() - t0;
      const bubble = g.debug.speechBubbles().find((b) => b.id === objectId);
      const all = [...document.querySelectorAll<HTMLElement>('.label-speech')].filter((l) => l.textContent === want);
      const mine = all.filter((l) => l.parentElement?.textContent?.includes(name));
      const visible = mine.filter((l) => {
        const r = l.getBoundingClientRect();
        const style = getComputedStyle(l);
        return l.getClientRects().length > 0 && style.visibility !== 'hidden' && style.display !== 'none'
          && r.right > 0 && r.bottom > 0 && r.left < innerWidth && r.top < innerHeight;
      });
      const character = g.online.characters.get(objectId);
      const hero = g.online.hero;
      let onScreen = false;
      if (character) {
        character.pickBounds(box);
        const c = box.getCenter(centre).project(g.camera);
        onScreen = c.z <= 1 && Math.abs(c.x) <= 1 && Math.abs(c.y) <= 1;
      }
      samples.push({
        t, by, state: !!bubble, text: bubble?.text ?? null, labels: mine.length, visible: visible.length, anywhere: all.length,
        map: g.mapNumber, speaker: !!character,
        near: !!character && Math.hypot(character.cell.x - hero.cell.x, character.cell.y - hero.cell.y) <= range,
        onScreen, vis: document.visibilityState,
      });
      if (visible.length > 0 && bubble) shown = true;
      if (target !== null && movedAt !== null && arrivedAt === null && g.mapNumber === target) arrivedAt = t;
      // With `moveTo`: once the balloon and its label are there, the hero /moves to that map, in the same page call.
      if (target !== null && bubble?.text === want && mine.length > 0 && movedAt === null) { movedAt = t; g.online.say(`/move ${hero.name} ${target}`); }
    };
    let raf = 0;
    let timer: ReturnType<typeof setInterval> | undefined;
    const observer = new MutationObserver(() => look('mo'));
    // Frames first, until they run steadily (no frame gap over 400 ms for 2 s, at most 30 s): the imports above and
    // the page's own loading (Season 9's models after a walk) are behind us when the clock starts.
    const warmStart = performance.now();
    for (let last = warmStart, steadySince = warmStart; ;) {
      const now = await new Promise<number>((resolve) => requestAnimationFrame(resolve));
      if (now - last > 400) steadySince = now;
      last = now;
      if (now - steadySince >= 2_000 || now - warmStart >= 30_000) break;
    }
    const warmupMs = performance.now() - warmStart;
    try {
      observer.observe(document.body, { subtree: true, childList: true, characterData: true });
      const onFrame = (): void => { frames.push(performance.now() - t0); look('raf'); raf = requestAnimationFrame(onFrame); };
      t0 = performance.now();
      for (const packet of packets) g.online.connection.dispatch(packet);
      const dispatchMs = performance.now() - t0;
      const snapshot = g.debug.speechBubbles().find((b) => b.id === objectId) ?? null;
      look('timer');
      raf = requestAnimationFrame(onFrame);
      timer = setInterval(() => look('timer'), 10);
      await new Promise<void>((resolve) => {
        const check = setInterval(() => {
          const now = performance.now() - t0;
          if (now >= until || (stopShown && shown) || (arrivedAt !== null && now >= arrivedAt + 1_000)) { clearInterval(check); resolve(); }
        }, 5);
      });
      return { ttlExpected: ttl, warmupMs, dispatchMs, snapshot, season: currentSeason(), samples, frames, movedAt, arrivedAt };
    } finally {
      observer.disconnect();
      cancelAnimationFrame(raf);
      if (timer) clearInterval(timer);
    }
  }, { id, lines, untilMs, stopWhenShown, moveTo, range: LABEL_RANGE, ttl: expectedLifetimeMs(lines[lines.length - 1]) });
}

/** The first and last sample where `present` holds, and around its end: the last sample with it and the first without. */
function edges(samples: Sample[], present: (s: Sample) => boolean) {
  const first = samples.find(present);
  let lastPresent: Sample | undefined;
  let firstAbsent: Sample | undefined;
  for (const s of samples) {
    if (present(s)) { if (!firstAbsent) lastPresent = s; } else if (lastPresent && !firstAbsent) firstAbsent = s;
  }
  const back = firstAbsent ? samples.find((s) => s.t > firstAbsent!.t && present(s)) : undefined;
  return { first: first?.t ?? null, lastPresent: lastPresent?.t ?? null, firstAbsent: firstAbsent?.t ?? null, back: back?.t ?? null };
}

/** The longest stretch with no sample between `from` and `to` (ms after t0). */
function maxGap(samples: Sample[], from: number, to: number): number {
  const ts = samples.map((s) => s.t).filter((t) => t >= from && t <= to).sort((a, b) => a - b);
  let gap = 0;
  for (let i = 1; i < ts.length; i++) gap = Math.max(gap, ts[i] - ts[i - 1]);
  return ts.length ? gap : Infinity;
}

const round = (n: number | null) => (n === null ? null : Math.round(n * 10) / 10);

/** Shown in time: the label appears this soon after the dispatch (QA foreground; frames are ~16-33 ms there). */
const SHOW_WITHIN_MS = 750;
/** The state and the label still there this close before the lifetime, and gone this soon after it. */
const EDGE_MS = 250;
/** Watching goes on this long after the lifetime, to see nothing comes back. */
const AFTER_MS = 1_500;

/**
 * The chat lines added since `before` that carry the balloon's text or its speaker's name: none may (ObjectMessage writes
 * nothing to the chat). Other lines (a server's event announcement, Season 9's Kanturu notice) may come meanwhile.
 */
function speechInChat(before: string, after: string, needles: string[]): string[] {
  const old = new Set(before.split('\n'));
  return after.split('\n').filter((line) => !old.has(line) && needles.some((n) => n && line.includes(n)));
}

async function attach(testInfo: TestInfo, name: string, value: unknown): Promise<void> {
  await testInfo.attach(name, { body: JSON.stringify(value, null, 1), contentType: 'application/json' });
}

test('ObjectMessage shows a balloon over the NPC and does not touch the chat window', async ({ page }, testInfo) => {
  test.setTimeout(240_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test0');
  const npc = await nearestNpcOnScreen(page); // inside the label range and the view, so its balloon is drawn on screen
  const before = await chatText(page);

  const text = `Good luck on your adventure! #${npc.id}`;
  const label = page.locator('.label-speech').filter({ hasText: text });
  await expect(label, 'no balloon with this text before the message').toHaveCount(0);
  expect(await bubbleOf(page, npc.id)).toBeNull();

  // The dispatch, the state and the label are all watched in the page (CI run 47107911077: separate reads of the
  // balloon and its label came after its 7 s on a slow runner).
  const ttl = expectedLifetimeMs(text);
  const seen = await observeBalloon(page, npc.id, [text], ttl - EDGE_MS, true);
  await attach(testInfo, 'balloon-shown.json', seen);
  expect(seen.snapshot, 'the balloon is in the state right after the dispatch').toMatchObject({ id: npc.id, kind: 'npc', text, lines: [text] });
  expect(seen.snapshot!.remainingMs).toBeGreaterThan(6000);
  const shown = seen.samples.find((s) => s.state && s.visible > 0);
  expect(shown, `the label is drawn while the balloon lives (${ttl} ms)`).toBeTruthy();
  expect({ text: shown!.text, labels: shown!.labels, anywhere: shown!.anywhere, visible: shown!.visible })
    .toEqual({ text, labels: 1, anywhere: 1, visible: 1 });
  expect(Math.max(...seen.samples.map((s) => s.anywhere)), 'never more than one label with this text').toBeLessThanOrEqual(1);
  expect(speechInChat(before, await chatText(page), [text, npc.name]), 'nothing of the balloon in the chat window').toEqual([]);
  await expectNoPageErrors(errors);
});

test('two lines: the second message stacks under the first; both are in the balloon', async ({ page }, testInfo) => {
  test.setTimeout(240_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test0');
  const npc = await nearestNpcOnScreen(page);
  const first = `First line ${npc.id}`;
  const second = `Second line ${npc.id}`;

  // Both in one go, and the balloon's lines and its label read in the same page call: the dispatch's own round trip
  // took longer than the balloon lives on a loaded machine (S6.3 acceptance: the waitForFunction after it timed out).
  const seen = await observeBalloon(page, npc.id, [first, second], expectedLifetimeMs(second) - EDGE_MS, true);
  await attach(testInfo, 'balloon-two-lines.json', seen);
  expect(seen.snapshot?.lines).toEqual([first, second]);
  const shown = seen.samples.find((s) => s.state && s.visible > 0);
  expect(shown, 'the two-line label is drawn while the balloon lives').toBeTruthy();
  expect({ text: shown!.text, labels: shown!.labels, anywhere: shown!.anywhere, visible: shown!.visible })
    .toEqual({ text: `${first}\n${second}`, labels: 1, anywhere: 1, visible: 1 });
  await expectNoPageErrors(errors);
});

test('the balloon expires on time: the state and its label stay until TTL - 250 ms and are gone by TTL + 250 ms (the label one frame later at most)', async ({ page }, testInfo) => {
  test.setTimeout(240_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test0');
  const npc = await nearestNpcOnScreen(page);
  const before = await chatText(page);
  // One ASCII line nobody else says, over a standing NPC near the hero.
  const text = `Expiry check ${npc.id} ${Date.now().toString(36)}`;
  const ttl = expectedLifetimeMs(text);
  expect(await bubbleOf(page, npc.id), 'no other balloon over this NPC').toBeNull();

  // Playwright only waits for the page's answer; the page's own clock decides both deadlines.
  const seen = await observeBalloon(page, npc.id, [text], ttl + AFTER_MS, false);
  const s = seen.samples;
  const state = edges(s, (x) => x.state);
  const dom = edges(s, (x) => x.labels > 0);
  const visible = edges(s, (x) => x.visible > 0);
  const raf = seen.frames.map((t, i, all) => (i ? t - all[i - 1] : 0)).slice(1);
  const lower = ttl - EDGE_MS, upper = ttl + EDGE_MS;
  const medianFrame = [...raf].sort((a, b) => a - b)[Math.floor(raf.length / 2)] ?? 0;
  const frameAfterExpiry = state.firstAbsent === null ? undefined : seen.frames.find((t) => t >= state.firstAbsent!);
  const frameSlack = frameAfterExpiry !== undefined && state.firstAbsent !== null
    ? Math.max(medianFrame, frameAfterExpiry - state.firstAbsent)
    : medianFrame;
  const domUpper = upper + frameSlack;
  const summary = {
    realm: seen.season, ttlExpected: ttl, domUpper: round(domUpper), warmupMs: round(seen.warmupMs), snapshotRemainingMs: round(seen.snapshot?.remainingMs ?? null), dispatchMs: round(seen.dispatchMs),
    firstDomCreated: round(dom.first),
    firstDomVisible: round(visible.first),
    firstRaf: round(seen.frames[0] ?? null),
    state: { lastPresent: round(state.lastPresent), firstAbsent: round(state.firstAbsent), back: round(state.back) },
    dom: { lastPresent: round(dom.lastPresent), firstAbsent: round(dom.firstAbsent), back: round(dom.back) },
    maxSampleGap: round(maxGap(s, 0, ttl + AFTER_MS)),
    edgeGap: {
      state: round(state.firstAbsent !== null && state.lastPresent !== null ? state.firstAbsent - state.lastPresent : null),
      dom: round(dom.firstAbsent !== null && dom.lastPresent !== null ? dom.firstAbsent - dom.lastPresent : null),
    },
    frames: {
      count: seen.frames.length, maxGap: round(Math.max(...raf)), medianGap: round([...raf].sort((a, b) => a - b)[Math.floor(raf.length / 2)] ?? null),
      // frame gaps over 200 ms: [ms after t0 the gap ended, gap]
      long: seen.frames.flatMap((t, i, all) => (i && t - all[i - 1] > 200 ? [[round(t), round(t - all[i - 1])]] : [])),
    },
    samples: s.length,
    maxLabels: Math.max(...s.map((x) => x.anywhere)),
    maps: [...new Set(s.map((x) => x.map))], visibility: [...new Set(s.map((x) => x.vis))],
    speakerAlways: s.every((x) => x.speaker && x.near), speakerOnScreenAlways: s.every((x) => x.onScreen),
    otherText: [...new Set(s.map((x) => x.text).filter((t) => t !== null && t !== text))],
  };
  await attach(testInfo, 'balloon-expiry-summary.json', summary);
  await attach(testInfo, 'balloon-expiry-samples.json', seen);
  console.log(`[balloon-expiry] ${JSON.stringify(summary)}`);

  // The fixture held still: one map, the speaker near and on screen, the page in front, no other speech over it.
  // Otherwise the timing says nothing about the expiry (INCONCLUSIVE), whatever it shows.
  expect({ maps: summary.maps.length, visibility: summary.visibility, speaker: summary.speakerAlways, onScreen: summary.speakerOnScreenAlways, otherText: summary.otherText },
    'INCONCLUSIVE: the fixture moved (map, speaker, page visibility or other speech)').toEqual({ maps: 1, visibility: ['visible'], speaker: true, onScreen: true, otherText: [] });
  expect(seen.snapshot, 'the state has the balloon right after the dispatch').toMatchObject({ id: npc.id, kind: 'npc', text, lines: [text] });

  // An edge is proven by a sample on each side of it; samples that straddle the bound leave it INCONCLUSIVE.
  const bound = (what: string, e: { lastPresent: number | null; firstAbsent: number | null }, upper: number) => {
    const last = e.lastPresent ?? -Infinity, gone = e.firstAbsent ?? Infinity;
    expect.soft(last >= lower || gone <= lower ? 'decided' : `INCONCLUSIVE: no ${what} sample between ${round(last)} and ${round(gone)} ms around TTL - ${EDGE_MS}`, `${what} lower edge observed`).toBe('decided');
    expect.soft(last, `${what} still present at TTL - ${EDGE_MS} = ${lower} ms (last present ${round(last)}, first absent ${round(gone)})`).toBeGreaterThanOrEqual(lower);
    expect.soft(gone <= upper || last >= upper ? 'decided' : `INCONCLUSIVE: no ${what} sample between ${round(last)} and ${round(gone)} ms around ${round(upper)} ms`, `${what} upper edge observed`).toBe('decided');
    expect.soft(gone, `${what} gone by ${round(upper)} ms (last present ${round(last)}, first absent ${round(gone)})`).toBeLessThanOrEqual(upper);
  };
  // The label's first frame: a page stall (no sample at all) across the bound leaves it INCONCLUSIVE.
  const beforeShown = visible.first === null ? undefined : [...s].reverse().find((x) => x.t < visible.first!);
  const shownStraddled = visible.first !== null && visible.first > SHOW_WITHIN_MS && beforeShown !== undefined && beforeShown.t < SHOW_WITHIN_MS && visible.first - beforeShown.t > EDGE_MS;
  expect.soft(shownStraddled ? `INCONCLUSIVE: no sample between ${round(beforeShown!.t)} and ${round(visible.first)} ms (the page stalled) around ${SHOW_WITHIN_MS} ms` : 'decided', 'label appearance observed').toBe('decided');
  expect.soft(visible.first ?? Infinity, `label visible within ${SHOW_WITHIN_MS} ms of the dispatch`).toBeLessThanOrEqual(SHOW_WITHIN_MS);
  bound('state', state, upper);
  // The label goes in the first game frame after the state's end: TTL + 250 ms plus one frame of this fixture
  // (its median frame gap; about 16 ms on a GPU, 160-190 ms on the CI-like software WebGL).
  bound('DOM label', dom, domUpper);
  expect.soft(state.back, 'the state does not come back after it expired').toBeNull();
  expect.soft(dom.back, 'the label does not come back after it went').toBeNull();
  expect.soft(summary.maxLabels, 'never more than one label with this text').toBeLessThanOrEqual(1);
  expect.soft(speechInChat(before, await chatText(page), [text, npc.name]), 'nothing of the balloon in the chat window').toEqual([]);
  await expectNoPageErrors(errors);
});

test('leaving the map while a balloon is open removes it (no balloon over the next map\'s objects)', async ({ page }, testInfo) => {
  test.setTimeout(300_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'testgm'); // the game master account can /move
  const npc = await nearestNpc(page);
  // A long line (about 11 s), so the map change comes well before the balloon would end by itself.
  const text = `Leaving ${npc.id} `.padEnd(60, '.');
  const label = page.locator('.label-speech').filter({ hasText: text });
  const ttl = expectedLifetimeMs(text);

  const map = await page.evaluate(() => (window as unknown as { __game: Game }).__game.mapNumber);
  const other = map === 2 ? 0 : 2; // Devias, or Lorencia when already there
  // In one page call (a page round trip took 23 s on a loaded machine, longer than the balloon): the balloon is
  // dispatched, seen on screen, the hero /moves, and the page watches until a second after the new map.
  const seen = await observeBalloon(page, npc.id, [text], 90_000, false, other);
  const mine = (s: Sample) => s.state && s.text === text;
  const shown = seen.samples.find((s) => mine(s) && s.labels > 0);
  const state = edges(seen.samples, mine);
  const dom = edges(seen.samples, (s) => s.anywhere > 0);
  const summary = { ttl, shown: round(shown?.t ?? null), movedAt: round(seen.movedAt ?? null), arrivedAt: round(seen.arrivedAt ?? null), state, dom };
  await attach(testInfo, 'balloon-map-change.json', { summary, seen });
  console.log(`[balloon-map-change] ${JSON.stringify(summary)}`);
  expect(shown, 'the balloon and its label are there before the move').toBeTruthy();
  expect(seen.arrivedAt, `the hero reached map ${other}`).not.toBeNull();
  // The map change, not the balloon's own end, removed it: it must have come before TTL - 250 ms.
  expect(seen.arrivedAt!, 'INCONCLUSIVE: the new map came after the balloon would have ended by itself').toBeLessThan(ttl - EDGE_MS);
  expect(state.firstAbsent, 'the balloon left the state by the time the new map was there').not.toBeNull();
  expect(state.firstAbsent!).toBeLessThanOrEqual(seen.arrivedAt!);
  expect(dom.firstAbsent, 'its label left the page by the time the new map was there').not.toBeNull();
  expect(dom.firstAbsent!).toBeLessThanOrEqual(seen.arrivedAt!);
  expect({ stateBack: state.back, domBack: dom.back }, 'nothing came back on the new map').toEqual({ stateBack: null, domBack: null });

  await expect(label).toHaveCount(0, { timeout: 5_000 });
  // The old NPC's id may belong to another object on the new map: it must not carry the old balloon.
  expect((await page.evaluate(() => (window as unknown as { __game: Game }).__game.debug.speechBubbles())).some((b) => b.text === text)).toBe(false);
  await expectNoPageErrors(errors);
});

test('a real click on an NPC that answers with C1 01 shows its balloon (the server\'s own reply)', async ({ page }) => {
  test.setTimeout(300_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  // A low-level account: Leo resets a character of level 350 or more for real, and the reset's warp home clears
  // every balloon, so testgm (level 400) never saw one on a fresh demo; its retry passed only because the first attempt
  // had reset it to level 1. Below 350 Leo only says so (C1 01), with no side effects. From after-1-0-2's 0d372a719.
  await enterWorld(page, 'test0');
  // Leo the Helper (371) in Lorencia answers with a spoken line (ObjectMessage), not a window.
  if (await page.evaluate(() => (window as unknown as { __game: Game }).__game.mapNumber) !== 0) {
    await page.evaluate(() => (window as unknown as { __game: Game }).__game.online.say('/move lorencia'));
    await expect.poll(() => page.evaluate(() => (window as unknown as { __game: Game }).__game.mapNumber), { timeout: 60_000 }).toBe(0);
  }
  await page.evaluate(() => (window as unknown as { __game: Game }).__game.online.walkTo({ x: 133, y: 126 }));
  const npcId = await page.waitForFunction(() => {
    const g = (window as unknown as { __game: Game }).__game;
    return [...g.online.characters.values()].find((c) => c.kind === 'npc' && c.monsterNumber === 371)?.id ?? null;
  }, null, { timeout: 90_000 }).then((h) => h.jsonValue()) as number;

  // The NPC must be on screen and nothing (HUD, window) may cover its centre, or the canvas never gets the click:
  // look for such a point, click it, and check the game's own pick was this NPC; try again if the camera was still moving.
  const clickNpc = async (id: number): Promise<number | null> => {
    const point = await page.evaluate(async (npc) => {
      const THREE = await import('three');
      const g = (window as unknown as { __game: Game }).__game;
      const character = g.online.characters.get(npc);
      if (!character) return null;
      const box = new THREE.Box3();
      character.pickBounds(box);
      const c = box.getCenter(new THREE.Vector3()).project(g.camera);
      const rect = document.querySelector('#view')!.getBoundingClientRect();
      const x = rect.left + ((c.x + 1) / 2) * rect.width;
      const y = rect.top + ((1 - c.y) / 2) * rect.height;
      const top = document.elementFromPoint(x, y);
      return top && top === document.querySelector('#view') ? { x, y } : null;
    }, id);
    if (!point) return null;
    await page.mouse.click(point.x, point.y);
    return page.evaluate(() => (window as unknown as { __game: Game }).__game.debug.lastPick?.id ?? null);
  };
  // The game's own pick was this NPC, and the server's reply (not a dispatched one) put a balloon over it.
  await expect.poll(() => clickNpc(npcId), { timeout: 30_000, intervals: [500, 1_000, 2_000] }).toBe(npcId);
  // The first click may only walk the hero or be swallowed while the map loads: click again until the NPC speaks.
  await expect.poll(async () => {
    const said = (await bubbleOf(page, npcId))?.text ?? '';
    if (!said) await clickNpc(npcId);
    return said;
  }, { timeout: 45_000, intervals: [1_000, 2_000, 3_000] }).not.toBe('');
  const text = (await bubbleOf(page, npcId))!.text;
  await expect(page.locator('.label-speech').filter({ hasText: text })).toHaveCount(1, { timeout: 3_000 });
  await expectNoPageErrors(errors);
});
