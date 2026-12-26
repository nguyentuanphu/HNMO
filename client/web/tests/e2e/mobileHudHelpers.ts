// Strict TypeScript helpers for Mobile & Tablet Landscape HUD layout, touch hit-testing,
// RmlUi artwork verification, and Classic 0.97d / portrait lock behavior.
import { expect, type Page } from '@playwright/test';
import { dismissOnboarding } from './helpers.js';
import type { LiveGameWindow } from './liveHelpers.js';

export interface MobileViewportSpec {
  name: string;
  width: number;
  height: number;
  isMobile: boolean;
  hasTouch: boolean;
}

export const MOBILE_LANDSCAPE_VIEWPORTS: readonly MobileViewportSpec[] = [
  { name: 'phone-844x390', width: 844, height: 390, isMobile: true, hasTouch: true },
  { name: 'phone-932x430', width: 932, height: 430, isMobile: true, hasTouch: true },
  { name: 'tablet-1024x768', width: 1024, height: 768, isMobile: false, hasTouch: true },
];

export interface ScreenRect {
  name: string;
  left: number;
  top: number;
  right: number;
  bottom: number;
  width: number;
  height: number;
}

export interface RectOverlap {
  a: string;
  b: string;
  overlapX: number;
  overlapY: number;
}

export interface RmlArtworkAudit {
  hasShadowRoot: boolean;
  styledSpriteCount: number;
  imgSpriteCount: number;
  canvasCount: number;
  nonBlankCanvasCount: number;
  goldText: string | null;
}

export interface MobileAutoPlayWindow extends LiveGameWindow {
  __game: LiveGameWindow['__game'] & {
    autoPlay?: {
      active: boolean;
      requestStart?(): void;
      requestStop?(): void;
    };
  };
}

/** Detects pairwise axis-aligned bounding-box intersections above minOverlapPx. */
export function findOverlappingRects(
  rects: readonly ScreenRect[],
  minOverlapPx = 1,
): RectOverlap[] {
  const overlaps: RectOverlap[] = [];
  for (let i = 0; i < rects.length; i++) {
    for (let j = i + 1; j < rects.length; j++) {
      const a = rects[i];
      const b = rects[j];
      const overlapX = Math.min(a.right, b.right) - Math.max(a.left, b.left);
      const overlapY = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
      if (overlapX > minOverlapPx && overlapY > minOverlapPx) {
        overlaps.push({
          a: a.name,
          b: b.name,
          overlapX: Math.round(overlapX * 10) / 10,
          overlapY: Math.round(overlapY * 10) / 10,
        });
      }
    }
  }
  return overlaps;
}

/** Returns true when the rect stays within the viewport bounds within tolerancePx. */
export function isWithinViewport(
  rect: ScreenRect,
  viewport: { width: number; height: number },
  tolerancePx = 2,
): boolean {
  return (
    rect.left >= -tolerancePx
    && rect.top >= -tolerancePx
    && rect.right <= viewport.width + tolerancePx
    && rect.bottom <= viewport.height + tolerancePx
  );
}

/** Returns true when the rect intrudes into the center 40% gameplay band. */
export function isInsideCenterPlayArea(
  rect: ScreenRect,
  viewport: { width: number; height: number },
): boolean {
  const center = {
    left: viewport.width * 0.3,
    right: viewport.width * 0.7,
    top: viewport.height * 0.3,
    bottom: viewport.height * 0.7,
  };
  return (
    rect.left < center.right
    && rect.right > center.left
    && rect.top < center.bottom
    && rect.bottom > center.top
  );
}

/** A phone starts with the top row (bag, Alt, menu, auto play) folded: opens it. */
export async function openTopRow(page: Page): Promise<void> {
  const fold = page.locator('#mobileRowFold');
  await expect(fold).toBeVisible({ timeout: 20_000 });
  if (await fold.getAttribute('aria-expanded') === 'false') await fold.tap();
}

/** Activates touch controls & MobileHud cleanly on both phone and tablet touch contexts. */
export async function ensureTouchHudActive(
  page: Page,
  viewport: { width: number; height: number },
): Promise<void> {
  await dismissOnboarding(page);
  const hudVisible = await page.locator('#mobileHud').isVisible().catch(() => false);
  const barShown = (await page.locator('#touchBar.shown').count()) > 0;
  if (!hudVisible || !barShown) {
    // Tablets with isMobile=false reveal touch controls upon the first genuine touch pointerdown.
    await page.touchscreen.tap(Math.round(viewport.width * 0.5), Math.round(viewport.height * 0.5));
  }
  await expect(page.locator('body')).toHaveClass(/\bhnmo-modern-hud\b/, { timeout: 20_000 });
  await expect(page.locator('#mobileHud')).toBeVisible({ timeout: 20_000 });
  await openTopRow(page);
  await expect(page.locator('#touchBar.shown')).toBeVisible({ timeout: 20_000 });
  await expect(page.locator('#touchFight.shown')).toBeVisible({ timeout: 20_000 });
  await expect(page.locator('#touchRotate')).toBeHidden({ timeout: 10_000 });
}

