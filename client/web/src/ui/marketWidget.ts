// Self-contained website Account-page widget for Item Market: view coin balances, buy coin listings into
// escrow, or cancel your own listings via /portal/market/*.
// Note: Does not modify account.html or website.ts account logic; mount via mountMarketWidget(container, credentials).

import { coinName } from '../coinNames.js';

export interface MarketCredentials {
  loginName: string;
  password: string;
  language?: 'en' | 'vi';
}

interface WidgetListing {
  id: string;
  sellerName: string;
  isMine: boolean;
  currency: string;
  price: number;
  expiresAt: number;
  item: { NameEn: string; NameVi: string; Level: number };
}

interface WidgetState {
  enabled: boolean;
  isClosing?: boolean;
  listings: WidgetListing[];
  deliveries: { Id?: string; id?: string; NameEn?: string; nameEn?: string; NameVi?: string; nameVi?: string }[];
  pendingZen: number;
}

interface AccountMarketResponse {
  v: number;
  result?: string;
  state: WidgetState;
  coins: { wCoinC: number; wCoinP: number; goblinPoints: number };
}

export async function mountMarketWidget(container: HTMLElement, creds: MarketCredentials): Promise<void> {
  const vi = creds.language === 'vi';
  const tx = (en: string, v: string) => (vi ? v : en);

  container.innerHTML = `<p class="muted">${tx('Loading Item Market…', 'Đang tải Chợ vật phẩm…')}</p>`;

  const post = async (endpoint: string, listingId?: string): Promise<AccountMarketResponse | { error?: string }> => {
    const res = await fetch(endpoint, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ loginName: creds.loginName, password: creds.password, listingId }),
    });
    return (await res.json()) as AccountMarketResponse | { error?: string };
  };

  const formatResult = (code: string | undefined): string => {
    switch (code) {
      case 'Success':
      case 'Bought':
      case 'OK':
      case undefined:
      case '':
        return tx('Purchase complete! Claim your item in-game (Shift+T).', 'Mua thành công! Vào game bấm Shift+T để nhận đồ.');
      case 'sold':
      case 'ListingNotFound':
        return tx('This item is no longer available.', 'Vật phẩm này không còn được bán.');
      case 'own':
        return tx('You cannot buy your own listing.', 'Bạn không thể mua vật phẩm do chính mình đăng.');
      case 'NotEnoughCoins':
        return tx('Not enough coins.', 'Không đủ coin.');
      case 'ItemBound':
        return tx('This item is bound now and was returned to its seller.', 'Vật phẩm đã bị khóa nên đã được trả lại người bán.');
      case 'zenGameOnly':
        return tx('Buy Zen listings in-game (Shift+T).', 'Vật phẩm Zen mua trong game (Shift+T).');
      default:
        return tx('Purchase updated. Check your escrow list (Shift+T).', 'Đã cập nhật giao dịch. Kiểm tra danh sách nhận đồ (Shift+T).');
    }
  };

  const render = (data: AccountMarketResponse, notice?: string) => {
    const closing = data.state.isClosing === true || !data.state.enabled;
    const visibleListings = closing
      ? data.state.listings.filter((l) => l.isMine)
      : data.state.listings;
    const hasPending = data.state.deliveries.length > 0 || data.state.pendingZen > 0;
    if (!data.state.enabled && visibleListings.length === 0 && !hasPending) {
      container.hidden = true;
      container.replaceChildren();
      return;
    }
    container.hidden = false;
    container.replaceChildren();
    const coins = document.createElement('p');
    coins.className = 'muted';
    coins.textContent = `${tx('Balances', 'Số dư')}: ${data.coins.wCoinC.toLocaleString()} ${coinName('WCoinC')} • ${data.coins.wCoinP.toLocaleString()} ${coinName('WCoinP')} • ${data.coins.goblinPoints.toLocaleString()} ${coinName('GoblinPoints')}`;
    container.append(coins);

    if (notice) {
      const note = document.createElement('p');
      note.textContent = notice;
      container.append(note);
    }

    if (data.state.deliveries.length > 0 || data.state.pendingZen > 0) {
      const escrow = document.createElement('p');
      escrow.textContent = tx(
        `Pending in-game claim (Shift+T): ${data.state.deliveries.length} item(s), ${data.state.pendingZen.toLocaleString()} Zen.`,
        `Đồ chờ nhận trong game (Shift+T): ${data.state.deliveries.length} vật phẩm, ${data.state.pendingZen.toLocaleString()} Zen.`,
      );
      container.append(escrow);
    }

    if (closing) {
      const closingNote = document.createElement('p');
      closingNote.className = 'muted';
      closingNote.textContent = tx(
        'Item Market is closing — you can still cancel your listings and claim items in-game (Shift+T).',
        'Chợ vật phẩm đang đóng — bạn vẫn có thể hủy tin đăng và nhận lại đồ trong game (Shift+T).',
      );
      container.append(closingNote);
    }

    for (const l of visibleListings) {
      const row = document.createElement('div');
      row.className = 'panel';
      row.style.display = 'flex';
      row.style.justifyContent = 'space-between';
      row.style.alignItems = 'center';
      row.style.marginBottom = '6px';

      const name = (vi ? l.item.NameVi : l.item.NameEn) || l.item.NameEn;
      const info = document.createElement('span');
      info.textContent = `${name}${l.item.Level > 0 ? ` +${l.item.Level}` : ''} — ${l.price.toLocaleString()} ${coinName(l.currency)} (${l.sellerName})`;

      const btn = document.createElement('button');
      btn.type = 'button';
      if (l.isMine) {
        btn.textContent = tx('Cancel', 'Hủy');
        btn.addEventListener('click', async () => {
          if (btn.disabled) return;
          btn.disabled = true;
          try {
            const next = await post('/portal/market/cancel', l.id);
            if ('state' in next) {
              render(next, tx('Canceled. Claim item in-game (Shift+T).', 'Đã hủy. Vào game bấm Shift+T để nhận lại đồ.'));
            } else {
              render(data, tx('Could not cancel right now. Please try again.', 'Chưa thể hủy lúc này. Vui lòng thử lại.'));
            }
          } catch {
            render(data, tx('Could not reach Item Market.', 'Không thể kết nối Chợ vật phẩm.'));
          } finally {
            btn.disabled = false;
          }
        });
      } else {
        btn.textContent = tx('Buy', 'Mua');
        btn.disabled = l.currency === 'Zen';
        btn.title = l.currency === 'Zen' ? tx('Buy Zen listings in-game (Shift+T).', 'Vật phẩm Zen mua trong game (Shift+T).') : '';
        btn.addEventListener('click', async () => {
          if (btn.disabled) return;
          btn.disabled = true;
          try {
            const next = await post('/portal/market/buy', l.id);
            if ('state' in next) {
              render(next, formatResult(next.result));
            } else if (next.error === 'access') {
              render(data, tx('Unlock buying in the game first (Shift+T): a one-off fee for your account on this season\'s market.', 'Hãy mở quyền mua trong game trước (Shift+T): phí một lần cho tài khoản ở chợ season này.'));
            } else if (next.error === 'test_speed') {
              render(data, tx('A test account can\'t buy after the speed-up was used on this server.', 'Tài khoản thử không thể mua sau khi server này đã dùng tăng tốc.'));
            } else if (next.error === 'closing') {
              render(data, tx('Item Market is closing — buying is disabled. You can still cancel your listings and claim items in-game (Shift+T).', 'Chợ vật phẩm đang đóng — đã tắt chức năng mua. Bạn vẫn có thể hủy tin đăng và nhận lại đồ trong game (Shift+T).'));
            } else if (next.error === 'online') {
              // The account is playing: the purchase waits for the game, where it's made with Shift+T.
              render(data, tx('You are in the game: buy there (Shift+T), or log out first.', 'Bạn đang trong game: hãy mua trong game (Shift+T), hoặc thoát game trước.'));
            } else {
              render(data, tx('Could not complete purchase right now. Please try again.', 'Chưa thể mua lúc này. Vui lòng thử lại.'));
            }
          } catch {
            render(data, tx('Could not reach Item Market.', 'Không thể kết nối Chợ vật phẩm.'));
          } finally {
            btn.disabled = l.currency === 'Zen';
          }
        });
      }

      row.append(info, btn);
      container.append(row);
    }
  };

  try {
    const initial = await post('/portal/market/account');
    if ('state' in initial) {
      render(initial);
    } else if (initial.error === 'off') {
      container.hidden = true;
      container.replaceChildren();
    } else {
      container.innerHTML = `<p class="muted">${tx('Item Market is unavailable.', 'Chợ vật phẩm hiện không khả dụng.')}</p>`;
    }
  } catch {
    container.innerHTML = `<p class="muted">${tx('Could not reach Item Market.', 'Không thể kết nối Chợ vật phẩm.')}</p>`;
  }
}
