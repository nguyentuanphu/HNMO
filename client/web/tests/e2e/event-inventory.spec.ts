import { test, expect } from '@playwright/test';
import { mkdir } from 'node:fs/promises';

test.describe('Event Inventory web panel (S6.3, S9, Classic, 667x375)', () => {
  test('renders game look per season, handles deposit/withdraw, EN/VI, and fits 667x375 phone', async ({ page }) => {
    const outDir = test.info().outputPath('event-inventory');
    await mkdir(outDir, { recursive: true });
    await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
    await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));

    for (const season of ['s6', 's9', 'classic'] as const) {
      await page.setViewportSize({ width: 667, height: 375 });
      await page.goto(`/index.html?season=${season}`);
      const res = await page.evaluate(async (targetSeason) => {
        const i18nPath = '/js/i18n.js';
        const dataRootPath = '/js/dataRoot.js';
        const eiPath = '/js/ui/eventInventory.js';
        const protoPath = '/js/ui/eventInventoryProtocol.js';
        const i18n = await import(i18nPath);
        const { setSeason } = await import(dataRootPath);
        const { EventInventoryPanel } = await import(eiPath);
        const { encodeEventInventoryPacket } = await import(protoPath);
        void encodeEventInventoryPacket;
        setSeason(targetSeason);

        await i18n.setLanguage('en');
        const sent: number[][] = [];
        let picked: { storage: number; slot: number } | null = { storage: 0, slot: 14 };
        const panel = new EventInventoryPanel({
          send: (pkt: Uint8Array) => sent.push([...pkt]),
          getPickedItem: () => picked,
          clearPickedItem: () => { picked = null; },
          inventoryStorageId: 0,
        });

        const makeStatePacket = (payload: unknown) => {
          const json = new TextEncoder().encode(JSON.stringify(payload));
          const buf = new Uint8Array(5 + json.length);
          buf[0] = 0xc2;
          buf[1] = (buf.length >> 8) & 0xff;
          buf[2] = buf.length & 0xff;
          buf[3] = 0xf5;
          buf[4] = 0x81;
          buf.set(json, 5);
          return buf;
        };

        // Disabled & empty -> not available.
        panel.handlePacket(makeStatePacket({ enabled: false, capacity: 32, entries: [] }));
        const availWhenOffEmpty = panel.isAvailable();

        // Disabled with leftover items -> still available to withdraw.
        panel.handlePacket(makeStatePacket({
          enabled: false,
          capacity: 32,
          entries: [{ entryId: 'e1', slot: 0, group: 14, number: 13, itemName: 'Jewel of Bless', level: 0, durability: 1, source: 'Event' }],
        }));
        const availWhenOffWithItems = panel.isAvailable();

        // Enabled -> show, deposit slot 14 into slot 2, switch VI, withdraw e1.
        panel.handlePacket(makeStatePacket({
          enabled: true,
          capacity: 32,
          entries: [{ entryId: 'e1', slot: 0, group: 14, number: 13, itemName: 'Jewel of Bless', level: 0, durability: 1, source: 'Event' }],
        }));
        panel.show();

        const emptySlot2 = document.querySelector('.hnmo-ei-slot[data-ei-slot="2"]') as HTMLElement | null;
        emptySlot2?.click();
        // Server answers deposit before the next request (double-send guard holds until an answer arrives).
        panel.handlePacket(makeStatePacket({
          enabled: true,
          capacity: 32,
          entries: [{ entryId: 'e1', slot: 0, group: 14, number: 13, itemName: 'Jewel of Bless', level: 0, durability: 1, source: 'Event' }],
        }));
        const occSlot0 = document.querySelector('.hnmo-ei-slot[data-ei-slot="0"]') as HTMLElement | null;
        occSlot0?.click();
        occSlot0?.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
        panel.handlePacket(makeStatePacket({
          enabled: true,
          capacity: 32,
          entries: [{ entryId: 'e1', slot: 0, group: 14, number: 13, itemName: 'Jewel of Bless', level: 0, durability: 1, source: 'Event' }],
        }));
        const withdrawBtn = document.querySelector('.hnmo-ei-detail button') as HTMLElement | null;
        withdrawBtn?.click();
        // While awaiting F5 81, Row 29's in-flight guard blocks duplicate deposit/withdraw sends (list + deposit = 2).
        const sentWhilePending = sent.length;
        panel.handlePacket(makeStatePacket({
          enabled: true,
          capacity: 32,
          entries: [{ entryId: 'e1', slot: 0, group: 14, number: 13, itemName: 'Jewel of Bless', level: 0, durability: 1, source: 'Event' }],
        }));
        withdrawBtn?.click();

        await i18n.setLanguage('vi');
        const root = document.querySelector('.hnmo-ei-panel') as HTMLElement | null;
        const rect = root?.getBoundingClientRect();
        const titleVi = document.querySelector('.hnmo-ei-title')?.textContent ?? '';
        const look = root?.dataset.seasonLook ?? '';

        return {
          availWhenOffEmpty,
          availWhenOffWithItems,
          availWhenOn: panel.isAvailable(),
          sentWhilePending,
          sentCount: sent.length,
          titleVi,
          look,
          fitsWidth: !!rect && rect.right <= window.innerWidth + 1 && rect.left >= -1,
          fitsHeight: !!rect && rect.bottom <= window.innerHeight + 1 && rect.top >= -1,
        };
      }, season);

      expect(res.availWhenOffEmpty, `${season} off+empty`).toBe(false);
      expect(res.availWhenOffWithItems, `${season} off+items`).toBe(true);
      expect(res.availWhenOn, `${season} on`).toBe(true);
      expect(res.look).toBe(season);
      expect(res.titleVi).toContain('Túi đồ sự kiện');
      expect(res.sentWhilePending, `${season} blocks duplicate sends while awaiting F5 81`).toBe(2);
      expect(res.sentCount).toBeGreaterThanOrEqual(3);
      expect(res.fitsWidth, `${season} 667x375 width`).toBe(true);
      expect(res.fitsHeight, `${season} 667x375 height`).toBe(true);
      await page.screenshot({ path: `${outDir}/event-inventory-${season}-667x375.png` });
    }
  });
});