/** Collects bounding rects for every currently visible independent HUD button/card. */
export async function collectIdleHudRects(page: Page): Promise<{
  rects: ScreenRect[];
  scrollWidth: number;
  innerWidth: number;
  innerHeight: number;
}> {
  return page.evaluate(() => {
    const selectors: [string, string][] = [
      ['#mobileHeroCard', 'heroCard'],
      ['#mobileAutoToggle', 'autoToggle'],
      ['#mobileMiniMapToggle', 'miniMapToggle'],
      ['#mobileQuestTracker', 'questTracker'],
      ['#mobileChatToggle', 'chatToggle'],
      ['#mobileSoundQuick', 'soundQuick'],
      ['#mobileThumbstick', 'thumbstick'],
      ['#mobileChatTicker', 'chatTicker'],
    ];
    const rects: ScreenRect[] = [];
    const pushIfVisible = (el: Element | null, name: string) => {
      if (!(el instanceof HTMLElement)) return;
      const cs = getComputedStyle(el);
      if (cs.display === 'none' || cs.visibility === 'hidden' || Number(cs.opacity) <= 0.05) return;
      const r = el.getBoundingClientRect();
      if (r.width <= 0 || r.height <= 0) return;
      rects.push({
        name,
        left: r.left,
        top: r.top,
        right: r.right,
        bottom: r.bottom,
        width: r.width,
        height: r.height,
      });
    };

    for (const [sel, label] of selectors) {
      pushIfVisible(document.querySelector(sel), label);
    }

    document.querySelectorAll('#touchBar.shown button').forEach((btn, idx) => {
      const key = (btn as HTMLElement).dataset.key ?? btn.className;
      pushIfVisible(btn, `touchBar[${idx}:${key}]`);
    });
    document.querySelectorAll('#touchFight.shown button').forEach((btn, idx) => {
      const label = btn.textContent?.trim() || btn.className || String(idx);
      pushIfVisible(btn, `touchFight[${idx}:${label}]`);
    });
    document.querySelectorAll('#mobileRightTools button').forEach((btn, idx) => {
      pushIfVisible(btn, `rightTools[${btn.id || idx}]`);
    });

    return {
      rects,
      scrollWidth: document.documentElement.scrollWidth,
      innerWidth: window.innerWidth,
      innerHeight: window.innerHeight,
    };
  });
}

/** Asserts idle HUD fits viewport bounds, keeps center play area clear, and has zero control overlaps. */
export async function assertIdleHudLayoutClean(
  page: Page,
  viewport: { width: number; height: number },
): Promise<void> {
  const snap = await collectIdleHudRects(page);
  expect(
    snap.scrollWidth,
    `viewport ${viewport.width}x${viewport.height} must not horizontally overflow`,
  ).toBeLessThanOrEqual(snap.innerWidth + 2);

  for (const r of snap.rects) {
    expect(
      isWithinViewport(r, viewport),
      `${r.name} rect ${JSON.stringify(r)} must remain inside ${viewport.width}x${viewport.height}`,
    ).toBe(true);
    expect(
      isInsideCenterPlayArea(r, viewport),
      `${r.name} must not block center 40% gameplay view`,
    ).toBe(false);
  }

  const overlaps = findOverlappingRects(snap.rects, 1);
  expect(overlaps, `idle HUD controls must not overlap: ${JSON.stringify(overlaps)}`).toEqual([]);
}

