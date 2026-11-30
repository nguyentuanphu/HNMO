// Speech balloons over characters (the desktop's UI::Chat::CreateChat for ObjectMessage, C1 01): the text
// stays 160 + 2 * length ticks of the desktop's 25 per second, a new line pushes the older one above it
// (two lines at most), and nothing is written to the chat window.

export interface SpeechBalloon { lines: string[]; expiresAt: number }

/** One entry of `list()` for tests and debugging. */
export interface SpeechBalloonInfo { speaker: object; lines: string[]; text: string; remainingMs: number }

const TICK_MS = 40;

/** How long a line of this length stays (AddChat: Length * 2 + 160 ticks). */
export function balloonLifetimeMs(text: string): number {
  return (160 + text.length * 2) * TICK_MS;
}

export class SpeechBalloons<T extends object = object> {
  private readonly balloons = new Map<T, SpeechBalloon>();

  show(speaker: T | null, message: string, now: number): void {
    const text = message.trim();
    if (!speaker || !text) return;
    const prev = this.balloons.get(speaker);
    const lines = prev && prev.expiresAt > now ? [...prev.lines, text].slice(-2) : [text];
    this.balloons.set(speaker, { lines, expiresAt: now + balloonLifetimeMs(text) });
  }

  /** Drops the expired balloons. */
  prune(now: number): void {
    for (const [who, balloon] of this.balloons) if (balloon.expiresAt <= now) this.balloons.delete(who);
  }

  /** Drops every balloon (the map changed: the speakers are gone). */
  clear(): void { this.balloons.clear(); }

  get(speaker: T): SpeechBalloon | undefined { return this.balloons.get(speaker); }
  has(speaker: T): boolean { return this.balloons.has(speaker); }

  list(now: number): SpeechBalloonInfo[] {
    const out: SpeechBalloonInfo[] = [];
    for (const [speaker, b] of this.balloons) {
      if (b.expiresAt > now) out.push({ speaker, lines: [...b.lines], text: b.lines.join('\n'), remainingMs: b.expiresAt - now });
    }
    return out;
  }
}
