// HNMO Mount Chain e2e tests: public website #mounts table and in-game Shift+U modal (F5 43).
import { test, expect } from '@playwright/test';

type Win = Window & {
  __mc: { handle(bytes: Uint8Array): boolean; open(): void; isOpen(): boolean };
};

const samplePayload = {
  v: 1,
  enabled: true,
  goldenDropChancePercent: 100,
  shardsPerGoldenBoss: 2,
  shards: 14,
  activeTierId: 'horn-uniria',
  totalCollectors: 7,
  tiers: [
    {
      id: 'horn-uniria',
      nameEn: 'Horn of Uniria',
      nameVi: 'Kỳ Lân (Uniria)',
      shardsRequired: 3,
      previousTierId: '',
      previousMountsRequired: 0,
      zenCost: 500_000,
      shardsOnSalvage: 2,
      pveDefenseBonus: 5,
      bonusExpPercent: 2,
      bonusZenPercent: 5,
      collectorsCount: 7,
      unlocked: true,
      unlockedAt: Date.now() - 3600_000,
      bagDuplicates: 1,
      canCraft: true,
    },
    {
      id: 'golden-wolf',
      nameEn: 'Golden Fenrir',
      nameVi: 'Sói Hoàng Kim',
      shardsRequired: 20,
      previousTierId: 'fenrir-wolf',
      previousMountsRequired: 2,
      zenCost: 6_000_000,
      shardsOnSalvage: 12,
      pveDefenseBonus: 30,
      bonusExpPercent: 8,
      bonusZenPercent: 20,
      collectorsCount: 1,
      unlocked: false,
      unlockedAt: null,
      bagDuplicates: 0,
      canCraft: false,
    },
  ],
};

test('public website #mounts renders mount chain tiers and collectors cleanly', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.route('**/website/mounts', (route) => route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify(samplePayload),
  }));

  await page.goto('/home.html#mounts');
  await expect(page.locator('#mounts-table')).toContainText('Horn of Uniria');
  await expect(page.locator('#mounts-table')).toContainText('Golden Fenrir');
  expect(errors).toEqual([]);
});

test('in-game Shift+U Mount Chain window renders F5 43 collection and shards cleanly', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.goto('/index.html');

  await page.evaluate(async (json) => {
    const { MountChainWindow } = await import('/js/ui/mountChainWindow.js' as string) as {
      MountChainWindow: new (send: (n: string, f: Record<string, unknown>) => void) => Win['__mc'];
    };
    const { write } = await import('/js/net/packets.js' as string) as { write(g: string, n: string, v: Record<string, unknown>): Uint8Array };
    const w = window as unknown as Win;
    w.__mc = new MountChainWindow(() => undefined);
    w.__mc.open();
    w.__mc.handle(write('ServerToClient', 'HnmoMountChainState', { Json: json }));
  }, JSON.stringify(samplePayload));

  await expect(page.locator('#hnmo-mount-chain-panel')).toBeVisible();
  await expect(page.locator('#hnmo-mount-chain-panel')).toContainText('Horn of Uniria');
  await expect(page.locator('#hnmo-mount-chain-panel')).toContainText('ACTIVE');
  expect(errors).toEqual([]);
});

const TEXT = {
  en: {
    bonus: '+5 PvE Def · +2% EXP · +5% Zen drops',
    tooltip: 'The collection effect raises PvE defence, EXP and Zen drops while active. It works separately from the mount you wear. It does not apply in the Arena.',
    help: 'Earn shards from Golden Bosses or by salvaging eligible spare mounts. Use shards, Zen and the right-tier mount from your bag to forge. A new tier activates itself. Choose Activate to switch to a tier you already unlocked.',
  },
  vi: {
    bonus: '+5 thủ PvE · +2% EXP · +5% Zen rơi',
    tooltip: 'Hiệu ứng bộ sưu tập tăng thủ PvE, EXP và Zen rơi khi kích hoạt. Hoạt động riêng với thú đang trang bị. Không áp dụng trong Đấu trường.',
    help: 'Kiếm mảnh từ Boss Hoàng Kim hoặc tách thú dư đủ điều kiện. Dùng mảnh, Zen và thú đúng bậc trong túi để chế tạo. Bậc mới tự kích hoạt. Chọn Kích hoạt để đổi sang bậc đã mở.',
  },
} as const;

for (const lang of ['en', 'vi'] as const) {
  test(`Mount Chain labels (${lang}): modal shows PvE wording, tooltip and help; the previous tier name comes from the payload`, async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (e) => errors.push(e.message));
    await page.addInitScript((l) => { try { localStorage.setItem('hnmo.language', l); } catch { /* ignore */ } }, lang);
    await page.goto('/index.html');
    const withPrev = JSON.parse(JSON.stringify(samplePayload)) as typeof samplePayload;
    withPrev.tiers.unshift({ ...withPrev.tiers[0], id: 'fenrir-wolf', nameEn: 'Horn of Fenrir', nameVi: 'Sói Tinh (Fenrir)', unlocked: false, canCraft: false, bagDuplicates: 0 });

    await page.evaluate(async (json) => {
      const { MountChainWindow } = await import('/js/ui/mountChainWindow.js' as string) as {
        MountChainWindow: new (send: (n: string, f: Record<string, unknown>) => void) => Win['__mc'];
      };
      const { write } = await import('/js/net/packets.js' as string) as { write(g: string, n: string, v: Record<string, unknown>): Uint8Array };
      const w = window as unknown as Win;
      w.__mc = new MountChainWindow(() => undefined);
      w.__mc.open();
      w.__mc.handle(write('ServerToClient', 'HnmoMountChainState', { Json: json }));
    }, JSON.stringify(withPrev));

    const panel = page.locator('#hnmo-mount-chain-panel');
    await expect(panel).toContainText(TEXT[lang].bonus);
    await expect(panel).toContainText(TEXT[lang].help);
    await expect(panel.locator(`[title="${TEXT[lang].tooltip}"]`).first()).toBeAttached();
    await expect(panel).toContainText(lang === 'vi' ? 'Sói Tinh (Fenrir)' : 'Horn of Fenrir');
    expect(errors).toEqual([]);
  });

  test(`Mount Chain labels (${lang}): website table and account widget use the same wording`, async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (e) => errors.push(e.message));
    await page.addInitScript((l) => { try { localStorage.setItem('hnmo.language', l); localStorage.setItem('website-language', l); } catch { /* ignore */ } }, lang);
    await page.route('**/website/mounts**', (route) => route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify(samplePayload),
    }));

    await page.goto('/home.html#mounts');
    await expect(page.locator('#mounts-table')).toContainText(TEXT[lang].bonus);
    await expect(page.locator('#mounts-note')).toContainText(TEXT[lang].tooltip);

    await page.goto('/index.html');
    const widgetText = await page.evaluate(async (l) => {
      const { renderMountCollectionWidget } = await import('/js/ui/mountWidget.js' as string) as {
        renderMountCollectionWidget(el: HTMLElement, login: string | null, lang: 'en' | 'vi'): Promise<void>;
      };
      const el = document.createElement('div');
      document.body.appendChild(el);
      await renderMountCollectionWidget(el, null, l);
      return el.textContent ?? '';
    }, lang);
    expect(widgetText).toContain(TEXT[lang].bonus);
    expect(errors).toEqual([]);
  });
}