/** Checks whether a DOM or ShadowDOM control's center hit-test is unobstructed inside viewport, returning center coords or failure reason. */
export async function probeControlHitTest(
  page: Page,
  target: { hostSelector?: string; selector: string; index?: number; allowShadowSiblingIds?: readonly string[] },
): Promise<{ ok: boolean; x?: number; y?: number; hitId?: string; reason?: string }> {
  return page.evaluate(({ hostSel, sel, idx, allowIds }) => {
    const host = hostSel ? document.querySelector(hostSel) : null;
    const list = hostSel ? host?.shadowRoot?.querySelectorAll(sel) : document.querySelectorAll(sel);
    const el = list?.[idx] ?? null;
    if (!(el instanceof HTMLElement)) return { ok: false, reason: `missing ${sel}[${idx}]` };
    const cs = getComputedStyle(el);
    if (cs.display === 'none' || cs.visibility === 'hidden') {
      return { ok: false, reason: `hidden ${sel}[${idx}]` };
    }
    el.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    const r = el.getBoundingClientRect();
    if (r.width < 4 || r.height < 4) {
      return { ok: false, reason: `collapsed rect ${r.width}x${r.height}` };
    }
    if (r.left < -2 || r.top < -2 || r.right > window.innerWidth + 2 || r.bottom > window.innerHeight + 2) {
      return {
        ok: false,
        reason: `outside viewport [${Math.round(r.left)},${Math.round(r.top)}..${Math.round(r.right)},${Math.round(r.bottom)}] in ${window.innerWidth}x${window.innerHeight}`,
      };
    }
    const cx = Math.min(window.innerWidth - 1, Math.max(1, r.left + r.width / 2));
    const cy = Math.min(window.innerHeight - 1, Math.max(1, r.top + r.height / 2));
    const top = document.elementFromPoint(cx, cy);
    if (!top) return { ok: false, reason: 'document.elementFromPoint returned null' };

    if (host && host.shadowRoot) {
      if (top !== host && !host.contains(top)) {
        return {
          ok: false,
          reason: `occluded externally by ${top.tagName}#${top.id}.${top.className}`,
        };
      }
      const innerTop = host.shadowRoot.elementFromPoint(cx, cy);
      if (!innerTop || (innerTop !== el && !el.contains(innerTop))) {
        if (!innerTop
          || !allowIds.includes(innerTop.id)
          || !(innerTop.getAttribute('data-event-click')?.includes('close') ?? false)) {
          return {
            ok: false,
            reason: `occluded in shadowRoot by ${innerTop?.tagName}#${innerTop?.id}.${innerTop?.className}`,
          };
        }
        return { ok: true, x: cx, y: cy, hitId: innerTop.id };
      }
    } else if (top !== el && !el.contains(top)) {
      return {
        ok: false,
        reason: `occluded by ${top.tagName}#${top.id}.${top.className}`,
      };
    }
    return { ok: true, x: cx, y: cy };
  }, { hostSel: target.hostSelector ?? null, sel: target.selector, idx: target.index ?? 0, allowIds: target.allowShadowSiblingIds ?? [] });
}

/** Verifies a DOM or ShadowDOM control's center hit-test is unobstructed inside viewport, then taps it. */
export async function assertTargetUnoccludedAndTap(
  page: Page,
  target: { hostSelector?: string; selector: string; index?: number; label: string; timeoutMs?: number },
): Promise<{ x: number; y: number }> {
  const timeout = target.timeoutMs ?? 20_000;
  let pt: { x: number; y: number } | null = null;

  await expect(async () => {
    const probe = await probeControlHitTest(page, target);
    expect(probe.ok, `${target.label} touch hit-test: ${probe.reason ?? 'unknown'}`).toBe(true);
    pt = { x: probe.x!, y: probe.y! };
  }).toPass({ timeout });

  await page.touchscreen.tap(pt!.x, pt!.y);
  return pt!;
}

/** Inspects RmlUi shadow DOM for decoded sprite textures, loaded images, item canvases, and Zen text. */
export async function inspectRmlArtwork(page: Page, hostSelector: string): Promise<RmlArtworkAudit> {
  return page.evaluate((sel) => {
    const host = document.querySelector(sel);
    const root = host?.shadowRoot;
    if (!root) {
      return {
        hasShadowRoot: false,
        styledSpriteCount: 0,
        imgSpriteCount: 0,
        canvasCount: 0,
        nonBlankCanvasCount: 0,
        goldText: null,
      };
    }

    let styledSpriteCount = 0;
    for (const el of root.querySelectorAll('*')) {
      const cs = getComputedStyle(el);
      if (/(blob:|data:image)/i.test(cs.backgroundImage) || /(blob:|data:image)/i.test(cs.borderImageSource)) {
        styledSpriteCount += 1;
      }
    }

    let imgSpriteCount = 0;
    for (const img of root.querySelectorAll<HTMLImageElement>('img')) {
      if (/(blob:|data:image)/i.test(img.currentSrc || img.src) && img.complete && img.naturalWidth > 0) {
        imgSpriteCount += 1;
      }
    }

    let canvasCount = 0;
    let nonBlankCanvasCount = 0;
    for (const c of root.querySelectorAll<HTMLCanvasElement>('canvas')) {
      if (c.width > 0 && c.height > 0) {
        canvasCount += 1;
        try {
          const ctx = c.getContext('2d');
          if (ctx) {
            const data = ctx.getImageData(0, 0, c.width, c.height).data;
            let hasPixel = false;
            for (let i = 3; i < data.length; i += 4) {
              if (data[i] > 0) {
                hasPixel = true;
                break;
              }
            }
            if (hasPixel) nonBlankCanvasCount += 1;
          }
        } catch {
          // Ignore security/readback failures; dimensions still confirm active canvas element.
        }
      }
    }

    const goldEl = root.querySelector('#gold_text');
    return {
      hasShadowRoot: true,
      styledSpriteCount,
      imgSpriteCount,
      canvasCount,
      nonBlankCanvasCount,
      goldText: goldEl ? (goldEl.textContent ?? '').trim() : null,
    };
  }, hostSelector);
}

