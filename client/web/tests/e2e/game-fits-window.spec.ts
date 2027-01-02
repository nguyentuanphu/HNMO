import { test, expect } from '@playwright/test';

const SIZES = [
  { width: 1920, height: 1080 },
  { width: 1366, height: 768 },
  { width: 1280, height: 720 },
  { width: 1024, height: 640 },
  { width: 1241, height: 698 }, // 1366x768 at ~110% browser zoom
  { width: 1092, height: 614 }, // 1366x768 at ~125% browser zoom
  { width: 667, height: 375 },
] as const;

test.describe('N128: game page never scrolls past the window', () => {
  test('html/body lock overflow on game page while #login stays scrollable; bag & char stay inside bounds', async ({ page }) => {
    await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
    await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));

    for (const season of ['s6', 's9', 'classic'] as const) {
      for (const size of SIZES) {
        await page.setViewportSize(size);
        await page.goto(`/index.html?season=${season}`);

        const res = await page.evaluate(async (targetSeason) => {
          const de = document.documentElement;
          const htmlStyle = getComputedStyle(de);
          const bodyStyle = getComputedStyle(document.body);
          const login = document.getElementById('login');
          const loginOverflowY = login ? getComputedStyle(login).overflowY : null;

          if (login) login.hidden = true;
          document.body.classList.add('ready', 'in-world');

          const { setSeason } = await import('/js/dataRoot.js' as string);
          setSeason(targetSeason);
          const { openDocument, prepareDocument } = await import('/js/ui/rml.js' as string);
          const { fittedPanelScale } = await import('/js/ui/nativeText.js' as string);
          const scale = fittedPanelScale(190, 429);

          await prepareDocument('my_inventory');
          const bag = await openDocument('my_inventory', {
            title: 'Inventory', has_title: true, zen: '1,000,000',
            bag_cols: 8, bag_rows: 8, slots: [], equipped: [],
            expanded: false, personal_shop: false,
            bag_click: () => {}, equip_click: () => {}, close_click: () => {},
          }, { parent: document.body, scale });

          await prepareDocument('character_info');
          const ch = await openDocument('character_info', {
            title: 'Character', has_title: true, name: 'TestHero',
            level_text: 'Level: 400', class_name: 'Blade Master',
            strength: 1000, dexterity: 1000, vitality: 1000, energy: 1000, leadership: 0,
          }, { parent: document.body, scale });

          await new Promise((r) => setTimeout(r, 100));

          // Simulate a right-docked bag and a dragged character window, and try scrolling the page.
          const bagHost = document.querySelector('.rml-my_inventory') as HTMLElement | null;
          const bagPanel = bagHost?.shadowRoot?.querySelector('#panel') as HTMLElement | null;
          const rightLeft = Math.max(0, Math.round(de.clientWidth - Math.round(190 * scale)));
          if (bagPanel) {
            bagPanel.style.left = `${rightLeft}px`;
            bagPanel.style.top = '0px';
          }
          const charHost = document.querySelector('.rml-character_info') as HTMLElement | null;
          const charPanel = charHost?.shadowRoot?.querySelector('#panel') as HTMLElement | null;
          if (charPanel) {
            charPanel.style.left = '120px';
            charPanel.style.top = '60px';
          }
          const beforeBagRect = bagPanel?.getBoundingClientRect();
          const beforeCharRect = charPanel?.getBoundingClientRect();
          window.scrollTo(500, 500);
          const afterBagRect = bagPanel?.getBoundingClientRect();
          const afterCharRect = charPanel?.getBoundingClientRect();

          const metrics = {
            htmlOverflowX: htmlStyle.overflowX,
            htmlOverflowY: htmlStyle.overflowY,
            bodyOverflowX: bodyStyle.overflowX,
            bodyOverflowY: bodyStyle.overflowY,
            bodyOverscroll: bodyStyle.overscrollBehavior,
            loginOverflowY,
            clientW: de.clientWidth,
            clientH: de.clientHeight,
            htmlScrollW: de.scrollWidth,
            htmlScrollH: de.scrollHeight,
            bodyScrollW: document.body.scrollWidth,
            bodyScrollH: document.body.scrollHeight,
            scrollX: window.scrollX,
            scrollY: window.scrollY,
            bagStayed: !!beforeBagRect && !!afterBagRect && beforeBagRect.left === afterBagRect.left && beforeBagRect.top === afterBagRect.top,
            charStayed: !!beforeCharRect && !!afterCharRect && beforeCharRect.left === afterCharRect.left && beforeCharRect.top === afterCharRect.top,
          };

          bag?.close?.();
          ch?.close?.();
          return metrics;
        }, season);

        expect(res.htmlOverflowX, `${season} ${size.width}x${size.height} html overflow-x`).toBe('hidden');
        expect(res.htmlOverflowY, `${season} ${size.width}x${size.height} html overflow-y`).toBe('hidden');
        expect(res.bodyOverflowX, `${season} ${size.width}x${size.height} body overflow-x`).toBe('hidden');
        expect(res.bodyOverflowY, `${season} ${size.width}x${size.height} body overflow-y`).toBe('hidden');
        expect(res.bodyOverscroll, `${season} ${size.width}x${size.height} body overscroll-behavior`).toBe('none');
        expect(res.loginOverflowY, `${season} ${size.width}x${size.height} #login overflow-y`).toBe('auto');
        expect(res.htmlScrollW, `${season} ${size.width}x${size.height} html scrollWidth`).toBeLessThanOrEqual(res.clientW);
        expect(res.htmlScrollH, `${season} ${size.width}x${size.height} html scrollHeight`).toBeLessThanOrEqual(res.clientH);
        expect(res.bodyScrollW, `${season} ${size.width}x${size.height} body scrollWidth`).toBeLessThanOrEqual(res.clientW);
        expect(res.bodyScrollH, `${season} ${size.width}x${size.height} body scrollHeight`).toBeLessThanOrEqual(res.clientH);
        expect(res.scrollX, `${season} ${size.width}x${size.height} scrollX`).toBe(0);
        expect(res.scrollY, `${season} ${size.width}x${size.height} scrollY`).toBe(0);
        expect(res.bagStayed, `${season} ${size.width}x${size.height} right-docked bag stayed`).toBe(true);
        expect(res.charStayed, `${season} ${size.width}x${size.height} dragged char window stayed`).toBe(true);
      }
    }
  });
});
