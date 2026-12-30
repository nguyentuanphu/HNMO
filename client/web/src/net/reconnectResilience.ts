// Bounded exponential backoff with jitter, EN/VI offline-banner text, and leak-free WebSocket
// listener rebinding on reconnect (zero dependencies, strict TypeScript).

export type ConnectionBannerState = 'connected' | 'reconnecting' | 'offline';

export interface BackoffOptions {
  baseMs?: number;
  maxMs?: number;
  factor?: number;
  jitterFraction?: number;
  rng?: () => number;
}

export interface SocketLike {
  addEventListener(type: string, handler: (...args: unknown[]) => void): void;
  removeEventListener(type: string, handler: (...args: unknown[]) => void): void;
  close(): void;
}

export const OFFLINE_BANNER_LABELS = {
  en: {
    reconnecting: 'Connection lost. Reconnecting...',
    offline: 'Offline. Check your network and try again.',
    restored: 'Connection restored.',
  },
  vi: {
    reconnecting: 'Mất kết nối. Đang kết nối lại...',
    offline: 'Ngoại tuyến. Vui lòng kiểm tra mạng và thử lại.',
    restored: 'Đã khôi phục kết nối.',
  },
} as const;

export function getOfflineBannerText(state: ConnectionBannerState, lang: 'en' | 'vi'): string {
  if (state === 'connected') return OFFLINE_BANNER_LABELS[lang].restored;
  return OFFLINE_BANNER_LABELS[lang][state];
}

export function computeBackoffDelayMs(attempt: number, options: BackoffOptions = {}): number {
  const safeAttempt = Math.max(0, Math.floor(attempt));
  const baseMs = options.baseMs ?? 500;
  const maxMs = options.maxMs ?? 15_000;
  const factor = options.factor ?? 2;
  const jitterFraction = options.jitterFraction ?? 0.2;
  const rng = options.rng ?? Math.random;

  const raw = Math.min(maxMs, baseMs * Math.pow(factor, safeAttempt));
  const jitterRange = raw * jitterFraction;
  const jitterOffset = (rng() * 2 - 1) * jitterRange;
  return Math.max(0, Math.min(maxMs, Math.round(raw + jitterOffset)));
}

export class ManagedSocketSession {
  private socket: SocketLike | null = null;
  private boundHandlers: Array<{ type: string; handler: (...args: unknown[]) => void }> = [];
  private attempt = 0;
  private state: ConnectionBannerState = 'offline';
  private readonly maxAttempts: number;

  constructor(maxAttempts = 8) {
    this.maxAttempts = maxAttempts;
  }

  getState(): ConnectionBannerState {
    return this.state;
  }

  getAttempt(): number {
    return this.attempt;
  }

  getActiveListenerCount(): number {
    return this.boundHandlers.length;
  }

  attach(
    nextSocket: SocketLike,
    handlers: {
      onOpen?: () => void;
      onMessage?: (...args: unknown[]) => void;
      onClose?: () => void;
      onError?: (...args: unknown[]) => void;
    },
  ): void {
    this.detach();
    this.socket = nextSocket;

    const bind = (type: string, handler: (...args: unknown[]) => void): void => {
      nextSocket.addEventListener(type, handler);
      this.boundHandlers.push({ type, handler });
    };

    bind('open', () => {
      this.attempt = 0;
      this.state = 'connected';
      handlers.onOpen?.();
    });
    if (handlers.onMessage) {
      bind('message', handlers.onMessage);
    }
    bind('close', () => {
      this.attempt += 1;
      this.state = this.attempt >= this.maxAttempts ? 'offline' : 'reconnecting';
      handlers.onClose?.();
    });
    if (handlers.onError) {
      bind('error', handlers.onError);
    }
  }

  detach(): void {
    if (this.socket) {
      for (const { type, handler } of this.boundHandlers) {
        this.socket.removeEventListener(type, handler);
      }
      this.socket = null;
    }
    this.boundHandlers = [];
  }

  nextRetryDelayMs(options: BackoffOptions = {}): number | null {
    if (this.attempt >= this.maxAttempts) {
      this.state = 'offline';
      return null;
    }
    this.state = 'reconnecting';
    return computeBackoffDelayMs(this.attempt, options);
  }
}