/** Verifies an open window stays inside viewport, suppresses HUD overlaps, blocks canvas bleed, and closes via touch tap. */
export async function verifyWindowLifecycleAndClose(
  page: Page,
  opts: {
    hostSelector?: string;
    panelSelector: string;
    closeSelectors: readonly { hostSelector?: string; selector: string }[];
    verifyArtwork?: boolean;
    checkCanvasBleed?: boolean;
    label: string;
  },
): Promise<void> {
  const rootLoc = opts.hostSelector
    ? page.locator(`${opts.hostSelector} ${opts.panelSelector}`)
    : page.locator(opts.panelSelector);
  await expect(rootLoc, `${opts.label} panel must become visible`).toBeVisible({ timeout: 45_000 });

  const geometry = await page.evaluate(({ hostSel, panelSel }) => {
    const host = hostSel ? document.querySelector(hostSel) : null;
    const panel = hostSel ? host?.shadowRoot?.querySelector(panelSel) : document.querySelector(panelSel);
    if (!(panel instanceof HTMLElement)) return null;
    const r = panel.getBoundingClientRect();
    const suppressionActive = document.body.getAttribute('data-panel-open') === 'true';
    const checkSuppressed = (sel: string) => {
      const el = document.querySelector(sel);
      if (!(el instanceof HTMLElement)) return true;
      const cs = getComputedStyle(el);
      return cs.visibility === 'hidden' || cs.display === 'none' || cs.pointerEvents === 'none';
    };
    return {
      rect: { name: panelSel, left: r.left, top: r.top, right: r.right, bottom: r.bottom, width: r.width, height: r.height },
      innerWidth: window.innerWidth,
      innerHeight: window.innerHeight,
      scrollWidth: document.documentElement.scrollWidth,
      suppressionActive,
      // mobileHud.ts & touchControls.ts keep #touchBar toggleable while suppressing #touchFight, #touchMore, and mobile HUD clusters.
      hudSuppressed: checkSuppressed('#touchFight') && checkSuppressed('#touchMore') && checkSuppressed('#mobileHud .mh-right-tools') && checkSuppressed('#mobileHud .mh-left-cluster'),
    };
  }, { hostSel: opts.hostSelector ?? null, panelSel: opts.panelSelector });

  expect(geometry, `${opts.label} geometry must be measurable`).not.toBeNull();
  expect(
    isWithinViewport(geometry!.rect, { width: geometry!.innerWidth, height: geometry!.innerHeight }, 4),
    `${opts.label} bounds ${JSON.stringify(geometry!.rect)} must fit inside ${geometry!.innerWidth}x${geometry!.innerHeight}`,
  ).toBe(true);
  expect(geometry!.scrollWidth, `${opts.label} must not overflow horizontally`).toBeLessThanOrEqual(geometry!.innerWidth + 4);
  if (geometry!.suppressionActive) {
    expect(geometry!.hudSuppressed, `${opts.label} with data-panel-open must suppress floating touch HUD`).toBe(true);
  }

  if (opts.verifyArtwork && opts.hostSelector) {
    await expect.poll(async () => {
      const art = await inspectRmlArtwork(page, opts.hostSelector!);
      return art.styledSpriteCount + art.imgSpriteCount;
    }, { timeout: 20_000, message: `${opts.label} must render authentic RmlUi sprite artwork` }).toBeGreaterThan(0);
  }

  if (opts.checkCanvasBleed) {
    const heroBefore = await page.evaluate(() => ({ ...(window as unknown as LiveGameWindow).__game.online.hero.cell }));
    // Tap the top non-interactive title strip (avoiding far-right #frame_corner_close and bottom action buttons).
    const safeTap = {
      x: Math.round(geometry!.rect.left + geometry!.rect.width * 0.4),
      y: Math.round(Math.max(4, Math.min(geometry!.innerHeight - 6, geometry!.rect.top + 8))),
    };
    await page.touchscreen.tap(safeTap.x, safeTap.y);
    await page.waitForTimeout(550);
    const heroAfter = await page.evaluate(() => ({ ...(window as unknown as LiveGameWindow).__game.online.hero.cell }));
    expect(heroAfter, `${opts.label} touch tap must not bleed through to ground walk`).toEqual(heroBefore);
  }

  const hasCornerClose = opts.closeSelectors.some((c) => c.selector === '#frame_corner_close');
  const visibleCloseOptions: { hostSelector?: string; selector: string }[] = [];
  for (const closeOption of opts.closeSelectors) {
    const closeLoc = closeOption.hostSelector
      ? page.locator(`${closeOption.hostSelector} ${closeOption.selector}`)
      : page.locator(closeOption.selector);
    if (await closeLoc.first().isVisible().catch(() => false)) {
      const candidate = closeOption.selector === '#btn_exit' && hasCornerClose
        ? { ...closeOption, allowShadowSiblingIds: ['frame_corner_close'] as const }
        : closeOption;
      const probe = await probeControlHitTest(page, candidate);
      expect(
        probe.ok,
        `${opts.label} visible close control ${closeOption.selector} must not be occluded: ${probe.reason ?? 'unknown'}`,
      ).toBe(true);
      if (probe.hitId !== 'frame_corner_close') {
        visibleCloseOptions.push(closeOption);
      }
    }
  }
  expect(visibleCloseOptions.length, `${opts.label} must expose at least one unoccluded close button`).toBeGreaterThan(0);

  await assertTargetUnoccludedAndTap(page, {
    hostSelector: visibleCloseOptions[0].hostSelector,
    selector: visibleCloseOptions[0].selector,
    label: `${opts.label} close (${visibleCloseOptions[0].selector})`,
  });
  await expect(rootLoc, `${opts.label} must close cleanly`).toBeHidden({ timeout: 25_000 });
}

