// Client-side anti-spam / duplicate-click throttle guard for high-impact gameplay actions
// with localized EN/VI cooldown feedback (zero dependencies, strict TypeScript).

export type ThrottledAction = 'TradeConfirm' | 'ShopBuy' | 'Warp' | 'ChaosMix' | 'ChatSend';

export const DEFAULT_ACTION_COOLDOWNS_MS: Readonly<Record<ThrottledAction, number>> = {
  TradeConfirm: 1_500,
  ShopBuy: 600,
  Warp: 1_200,
  ChaosMix: 2_000,
  ChatSend: 800,
};

export interface ThrottleDecision {
  allowed: boolean;
  retryAfterMs: number;
  messageEn: string | null;
  messageVi: string | null;
}

const ACTION_COOLDOWN_LABELS: Readonly<Record<ThrottledAction, Readonly<{ en: string; vi: string }>>> = {
  TradeConfirm: { en: 'Trade confirmation', vi: 'Xác nhận giao dịch' },
  ShopBuy: { en: 'Purchase', vi: 'Mua vật phẩm' },
  Warp: { en: 'Warp', vi: 'Dịch chuyển' },
  ChaosMix: { en: 'Chaos mix', vi: 'Ép đồ Chaos' },
  ChatSend: { en: 'Chat message', vi: 'Tin nhắn' },
};

export class InputThrottleGuard {
  private readonly cooldowns: Record<ThrottledAction, number>;
  private readonly lastAllowedAt = new Map<ThrottledAction, number>();

  constructor(overrides: Partial<Record<ThrottledAction, number>> = {}) {
    this.cooldowns = { ...DEFAULT_ACTION_COOLDOWNS_MS };
    for (const [action, ms] of Object.entries(overrides) as Array<[ThrottledAction, number | undefined]>) {
      if (typeof ms === 'number' && Number.isFinite(ms) && ms >= 0) {
        this.cooldowns[action] = ms;
      }
    }
  }

  remainingMs(action: ThrottledAction, nowMs = Date.now()): number {
    const prev = this.lastAllowedAt.get(action);
    if (prev === undefined) return 0;
    const elapsed = nowMs - prev;
    if (elapsed < 0) return this.cooldowns[action];
    return Math.max(0, this.cooldowns[action] - elapsed);
  }

  tryAcquire(action: ThrottledAction, nowMs = Date.now()): ThrottleDecision {
    const wait = this.remainingMs(action, nowMs);
    if (wait > 0) {
      const secs = (wait / 1_000).toFixed(1);
      const label = ACTION_COOLDOWN_LABELS[action];
      return {
        allowed: false,
        retryAfterMs: wait,
        messageEn: `${label.en} is on cooldown (${secs}s).`,
        messageVi: `${label.vi} đang chờ (${secs}s).`,
      };
    }

    this.lastAllowedAt.set(action, nowMs);
    return { allowed: true, retryAfterMs: 0, messageEn: null, messageVi: null };
  }

  reset(action?: ThrottledAction): void {
    if (action) this.lastAllowedAt.delete(action);
    else this.lastAllowedAt.clear();
  }
}
