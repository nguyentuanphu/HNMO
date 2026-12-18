import { test, expect } from '@playwright/test';
import fs, { mkdirSync } from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { enterWorld, expectNoPageErrors, moveAndLand } from './helpers.js';
import { walkAndVerifyArrival } from './v3-sweep-helpers.js';
import { analyzePngFile, buildContactSheet } from '../../tools/v3-pixel-audit.mjs';

const SHOTS_DIR = process.env.V3_SHOTS ?? 'test-results/v3/maps';
const SHEETS_DIR = process.env.V3_SHEETS ?? 'test-results/v3-contact-sheets';
mkdirSync(SHOTS_DIR, { recursive: true });
mkdirSync(SHEETS_DIR, { recursive: true });

interface MapTourStop {
  map: string;
  viewpoints: { name: string; x: number; y: number }[];
}

const MAP_STOPS: MapTourStop[] = [
  { map: 'lorencia', viewpoints: [{ name: 'town', x: 138, y: 128 }, { name: 'east-bridge', x: 185, y: 128 }, { name: 'north-gate', x: 138, y: 80 }] },
  { map: 'noria', viewpoints: [{ name: 'town', x: 174, y: 112 }, { name: 'east', x: 198, y: 112 }] },
  { map: 'devias', viewpoints: [{ name: 'town', x: 212, y: 40 }, { name: 'castle', x: 222, y: 74 }] },
  { map: 'dungeon', viewpoints: [{ name: 'gate', x: 108, y: 245 }] },
  { map: 'losttower', viewpoints: [{ name: 'entry', x: 208, y: 78 }] },
  { map: 'atlans', viewpoints: [{ name: 'safe', x: 22, y: 22 }] },
  { map: 'tarkan', viewpoints: [{ name: 'safe', x: 196, y: 66 }] },
  { map: 'aida', viewpoints: [{ name: 'safe', x: 84, y: 14 }] },
  { map: 'elbeland', viewpoints: [{ name: 'town', x: 54, y: 220 }] },
];

test('V3 map tour checks pure-black, missing-texture surfaces, and __viewer missingAssets', { tag: '@visual-sweep-long' }, async ({ page }) => {
  test.setTimeout(30 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  await enterWorld(page, process.env.ACCOUNT ?? 'test400');

  const failures: string[] = [];
  for (const stop of MAP_STOPS) {
    await moveAndLand(page, stop.map);
    const tiles: { path: string; label: string }[] = [];

    for (const vp of stop.viewpoints) {
      await walkAndVerifyArrival(page, vp, {
        tolerance: 2,
        timeoutMs: 90_000,
        label: `${stop.map}/${vp.name}`,
      });

      const shotPath = path.join(SHOTS_DIR, `${stop.map}-${vp.name}.png`);
      await page.screenshot({ path: shotPath });
      tiles.push({ path: shotPath, label: `${stop.map}:${vp.name}` });

      const audit = await analyzePngFile(shotPath);
      if (!audit.ok) {
        failures.push(`${stop.map}/${vp.name}: ${audit.issues.join(', ')}`);
      }
    }

    const missing = await page.evaluate(() => {
      const v = (window as unknown as { __viewer?: { missingAssets?: readonly { map: number; objectId: number; file: string }[] } }).__viewer;
      return v?.missingAssets ?? [];
    });
    if (missing.length > 0) {
      failures.push(`${stop.map}: ${missing.length} missingAssets (${missing.slice(0, 5).map((m) => m.file).join(', ')})`);
    }

    await buildContactSheet(tiles, path.join(SHEETS_DIR, `map-${stop.map}.png`), { cols: 3 });
  }

  await expectNoPageErrors(errors);
  expect(failures, `V3 map tour failures:\n${failures.join('\n')}`).toEqual([]);
});

const MIME_BY_EXT: Record<string, string> = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.mjs': 'application/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.att': 'application/octet-stream',
};

