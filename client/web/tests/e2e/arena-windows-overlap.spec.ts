// Checks all Arena windows (#hnmo-arena-panel at home + in Arena, and #arena-scoreboard in all 3 battle modes)
// at 1024x768, 1366x768, and 390x844 in EN and VI for text overlap and out-of-bounds overflow.
import { test, expect, type Page } from '@playwright/test';

const LAYOUT_CHECK_JS = `((panel) => {
  const faults = [];
  const pr = panel.getBoundingClientRect();
  const scrolls = panel.scrollHeight > panel.clientHeight + 2;
  const boxes = [];
  const walker = document.createTreeWalker(panel, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    if (!node.data.trim()) continue;
    const el = node.parentElement;
    if (!el || el.offsetParent === null) continue;
    const cs = getComputedStyle(el);
    if (parseFloat(cs.opacity) < 0.1 || cs.visibility === 'hidden') continue;
    const range = document.createRange();
    range.selectNodeContents(node);
    const r = range.getBoundingClientRect();
    if (r.width < 0.5 || r.height < 0.5) continue;
    const scroller = el.closest('.hnmo-modal-body, .hnmo-panel-body, .scroll-pane');
    const scrollerScrolls = !!(scroller && scroller.scrollHeight > scroller.clientHeight + 2);
    if (scrollerScrolls) {
      const sr = scroller.getBoundingClientRect();
      if (r.bottom <= sr.top + 1 || r.top >= sr.bottom - 1) continue;
    }
    if (r.left < pr.left - 2 || r.right > pr.right + 2 || (!scrolls && !scrollerScrolls && (r.top < pr.top - 2 || r.bottom > pr.bottom + 2))) {
      faults.push('outside:' + node.data.trim());
    }
    boxes.push({ text: node.data.trim(), r });
  }
  for (let i = 0; i < boxes.length; i++) {
    for (let j = i + 1; j < boxes.length; j++) {
      const a = boxes[i].r, b = boxes[j].r;
      if (a.right > b.left + 2 && b.right > a.left + 2 && a.bottom > b.top + 2 && b.bottom > a.top + 2) {
        faults.push('overlap:' + boxes[i].text + '|' + boxes[j].text);
      }
    }
  }
  return faults;
})`;

const VIEWPORTS = [
  { name: '1024x768', width: 1024, height: 768 },
  { name: '1366x768', width: 1366, height: 768 },
  { name: '740x360', width: 740, height: 360 },
  { name: '844x390', width: 844, height: 390 },
  { name: '390x844', width: 390, height: 844 },
] as const;

const LANGUAGES = ['en', 'vi'] as const;

function fakeF553Packet(payload: unknown): number[] {
  const json = JSON.stringify(payload);
  const enc = new TextEncoder().encode(json);
  // C2 <lenHi> <lenLo> F5 53 <4-byte length?> — we stub packets.read or pass via ArenaWindow.state?
  // Let's check: ArenaWindow.handle calls packets.read('ServerToClient', 'HnmoArenaTravelState', bytes).
  // Easier: build a real packet or call the public handle? No, packets.read reads UTF-8 string!
  // Let's encode C2 length F5 53 + null-terminated UTF-8 or use packets.write if available,
  // or simply test ArenaWindow via handle() with a minimal F5 53 packet.
  const total = 5 + enc.length + 1;
  const buf = new Array<number>(total).fill(0);
  buf[0] = 0xc2;
  buf[1] = (total >> 8) & 0xff;
  buf[2] = total & 0xff;
  buf[3] = 0xf5;
  buf[4] = 0x53;
  for (let i = 0; i < enc.length; i++) buf[5 + i] = enc[i]!;
  return buf;
}