/** Opens the mobile grouped Menu sheet and taps the requested group + entry cleanly via touch. */
export async function openMobileMenuAndTapItem(
  page: Page,
  opts: { group: string; itemKey?: string; itemText?: RegExp; label: string },
): Promise<void> {
  const menuBtnSelector = (await page.locator('#touchBar button.more:visible').count()) > 0
    ? '#touchBar button.more'
    : '#mobileMenuBtn';
  await assertTargetUnoccludedAndTap(page, { selector: menuBtnSelector, label: `${opts.label}: open menu` });
  await expect(page.locator('#mobileHudSheet')).toBeVisible({ timeout: 15_000 });
  await expect(page.locator('#mobileMenuGroups .mh-menu-group')).toHaveCount(7);

  await assertTargetUnoccludedAndTap(page, {
    selector: `#mobileMenuGroups .mh-menu-group[data-group="${opts.group}"]`,
    label: `${opts.label}: group ${opts.group}`,
  });

  if (opts.itemKey) {
    const sel = `#mobileMenuGroups .mh-menu-item[data-key="${opts.itemKey}"]`;
    await expect(page.locator(sel)).toBeVisible({ timeout: 10_000 });
    await assertTargetUnoccludedAndTap(page, { selector: sel, label: `${opts.label}: item ${opts.itemKey}` });
  } else if (opts.itemText) {
    const items = page.locator('#mobileMenuGroups .mh-menu-item');
    const count = await items.count();
    let matchedIndex = -1;
    for (let i = 0; i < count; i++) {
      const txt = (await items.nth(i).innerText().catch(() => '')) ?? '';
      if (opts.itemText.test(txt)) {
        matchedIndex = i;
        break;
      }
    }
    expect(matchedIndex, `${opts.label}: matching item ${opts.itemText} in group ${opts.group}`).toBeGreaterThanOrEqual(0);
    await items.nth(matchedIndex).scrollIntoViewIfNeeded();
    const box = await items.nth(matchedIndex).boundingBox();
    expect(box, `${opts.label}: item boundingBox`).not.toBeNull();
    await page.touchscreen.tap(box!.x + box!.width / 2, box!.y + box!.height / 2);
  }
}
