import assert from 'node:assert/strict';
import test from 'node:test';
import {
  formatRichMarketCard,
  formatVaultPager,
} from '../public/js/ui/vaultMarketRichFormatter.js';

test('clamps Vault pages and formats ActivePage badges and VIP lock hints in EN and VI', () => {
  const en = formatVaultPager({ activePage: 99, totalPages: 4, unlockedPages: 2 }, 'en');
  assert.equal(en.activePage, 4);
  assert.equal(en.activeBadge, 'ActivePage: 4/4');
  assert.equal(en.tabs.length, 4);
  assert.equal(en.tabs[1].isLocked, false);
  assert.equal(en.tabs[2].isLocked, true);
  assert.equal(en.tabs[2].badgeText, 'Page 3 (VIP)');
  assert.ok(en.tabs[2].lockHint?.includes('VIP'));

  const vi = formatVaultPager({ activePage: -3, totalPages: 3, unlockedPages: 1 }, 'vi');
  assert.equal(vi.activePage, 1);
  assert.equal(vi.activeBadge, 'Đang xem: Trang 1/3');
  assert.equal(vi.tabs[1].badgeText, 'Trang 2 (VIP)');
  assert.ok(vi.tabs[1].lockHint?.includes('VIP'));
});

test('formats rich Market listing cards with Ancient, Excellent, Skill/Luck, Pentagram, Pet EXP, and fees', () => {
  const en = formatRichMarketCard(
    {
      itemName: 'Dark Spirit',
      level: 13,
      price: 1000,
      currency: 'WCoinC',
      feePercent: 5,
      ancientSetName: 'Hyon',
      hasSkill: true,
      hasLuck: true,
      excellentOptions: ['Damage +2%', 'Attack Speed +7'],
      pentagramElement: 'Fire',
      errtelCount: 3,
      petExp: 4500,
      petMaxExp: 10000,
    },
    'en',
  );

  assert.equal(en.title, 'Dark Spirit +13');
  assert.deepEqual(en.badges, ['Ancient: Hyon', 'Skill', 'Luck', 'Fire · 3 Errtel']);
  assert.deepEqual(en.details, ['Damage +2%', 'Attack Speed +7', 'Pet EXP: 4,500/10,000']);
  assert.equal(en.priceText, '1,000 W Coin (C)');
  assert.equal(en.feeSummaryText, 'Fee 5% (50 W Coin (C)) · Seller receives 950 W Coin (C)');

  const vi = formatRichMarketCard(
    {
      itemName: 'Bone Blade',
      price: 2000,
      currency: 'Zen',
      feePercent: 10,
      ancientSetName: 'Vicious',
      hasLuck: true,
    },
    'vi',
  );
  assert.equal(vi.badges[0], 'Cổ Đại: Vicious');
  assert.equal(vi.badges[1], 'May mắn');
  assert.ok(vi.feeSummaryText.includes('Phí 10% (200 Zen)'));
  assert.ok(vi.feeSummaryText.includes('1,800 Zen'));
});
