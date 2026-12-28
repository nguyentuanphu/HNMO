import { test, expect, type Page } from '@playwright/test';

const PHONE = { width: 390, height: 844 };

function makeAuction(id: number, overrides: Record<string, unknown> = {}) {
  return {
    id,
    item: {
      group: 14,
      number: 13,
      level: 15,
      nameEn: `Blessed Archangel Absolute Scepter of Destruction #${id}`,
      nameVi: `Quyền Trượng Hủy Diệt Đại Thiên Sứ Tuyệt Đối #${id}`,
      skill: true,
      luck: true,
      optionLevel: 7,
      excellentCount: 4,
      ancient: true,
      socketCount: 5,
      icon: '',
    },
    startPrice: 100000,
    currentBid: 2500000,
    bidCount: 12,
    currency: 'Zen',
    endsAt: Date.parse('2026-12-28T15:00:00Z'),
    seller: `Seller_${id}`,
    ...overrides,
  };
}

async function openAuctionsOnPhone(page: Page, payload: unknown) {
  await page.setViewportSize(PHONE);
  page.on('pageerror', (err) => { console.error('PAGEERROR:', err); });
  await page.route('**/website/*', (route) => {
    const url = route.request().url();
    if (url.includes('/website/auction')) {
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(payload) });
    }
    if (url.includes('/website/settings')) {
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ seasons: [{ key: 's9', label: 'Season 9' }] }) });
    }
    return route.fulfill({ status: 200, contentType: 'application/json', body: '{}' });
  });
  await page.goto('/home.html#auctions');
  await page.waitForFunction(() => document.querySelectorAll('#auction-list > *').length > 0, { timeout: 10000 });
}

async function checkPhoneLayout(page: Page) {
  return page.evaluate(() => {
    const docOverflow = document.documentElement.scrollWidth > window.innerWidth + 1;
    const cards = [...document.querySelectorAll<HTMLElement>('#auction-list .auction-card')];
    const cardFaults: string[] = [];
    for (let i = 0; i < cards.length; i++) {
      const r = cards[i]!.getBoundingClientRect();
      if (r.left < -1 || r.right > window.innerWidth + 1) {
        cardFaults.push(`card[${i}] outside: left=${r.left.toFixed(1)} right=${r.right.toFixed(1)} vw=${window.innerWidth}`);
      }
      if (cards[i]!.scrollWidth > cards[i]!.clientWidth + 1) {
        cardFaults.push(`card[${i}] scrollWidth=${cards[i]!.scrollWidth} > clientWidth=${cards[i]!.clientWidth}`);
      }
    }
    return {
      docOverflow,
      scrollWidth: document.documentElement.scrollWidth,
      innerWidth: window.innerWidth,
      cardCount: cards.length,
      notice: document.querySelector('#auction-list')?.textContent?.trim() ?? '',
      cardFaults,
    };
  });
}

test('auction page on phone: no auctions', async ({ page }) => {
  await openAuctionsOnPhone(page, { shown: true, enabled: true, showSeller: true, auctions: [] });
  const res = await checkPhoneLayout(page);
  expect(res.docOverflow).toBe(false);
  expect(res.cardCount).toBe(0);
  expect(res.notice).toMatch(/No active auctions|Chưa có/i);
});

test('auction page on phone: long unbroken item and seller names', async ({ page }) => {
  await openAuctionsOnPhone(page, {
    shown: true,
    enabled: true,
    showSeller: true,
    auctions: [
      makeAuction(1, {
        item: {
          group: 0,
          number: 19,
          level: 15,
          nameEn: 'SuperLongUnbrokenItemNameWithoutSpaces_ArchangelAbsoluteSwordOfTheEternalDawn_Plus15',
          nameVi: 'TenVatPhamSieuDaiKhongCoKhoangTrang_KiemDaiThienSuTuyetDoi_Cong15',
          skill: true,
          luck: true,
          optionLevel: 7,
          excellentCount: 6,
          ancient: true,
          socketCount: 5,
          icon: '',
        },
        seller: 'VeryLongUnbrokenSellerAccountOrCharacterName_0123456789_ABCDEFGHIJK',
        currentBid: 1999999999,
        bidCount: 142,
      }),
    ],
  });
  const res = await checkPhoneLayout(page);
  expect(res.cardFaults).toEqual([]);
  expect(res.docOverflow).toBe(false);
  expect(res.cardCount).toBe(1);
});

test('auction page on phone: 50 auctions', async ({ page }) => {
  const auctions = Array.from({ length: 50 }, (_, i) => makeAuction(i + 1));
  await openAuctionsOnPhone(page, { shown: true, enabled: true, showSeller: true, auctions });
  const res = await checkPhoneLayout(page);
  expect(res.cardFaults).toEqual([]);
  expect(res.docOverflow).toBe(false);
  expect(res.cardCount).toBe(50);
});