async function setupArenaPage(page: Page, language: 'en' | 'vi'): Promise<void> {
  await page.goto('/index.html');
  await page.evaluate(async (lang) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    await (await load('i18n')).setLanguage(lang);
    for (const el of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) {
      el.style.display = 'none';
    }
    const { ArenaWindow } = await load('ui/arenaWindow');
    const realmView = {
      status: 'open',
      reason: null,
      players: 12,
      maxPlayers: 100,
      host: '127.0.0.1',
      port: 55901,
    };
    const arena = new ArenaWindow({
      realm: {
        view: () => realmView,
        subscribe: () => () => undefined,
        watch: () => () => undefined,
        retry: () => undefined,
        confirm: async () => 'open',
      },
      send: () => undefined,
      message: () => undefined,
      home: () => ({ host: '127.0.0.1', port: 55901, season: 's9', name: 'Season 9' }),
      heroCell: () => ({ x: 200, y: 200 }),
      travel: () => undefined,
    });
    (window as unknown as { __arena: unknown }).__arena = arena;
    arena.open();
  }, language);
}

async function pushArenaState(page: Page, state: unknown): Promise<void> {
  const bytes = fakeF553Packet(state);
  await page.evaluate((raw) => {
    const arena = (window as unknown as { __arena: { handle(b: Uint8Array): boolean } }).__arena;
    arena.handle(new Uint8Array(raw));
  }, bytes);
}

async function checkElementLayout(page: Page, selector: string, viewport: { width: number; height: number }): Promise<string[]> {
  return page.evaluate(
    ({ sel, checkSrc, vw, vh }) => {
      const el = document.querySelector(sel) as HTMLElement | null;
      if (!el) return [`missing:${sel}`];
      const cs = getComputedStyle(el);
      if (cs.display === 'none' || cs.visibility === 'hidden') return [`hidden:${sel}`];
      const r = el.getBoundingClientRect();
      const faults: string[] = [];
      if (r.left < -2 || r.right > vw + 2 || r.top < -2 || r.bottom > vh + 2) {
        faults.push(`panel-oob:${sel}(${Math.round(r.left)},${Math.round(r.top)},${Math.round(r.right)},${Math.round(r.bottom)} in ${vw}x${vh})`);
      }
      const fn = eval(checkSrc) as (p: HTMLElement) => string[];
      return [...faults, ...fn(el)];
    },
    { sel: selector, checkSrc: LAYOUT_CHECK_JS, vw: viewport.width, vh: viewport.height },
  );
}