function startEphemeralClientServer(): Promise<{ url: string; close: () => Promise<void> }> {
  const here = path.dirname(fileURLToPath(import.meta.url));
  const webRoot = path.resolve(here, '..', '..');
  const publicDir = path.join(webRoot, 'public');
  const threeDir = path.join(webRoot, 'node_modules', 'three');
  const dataDir = path.resolve(webRoot, '..', 'src', 'bin', 'Data');

  const tryServeFile = (baseDir: string, rel: string): string | null => {
    const resolved = path.resolve(baseDir, rel.replace(/\\/g, '/'));
    if (!resolved.startsWith(baseDir + path.sep) && resolved !== baseDir) return null;
    if (!fs.existsSync(resolved) || !fs.statSync(resolved).isFile()) return null;
    return resolved;
  };

  const server = http.createServer((req, res) => {
    const reqPath = decodeURIComponent((req.url ?? '/').split('?')[0]);
    if (reqPath === '/v3-tour-harness.html') {
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
      res.end(
        '<!doctype html><html><head><script type="importmap">{"imports":{"three":"/vendor/three/build/three.module.js","three/examples/jsm/loaders/KTX2Loader.js":"/vendor/three/examples/jsm/loaders/KTX2Loader.js"}}</script></head><body></body></html>',
      );
      return;
    }

    let resolved: string | null = null;
    if (reqPath.startsWith('/data/')) {
      resolved = tryServeFile(dataDir, reqPath.slice('/data/'.length));
    } else if (reqPath.startsWith('/vendor/three/')) {
      resolved =
        tryServeFile(threeDir, reqPath.slice('/vendor/three/'.length))
        ?? tryServeFile(publicDir, reqPath.replace(/^\/+/, ''));
    } else {
      resolved = tryServeFile(publicDir, reqPath.replace(/^\/+/, ''));
    }

    if (!resolved) {
      res.writeHead(404);
      res.end('Not found');
      return;
    }
    const ext = path.extname(resolved).toLowerCase();
    res.writeHead(200, { 'Content-Type': MIME_BY_EXT[ext] ?? 'application/octet-stream' });
    fs.createReadStream(resolved).pipe(res);
  });

  return new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(0, '127.0.0.1', () => {
      const address = server.address();
      if (!address || typeof address === 'string') {
        reject(new Error('Expected TCP server address'));
        return;
      }
      resolve({
        url: `http://127.0.0.1:${address.port}`,
        close: () =>
          new Promise<void>((done) => {
            server.closeAllConnections?.();
            server.close(() => done());
          }),
      });
    });
  });
}

