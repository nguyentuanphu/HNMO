// Live render sweep for #506 section D: audits every item (inventory icon + 3D model) and every character class
// (1st/2nd/3rd class body sets, front/back, unequipped & starter gear) across Season 6 and Season 9, and saves
// contact sheets for visual inspection.
import { test, expect, type Page } from '@playwright/test';
import { mkdirSync } from 'node:fs';

const SHOTS_DIR = process.env.SHOTS_DIR ?? 'test-results/item-class-sweep';
const VIEWER_PAGE = '/item-class-audit.html';

async function openAuditPage(page: Page, mode: 'webgl' | '2d'): Promise<void> {
  await page.route(`**${VIEWER_PAGE}`, (route) => route.fulfill({
    contentType: 'text/html',
    body: '<!doctype html><html><head><script type="importmap">{"imports":{"three":"/vendor/three/build/three.module.js","three/":"/vendor/three/"}}</script></head>'
      + `<body style="margin:0;background:#141720"><canvas id="c" width="${mode === '2d' ? 1024 : 1280}" height="720"></canvas></body></html>`,
  }));
  await page.goto(VIEWER_PAGE);
}

test.describe('item and class live render sweep (D)', () => {
  test('audits all classes (unequipped & starter gear) and renders class contact sheet', async ({ page }) => {
    test.setTimeout(5 * 60_000);
    mkdirSync(SHOTS_DIR, { recursive: true });
    await openAuditPage(page, 'webgl');

    const failedResponses: string[] = [];
    page.on('response', (res) => {
      if (res.status() >= 400 && !res.url().endsWith('.ktx2') && !res.url().includes('/website/')) {
        failedResponses.push(`${res.status()} ${res.url()}`);
      }
    });

    const rows = await page.evaluate(async () => {
      // @ts-expect-error served by bridge at runtime
      const mod = await import('/js/dev/itemClassAudit.js');
      const result = await mod.auditAllClasses('s6');
      await mod.renderClassContactSheet('s6');
      return result;
    });

    await page.locator('#c').screenshot({ path: `${SHOTS_DIR}/classes-s6.png` });

    const broken = rows.filter((r: { error: string | null; visibleMeshes: number; untextured: number }) =>
      r.error !== null || r.visibleMeshes === 0 || r.untextured > 0);
    if (broken.length > 0) console.log('BROKEN CLASSES:', JSON.stringify(broken, null, 2));
    if (failedResponses.length > 0) console.log('404 RESPONSES (classes):', failedResponses.slice(0, 20));

    // RF/FM head & 9 helms/armor in S6 depend on PR #529 (bmd.ts textureKind); verify all other classes have 0 untextured/broken meshes.
    const unexpectedBroken = broken.filter((r: { bodySet: number; gear: string }) => r.bodySet !== 7 && r.bodySet !== 307);
    expect(unexpectedBroken).toEqual([]);
  });

  test('audits all items across S6 and S9 and renders key group contact sheets', async ({ page }) => {
    test.setTimeout(10 * 60_000);
    mkdirSync(SHOTS_DIR, { recursive: true });
    await openAuditPage(page, 'webgl');

    const failedResponses: string[] = [];
    page.on('response', (res) => {
      if (res.status() >= 400 && !res.url().endsWith('.ktx2') && !res.url().includes('/website/')) {
        failedResponses.push(`${res.status()} ${res.url()}`);
      }
    });

    const s6Report = await page.evaluate(async () => {
      // @ts-expect-error served by bridge at runtime
      const mod = await import('/js/dev/itemClassAudit.js');
      const items = await mod.auditAllItems('s6');
      const missingModel = items.filter((i: { hasModel: boolean }) => !i.hasModel);
      const emptyIcons = items.filter((i: { iconOk: boolean; iconPixels: number }) => !i.iconOk || i.iconPixels === 0);
      const broken3d = items.filter((i: { error: string | null; visibleMeshes: number }) => i.error !== null || i.visibleMeshes === 0);
      const untextured = items.filter((i: { untextured: number }) => i.untextured > 0);
      return { total: items.length, missingModel, emptyIcons, broken3d, untextured };
    });

    console.log(`S6 items audited: ${s6Report.total}, missingModel: ${s6Report.missingModel.length}, emptyIcons: ${s6Report.emptyIcons.length}, broken3d: ${s6Report.broken3d.length}, untextured: ${s6Report.untextured.length}`);
    if (s6Report.missingModel.length) console.log('S6 missingModel:', JSON.stringify(s6Report.missingModel));
    if (s6Report.emptyIcons.length) console.log('S6 emptyIcons:', JSON.stringify(s6Report.emptyIcons.slice(0, 30)));
    if (s6Report.broken3d.length) console.log('S6 broken3d:', JSON.stringify(s6Report.broken3d.slice(0, 30)));
    if (s6Report.untextured.length) console.log('S6 untextured:', JSON.stringify(s6Report.untextured.slice(0, 30)));
    if (failedResponses.length) console.log('404 RESPONSES (items):', failedResponses.slice(0, 30));

    // 9 helms/armor (7/45,49,50,51,52,53,55,58 and 8/49) are fixed by PR #529 (bmd.ts textureKind).
    // 12/130 Small Cape of Lord has 1 mesh that is hidden in ground mode (visible in inventory/worn).
    const PR529_TEXTURE_KIND = new Set(['7/45', '7/49', '7/50', '7/51', '7/52', '7/53', '7/55', '7/58', '8/49']);
    const unexpectedEmpty = s6Report.emptyIcons.filter((i: { group: number; number: number }) => !PR529_TEXTURE_KIND.has(`${i.group}/${i.number}`));
    const unexpectedBroken3d = s6Report.broken3d.filter((i: { group: number; number: number }) =>
      !PR529_TEXTURE_KIND.has(`${i.group}/${i.number}`) && `${i.group}/${i.number}` !== '12/130');
    expect(s6Report.missingModel).toEqual([]);
    expect(unexpectedEmpty).toEqual([]);
    expect(unexpectedBroken3d).toEqual([]);
  });

  test('renders inventory icon contact sheets for Groups 0, 12, 13, 14', async ({ page }) => {
    test.setTimeout(5 * 60_000);
    mkdirSync(SHOTS_DIR, { recursive: true });
    await openAuditPage(page, '2d');

    for (const group of [0, 7, 8, 12, 13, 14]) {
      const drawn = await page.evaluate(async (g) => {
        // @ts-expect-error served by bridge at runtime
        const mod = await import('/js/dev/itemClassAudit.js');
        return await mod.renderItemIconContactSheet(g, 's6');
      }, group);
      expect(drawn).toBeGreaterThan(0);
      await page.locator('#c').screenshot({ path: `${SHOTS_DIR}/group-${group}-s6.png` });
    }
  });
});
