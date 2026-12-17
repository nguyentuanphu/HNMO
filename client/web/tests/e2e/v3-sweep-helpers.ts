import type { Page } from '@playwright/test';
import {
  sweepWindowCycle,
  walkAndWait,
  type GridCell,
  type WalkArrivalResult,
  type WalkProgressSnapshot,
  type WalkStartSnapshot,
  type WalkWaitOptions,
  type WindowStateSnapshot,
  type WindowSweepOptions,
  type WindowSweepResult,
  type WindowSweepStep,
} from '../../tools/v3-pixel-audit.mjs';

interface TourOnline {
  hero?: { cell?: GridCell; isWalking?: boolean };
  goal?: GridCell | null;
  changingMap?: boolean;
  walkTo?: (cell: GridCell) => boolean;
}

interface TourWindow {
  __game?: { online?: TourOnline };
}

/** Waits for `frames` animation frames so the canvas reflects the latest game/DOM state before capture. */
export async function settleFrames(page: Page, frames = 2): Promise<void> {
  await page.evaluate(
    (count) =>
      new Promise<void>((resolve) => {
        if (typeof requestAnimationFrame !== 'function') {
          setTimeout(resolve, 16 * count);
          return;
        }
        let remaining = count;
        const tick = (): void => {
          remaining -= 1;
          if (remaining <= 0) resolve();
          else requestAnimationFrame(tick);
        };
        requestAnimationFrame(tick);
      }),
    frames,
  );
}

/**
 * Starts `online.walkTo(target)` and waits until the hero arrives within `tolerance` cells,
 * failing loudly if `walkTo` returns `false`, stops short, or times out.
 */
export async function walkAndVerifyArrival(
  page: Page,
  target: GridCell,
  options: WalkWaitOptions = {},
): Promise<WalkArrivalResult> {
  const result = await walkAndWait(
    {
      startWalk: (cell) =>
        page.evaluate((dest): WalkStartSnapshot => {
          const online = (window as unknown as TourWindow).__game?.online;
          const heroCell = online?.hero?.cell;
          if (!online || !heroCell || typeof online.walkTo !== 'function') {
            return { hasOnline: false, cell: null, isWalking: false, hasGoal: false, walkStarted: null };
          }
          const cellSnapshot = { x: heroCell.x, y: heroCell.y };
          const walkStarted = Boolean(online.walkTo({ x: dest.x, y: dest.y }));
          return {
            hasOnline: true,
            cell: cellSnapshot,
            isWalking: Boolean(online.hero?.isWalking),
            hasGoal: Boolean(online.goal),
            walkStarted,
          };
        }, cell),
      readState: () =>
        page.evaluate((): WalkProgressSnapshot => {
          const online = (window as unknown as TourWindow).__game?.online;
          const heroCell = online?.hero?.cell;
          return {
            cell: heroCell ? { x: heroCell.x, y: heroCell.y } : null,
            isWalking: Boolean(online?.hero?.isWalking),
            hasGoal: Boolean(online?.goal),
            changingMap: Boolean(online?.changingMap),
          };
        }),
      sleep: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
    },
    target,
    options,
  );

  await settleFrames(page, 2);
  return result;
}

/** Inspects whether `.rml-<doc>` exists in DOM and has a visible non-zero rendered surface (piercing Shadow DOM). */
export async function inspectWindowState(page: Page, doc: string): Promise<WindowStateSnapshot> {
  return page.evaluate((docName): WindowStateSnapshot => {
    const hosts = [...document.querySelectorAll<HTMLElement>(`.rml-${docName}`)];
    if (hosts.length === 0) {
      return { doc: docName, exists: false, visible: false, reason: 'not in DOM' };
    }

    const reasons: string[] = [];
    for (const host of hosts) {
      const hostStyle = getComputedStyle(host);
      if (
        host.hidden
        || hostStyle.display === 'none'
        || hostStyle.visibility === 'hidden'
        || Number(hostStyle.opacity) === 0
      ) {
        reasons.push(
          `host hidden (display=${hostStyle.display}, visibility=${hostStyle.visibility}, opacity=${hostStyle.opacity})`,
        );
        continue;
      }

      const root: ParentNode = host.shadowRoot ?? host;
      if (docName === 'mini_map') {
        const img = root.querySelector<HTMLImageElement>('img.map');
        if (img && img.getAttribute('src') && (!img.complete || img.naturalWidth === 0)) {
          reasons.push('mini_map image not loaded');
          continue;
        }
        const surfaces = [...root.querySelectorAll<HTMLElement>('.clip, .screen, #panel')];
        const visibleSurface = surfaces.find((el) => {
          const s = getComputedStyle(el);
          const r = el.getBoundingClientRect();
          return (
            !el.hidden
            && s.display !== 'none'
            && s.visibility !== 'hidden'
            && Number(s.opacity) > 0
            && r.width > 0
            && r.height > 0
          );
        });
        if (!visibleSurface) {
          reasons.push('mini_map has no visible surface');
          continue;
        }
        const rect = visibleSurface.getBoundingClientRect();
        return {
          doc: docName,
          exists: true,
          visible: true,
          reason: 'visible',
          rect: { width: Math.round(rect.width), height: Math.round(rect.height) },
        };
      }

      const panel = root.querySelector<HTMLElement>('#panel');
      if (!panel) {
        reasons.push('missing #panel');
        continue;
      }
      const ps = getComputedStyle(panel);
      const pr = panel.getBoundingClientRect();
      if (
        panel.hidden
        || ps.display === 'none'
        || ps.visibility === 'hidden'
        || Number(ps.opacity) === 0
        || pr.width <= 0
        || pr.height <= 0
      ) {
        reasons.push(
          `#panel not visible (${Math.round(pr.width)}x${Math.round(pr.height)}, display=${ps.display}, visibility=${ps.visibility}, opacity=${ps.opacity})`,
        );
        continue;
      }
      return {
        doc: docName,
        exists: true,
        visible: true,
        reason: 'visible',
        rect: { width: Math.round(pr.width), height: Math.round(pr.height) },
      };
    }

    return {
      doc: docName,
      exists: true,
      visible: false,
      reason: reasons.join('; ') || 'not visible',
    };
  }, doc);
}

/**
 * Opens a sweep window via keyboard hotkey, verifies it became visible before running `onVisible`,
 * and verifies it closed before returning for the next window step.
 */
export async function sweepWindowStep(
  page: Page,
  step: WindowSweepStep,
  onVisible: (step: WindowSweepStep) => Promise<void>,
  options: WindowSweepOptions = {},
): Promise<WindowSweepResult> {
  return sweepWindowCycle(
    {
      inspectWindow: (doc) => inspectWindowState(page, doc),
      inspectAnyOpen: async (docs) => {
        for (const doc of docs) {
          const state = await inspectWindowState(page, doc);
          if (state.visible) return state;
        }
        return null;
      },
      pressKey: (key) => page.keyboard.press(key),
      afterOpen: () => settleFrames(page, 2),
      sleep: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
    },
    step,
    onVisible,
    options,
  );
}