test.describe('V3 map tour walk & arrival controls', () => {
  test('walkAndVerifyArrival succeeds on progressive arrival and exact-cell match', async ({ page }) => {
    await page.setContent(`<!doctype html><html><body><script>
      window.__game = {
        online: {
          hero: { cell: { x: 138, y: 128 }, isWalking: false },
          goal: null,
          changingMap: false,
          walkTo(target) {
            if (this.hero.cell.x === target.x && this.hero.cell.y === target.y) {
              this.goal = null;
              return false;
            }
            this.goal = { x: target.x, y: target.y };
            this.hero.isWalking = true;
            setTimeout(() => { this.hero.cell = { x: 162, y: 128 }; }, 40);
            setTimeout(() => {
              this.hero.cell = { x: target.x, y: target.y };
              this.hero.isWalking = false;
              this.goal = null;
            }, 90);
            return true;
          },
        },
      };
    </script></body></html>`);

    const walked = await walkAndVerifyArrival(page, { x: 185, y: 128 }, {
      tolerance: 2,
      timeoutMs: 2_000,
      pollIntervalMs: 25,
      label: 'mock/east-bridge',
    });
    expect(walked.alreadyAtTarget).toBe(false);
    expect(walked.distance).toBe(0);
    expect(walked.arrivedAt).toEqual({ x: 185, y: 128 });

    // Exact cell already reached: OnlineWorld.walkTo returns false, helper recognizes arrival.
    const already = await walkAndVerifyArrival(page, { x: 185, y: 128 }, {
      tolerance: 2,
      timeoutMs: 1_000,
      label: 'mock/already-there',
    });
    expect(already.alreadyAtTarget).toBe(true);
    expect(already.distance).toBe(0);
  });

  test('negative: walkAndVerifyArrival FAILS loudly when walkTo fails or hero never arrives', async ({ page }) => {
    // 1. walkTo returns false while hero is far from target (must fail before any capture).
    await page.setContent(`<!doctype html><html><body><script>
      window.__game = {
        online: {
          hero: { cell: { x: 138, y: 128 }, isWalking: false },
          goal: null,
          changingMap: false,
          walkTo() { return false; },
        },
      };
    </script></body></html>`);

    let captures = 0;
    await expect(
      walkAndVerifyArrival(page, { x: 185, y: 128 }, { timeoutMs: 1_000, label: 'neg/walkTo-false' }).then(() => {
        captures += 1;
      }),
    ).rejects.toThrow(/neg\/walkTo-false: walkTo\(185, 128\) returned false/);
    expect(captures).toBe(0);

    // 2. walkTo returns true, but hero remains stuck walking at (138, 128) until timeout.
    await page.evaluate(() => {
      const g = (window as unknown as {
        __game: { online: { hero: { isWalking: boolean }; goal: { x: number; y: number } | null; walkTo(cell: { x: number; y: number }): boolean } };
      }).__game;
      g.online.walkTo = (target) => {
        g.online.goal = { x: target.x, y: target.y };
        g.online.hero.isWalking = true;
        return true;
      };
    });

    await expect(
      walkAndVerifyArrival(page, { x: 185, y: 128 }, { tolerance: 2, timeoutMs: 250, pollIntervalMs: 40, label: 'neg/stalled' }),
    ).rejects.toThrow(/neg\/stalled: walkTo\(185, 128\) did not arrive within 250ms/);

    // 3. walkTo returns true, hero stops short at (150, 128) outside tolerance.
    await page.evaluate(() => {
      const g = (window as unknown as {
        __game: {
          online: {
            hero: { cell: { x: number; y: number }; isWalking: boolean };
            goal: { x: number; y: number } | null;
            walkTo(cell: { x: number; y: number }): boolean;
          };
        };
      }).__game;
      g.online.walkTo = (target) => {
        g.online.goal = { x: target.x, y: target.y };
        g.online.hero.isWalking = true;
        setTimeout(() => {
          g.online.hero.cell = { x: 150, y: 128 };
          g.online.hero.isWalking = false;
          g.online.goal = null;
        }, 40);
        return true;
      };
    });

    await expect(
      walkAndVerifyArrival(page, { x: 185, y: 128 }, { tolerance: 2, timeoutMs: 1_000, pollIntervalMs: 25, label: 'neg/short-stop' }),
    ).rejects.toThrow(/neg\/short-stop: walk stopped without arriving.*distance 35 > tolerance 2/);
  });

  test('ephemeral server: real OnlineWorld.walkTo against Lorencia terrain arrives and rejects NOMOVE cell', async ({ page }) => {
    const srv = await startEphemeralClientServer();
    try {
      await page.goto(`${srv.url}/v3-tour-harness.html`);
      const setup = await page.evaluate(async () => {
        const THREE = await import('three');
        const load = <T>(moduleUrl: string): Promise<T> => import(moduleUrl) as Promise<T>;
        const { parseTerrainAttributes } = await load<typeof import('../../src/formats.js')>('/js/formats.js');
        const { OnlineWorld } = await load<typeof import('../../src/game/online.js')>('/js/game/online.js');
        const attResp = await fetch('/data/World1/EncTerrain1.att');
        if (!attResp.ok) return { ok: false, reason: `HTTP ${attResp.status} for EncTerrain1.att` };
        const flags = parseTerrainAttributes(new Uint8Array(await attResp.arrayBuffer()));

        interface StepHero {
          id: number;
          name: string;
          kind: 'player';
          dead: boolean;
          cell: { x: number; y: number };
          position: { x: number; y: number; set(x: number, y: number): void };
          path: { x: number; y: number }[];
          angle: number;
          action: number;
          group: InstanceType<typeof THREE.Group>;
          companions: never[];
          isPlayingOnce: boolean;
          readonly isWalking: boolean;
          placeAt(x: number, y: number): void;
          walk(cells: { x: number; y: number }[]): void;
          nearestCell(): { x: number; y: number };
          update(): void;
          release(): void;
        }

        const hero: StepHero = {
          id: 1,
          name: 'V3TourHero',
          kind: 'player',
          dead: false,
          cell: { x: 138, y: 128 },
          position: {
            x: 13850,
            y: 12850,
            set(x: number, y: number) { this.x = x; this.y = y; },
          },
          path: [],
          angle: 0,
          action: 0,
          group: new THREE.Group(),
          companions: [],
          isPlayingOnce: false,
          get isWalking() { return this.path.length > 0; },
          placeAt(x: number, y: number) {
            this.cell = { x, y };
            this.position.set(x * 100 + 50, y * 100 + 50);
            this.path = [];
          },
          walk(cells: { x: number; y: number }[]) { this.path = cells.slice(); },
          nearestCell() { return { ...this.cell }; },
          update() {
            const next = this.path.shift();
            if (next) {
              this.cell = { x: next.x, y: next.y };
              this.position.set(next.x * 100 + 50, next.y * 100 + 50);
            }
          },
          release() {},
        };

        const connection = {
          onPacket: () => () => undefined,
          send: () => undefined,
        };
        const online = new OnlineWorld({
          connection: connection as unknown as ConstructorParameters<typeof OnlineWorld>[0]['connection'],
          root: new THREE.Group(),
          world: { mapNumber: 0, flags, heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3) },
          hero: hero as unknown as ConstructorParameters<typeof OnlineWorld>[0]['hero'],
          playerId: 1,
        });

        const timer = setInterval(() => {
          hero.update();
          online.update(1 / 60);
        }, 10);
        (window as unknown as { __game: unknown; __stopLoop: () => void }).__game = { online, hero };
        (window as unknown as { __stopLoop: () => void }).__stopLoop = () => clearInterval(timer);
        return { ok: true };
      });
      expect(setup).toEqual({ ok: true });

      try {
        const arrived = await walkAndVerifyArrival(page, { x: 185, y: 128 }, {
          tolerance: 2,
          timeoutMs: 10_000,
          pollIntervalMs: 30,
          label: 'lorencia/east-bridge',
        });
        expect(arrived.arrivedAt).toEqual({ x: 185, y: 128 });
        expect(arrived.distance).toBe(0);

        // Lorencia NOMOVE cell (135, 121): real OnlineWorld.walkTo returns false and helper fails closed.
        await expect(
          walkAndVerifyArrival(page, { x: 135, y: 121 }, {
            tolerance: 2,
            timeoutMs: 2_000,
            label: 'lorencia/blocked-cell',
          }),
        ).rejects.toThrow(/lorencia\/blocked-cell: walkTo\(135, 121\) returned false/);
      } finally {
        await page.evaluate(() => (window as unknown as { __stopLoop?: () => void }).__stopLoop?.());
      }
    } finally {
      await srv.close();
    }
  });
});