for (const vp of VIEWPORTS) {
  for (const lang of LANGUAGES) {
    test(`Arena windows (${vp.name}, ${lang}) have no overlap or overflow`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height });
      await setupArenaPage(page, lang);

      // 1. At home with points shop
      await pushArenaState(page, {
        inArena: false,
        account: 'test1',
        ticket: '',
        shop: {
          points: 42,
          items: [
            { index: 0, Category: 'Buffs', NameEn: 'Bless of Light (Greater)', NameVi: 'Phước Lành Ánh Sáng (Lớn)', Price: 15 },
            { index: 1, Category: 'Jewels', NameEn: 'Jewel of Soul x10', NameVi: 'Ngọc Tâm Linh x10', Price: 30 },
          ],
        },
      });
      await expect(page.locator('#hnmo-arena-panel')).toBeVisible();
      expect(await checkElementLayout(page, '#hnmo-arena-panel', vp)).toEqual([]);

      // 2. In Arena: Ranked 1v1 + Team Battle + Battle Royale + Guild War
      await pushArenaState(page, {
        inArena: true,
        account: 'test1',
        ticket: '',
        ranked: {
          rating: 1245,
          wins: 12,
          losses: 4,
          weekWins: 5,
          weekLosses: 1,
          queued: false,
          inDuel: false,
          waiting: 3,
          week: [
            { name: 'DarkKnight01', className: 'Blade Master', rating: 1410, wins: 20, losses: 3, weekWins: 8, weekLosses: 1 },
            { name: 'SoulMaster99', className: 'Grand Master', rating: 1350, wins: 15, losses: 5, weekWins: 6, weekLosses: 2 },
          ],
          top: [
            { name: 'LegendHero', className: 'Blade Master', rating: 1600, wins: 50, losses: 6, weekWins: 10, weekLosses: 0 },
          ],
        },
        team: {
          queued: true,
          waiting: 4,
          size: 5,
          minSize: 3,
          killsToWin: 30,
          minutes: 10,
          running: true,
          side: 1,
          scoreA: 3,
          scoreB: 2,
          secondsLeft: 420,
          ended: false,
          winner: 0,
          teamA: [{ name: 'RedLeader', kills: 2 }],
          teamB: [{ name: 'BlueMage', kills: 1 }],
        },
        royale: {
          times: '14:00, 20:00',
          next: '20:00',
          nextSydney: '20:00',
          secondsToStart: 180,
          signupOpen: true,
          signedUp: false,
          signups: 8,
          minPlayers: 6,
          running: false,
          fighter: false,
          alive: true,
          kills: 0,
          left: 8,
          total: 8,
          secondsLeft: 0,
          zoneX: 50,
          zoneY: 50,
          zoneRadius: 30,
          finalX: 50,
          finalY: 50,
          ended: false,
          place: 0,
        },
        guildWar: {
          days: 'Sat, Sun',
          times: '21:00',
          nextSydney: '21:00',
          secondsToStart: 300,
          signupOpen: true,
          signedUp: false,
          myGuild: 'Dragons',
          minMembers: 3,
          guilds: [
            { name: 'Dragons', count: 3 },
            { name: 'Phoenix', count: 2 },
          ],
          running: false,
          waiting: 5,
          side: 0,
          guildA: 'Dragons',
          guildB: 'Phoenix',
          scoreA: 0,
          scoreB: 0,
          secondsLeft: 0,
          flags: [],
          captureSeconds: 10,
          ended: false,
          winner: 0,
          champion: 'Dragons',
        },
      });
      expect(await checkElementLayout(page, '#hnmo-arena-panel', vp)).toEqual([]);
      expect(await checkElementLayout(page, '#arena-scoreboard', vp)).toEqual([]);

      // 3. Scoreboard in Battle Royale (outside safe zone)
      await pushArenaState(page, {
        inArena: true,
        account: 'test1',
        ticket: '',
        royale: {
          times: '14:00, 20:00',
          secondsToStart: 0,
          signupOpen: false,
          signedUp: true,
          signups: 12,
          minPlayers: 6,
          running: true,
          fighter: true,
          alive: true,
          kills: 3,
          left: 5,
          total: 12,
          secondsLeft: 95,
          zoneX: 50,
          zoneY: 50,
          zoneRadius: 20,
          finalX: 50,
          finalY: 50,
          ended: false,
          place: 0,
        },
      });
      expect(await checkElementLayout(page, '#arena-scoreboard', vp)).toEqual([]);

      // 4. Scoreboard in Guild War
      await pushArenaState(page, {
        inArena: true,
        account: 'test1',
        ticket: '',
        guildWar: {
          days: 'Sat, Sun',
          times: '21:00',
          secondsToStart: 0,
          signupOpen: false,
          signedUp: true,
          myGuild: 'Dragons',
          minMembers: 3,
          guilds: [
            { name: 'Dragons', count: 3 },
            { name: 'Phoenix', count: 3 },
          ],
          running: true,
          waiting: 0,
          side: 1,
          guildA: 'Dragons',
          guildB: 'Phoenix',
          scoreA: 14,
          scoreB: 11,
          secondsLeft: 310,
          flags: [
            { x: 79, y: 27, owner: 1, taking: 0, seconds: 0 },
            { x: 89, y: 27, owner: 1, taking: 2, seconds: 4 },
            { x: 100, y: 33, owner: 2, taking: 0, seconds: 0 },
          ],
          captureSeconds: 10,
          ended: false,
          winner: 0,
        },
      });
      expect(await checkElementLayout(page, '#arena-scoreboard', vp)).toEqual([]);
    });
  }
}
