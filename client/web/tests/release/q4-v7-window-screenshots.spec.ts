import { test } from '@playwright/test';
import {
  Q4_EXPECTED_COMBINATIONS,
  Q4_V7_DOCS,
  validateQ4DocumentResult,
  validateQ4Matrix,
  type Q4DocumentResult,
} from '../releaseCheckValidators.mjs';

const VIEWPORTS = [
  { name: '1280x720', width: 1280, height: 720 },
  { name: '1920x1080', width: 1920, height: 1080 },
] as const;

test('Q4: fail-closed V7 HNMO window layout, geometry, locale, bindings, and theme across all 116 combinations', async ({ page }) => {
  test.setTimeout(10 * 60_000);
  await page.goto('/index.html');

  let checked = 0;
  for (const vp of VIEWPORTS) {
    await page.setViewportSize({ width: vp.width, height: vp.height });
    for (const lang of ['en', 'vi'] as const) {
      await page.evaluate(async (l) => {
        localStorage.setItem('hnmo.language', l);
        try {
          const i18n = await import('/js/i18n.js' as string) as { setLanguage?: (x: string) => Promise<void> };
          await i18n.setLanguage?.(l);
        } catch {
          // Checked below via currentLanguage / DOM.
        }
      }, lang);

      for (const entry of Q4_V7_DOCS) {
        const result = await page.evaluate(async ({ docName, extraModel, vpWidth, vpHeight, expectedLang }): Promise<Q4DocumentResult> => {
          try {
            const { openDocument } = await import('/js/ui/rml.js' as string) as {
              openDocument(doc: string, model: Record<string, unknown>, opts: { parent: HTMLElement }): Promise<{ host: HTMLElement; root: HTMLElement; update(): void; close(): void }>;
            };
            const { currentLanguage } = await import('/js/i18n.js' as string) as { currentLanguage(): string };
            const doc = await openDocument(docName, { loading: false, is_empty: false, visible: true, ...(extraModel ?? {}) }, { parent: document.body });
            Object.assign(doc.host.style, { position: 'fixed', left: '0px', top: '0px', width: `${vpWidth}px`, height: `${vpHeight}px` });
            doc.update();
            const shadow = doc.host.shadowRoot;
            const panel = (shadow?.querySelector('#panel, .uap-hud') ?? shadow?.firstElementChild) as HTMLElement | null;
            const rect = panel?.getBoundingClientRect();
            const text = shadow?.textContent ?? '';
            const unresolved = text.match(/\{\{[^}]+\}\}/g) ?? [];

            const clipped: string[] = [];
            const overlaps: string[] = [];
            const boxes: { label: string; rect: DOMRect }[] = [];
            if (shadow) {
              for (const el of shadow.querySelectorAll<HTMLElement>('button, .tab, .mh-tab-label, .hnmo-tab-label, .title, h1, h2, h3')) {
                const style = getComputedStyle(el);
                if (style.display === 'none' || style.visibility === 'hidden') continue;
                if (el.clientWidth > 0 && el.scrollWidth > el.clientWidth + 2) {
                  clipped.push((el.id || el.textContent || el.className).trim().slice(0, 40));
                }
                const r = el.getBoundingClientRect();
                if (r.width > 0 && r.height > 0 && (el.tagName === 'BUTTON' || el.classList.contains('tab'))) {
                  boxes.push({ label: (el.id || el.textContent || el.className).trim().slice(0, 24), rect: r });
                }
              }
              for (let i = 0; i < boxes.length; i += 1) {
                for (let j = i + 1; j < boxes.length; j += 1) {
                  const a = boxes[i].rect;
                  const b = boxes[j].rect;
                  const interX = Math.min(a.right, b.right) - Math.max(a.left, b.left);
                  const interY = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
                  if (interX > 2 && interY > 2) {
                    overlaps.push(`${boxes[i].label}<->${boxes[j].label}`);
                  }
                }
              }
            }

            const styleCount = shadow?.querySelectorAll('style').length ?? 0;
            const themeApplied = Boolean(panel && styleCount > 0 && getComputedStyle(panel).display !== 'none');
            const localeApplied = currentLanguage() === expectedLang;
            const inViewport = Boolean(
              rect && rect.width > 0 && rect.height > 0
              && rect.left >= -2 && rect.top >= -2
              && rect.right <= vpWidth + 2 && rect.bottom <= vpHeight + 2,
            );

            doc.close();
            document.querySelectorAll('.rml-document').forEach((el) => el.remove());
            return { ok: true, inViewport, localeApplied, themeApplied, unresolved, clipped, overlaps };
          } catch (err) {
            return {
              ok: false,
              error: err instanceof Error ? err.message : String(err),
              inViewport: false,
              localeApplied: false,
              themeApplied: false,
              unresolved: [],
              clipped: [],
              overlaps: [],
            };
          }
        }, { docName: entry.doc, extraModel: entry.model, vpWidth: vp.width, vpHeight: vp.height, expectedLang: lang });

        const label = `${entry.suffix ? `${entry.doc}:${entry.suffix}` : entry.doc} (${lang} ${vp.name})`;
        validateQ4DocumentResult(result, label);
        checked += 1;
      }
    }
  }

  validateQ4Matrix(checked, Q4_EXPECTED_COMBINATIONS);
});
