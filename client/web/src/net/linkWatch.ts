// Whether the link to the web server is still there. A network that is gone, or a computer that slept, closes no
// socket: without this the world would stand still for minutes. The relay (bridge, /relay?beat=1) sends a short text
// frame every few seconds; once one came, a link that brings nothing at all for a while is lost.

/** The relay's text frame that only says the link is there. */
export const BEAT_FRAME = 'beat';
/** How often the link is looked at. */
export const LINK_TICK_MS = 2000;
/** So long without any frame, the page awake, and the link is lost (the relay beats every 5 seconds). */
export const SILENCE_LIMIT_MS = 20_000;
/** The most one look counts for: the time the computer slept, or the tab's timers were held back, is no silence. */
const MOST_PER_TICK_MS = 2 * LINK_TICK_MS;

export class LinkWatch {
  private beating = false;
  private silentMs = 0;
  private lastTick: number;

  constructor(private readonly now: () => number = () => Date.now()) { this.lastTick = now(); }

  /** Any frame came. */
  frame(): void { this.silentMs = 0; }

  /** The relay's beat came: this relay beats, so its silence means something. */
  beat(): void { this.beating = true; this.silentMs = 0; }

  /** Looks at the link; true when it is lost. */
  tick(): boolean {
    const now = this.now();
    const passed = Math.min(Math.max(now - this.lastTick, 0), MOST_PER_TICK_MS);
    this.lastTick = now;
    if (!this.beating) return false;
    this.silentMs += passed;
    return this.silentMs >= SILENCE_LIMIT_MS;
  }
}
