// What a window says while the server's answer doesn't come. Two cases left a window on "Loading…" for ever:
// - in the Arena: it plays its own characters, so it answers no HNMO window but its own (ArenaRules.AllowsHnmoMessage on
//   the server). Such a window doesn't open there; a chat line says where to find it.
// - on any realm: a system the host switched off sends nothing. After a few seconds the window says so.

import { currentLanguage } from '../i18n.js';

const tx = (en: string, vi: string): string => (currentLanguage() === 'vi' ? vi : en);

let inArena = false;
let say: (text: string) => void = () => undefined;

/** The realm being played, and where a refused window's line goes (the chat). */
export function setHomeOnlyWindows(arena: boolean, message?: (text: string) => void): void {
  inArena = arena;
  if (message) say = message;
}

/** Whether a window of the home server can't be opened because this is the Arena; the player is told, unless `quiet`. */
export function refusedInArena(quiet = false): boolean {
  if (inArena && !quiet) {
    say(tx(
      'This window belongs to your home server. Leave the Arena (Alt+A) to use it.',
      'Cửa sổ này thuộc server nhà của bạn. Hãy rời Đấu trường (Alt+A) để dùng.',
    ));
  }
  return inArena;
}

/** How long a window waits for the server's state before it says that there's none. */
export const ANSWER_WAIT_MS = 8000;

const notAvailable = (): string => tx('Not available on this server right now.', 'Hiện không dùng được trên server này.');

/** Marks a window's "Loading…" line: it changes to "not available" when the window still shows it after the wait. */
export function loadingLine<T extends HTMLElement>(line: T): T {
  const timer = setTimeout(() => { if (line.isConnected) line.textContent = notAvailable(); }, ANSWER_WAIT_MS);
  (timer as { unref?: () => void }).unref?.();
  return line;
}

/** The label of a window which asked the server for its state: loading, then "not available" when nothing came. */
export class AnswerWait {
  private timer: ReturnType<typeof setTimeout> | null = null;
  private late = false;

  /** @param changed Called when the label changes by itself (the window draws it again). */
  constructor(private readonly changed: () => void) {}

  /** The window asked. */
  start(): void {
    this.stop();
    this.timer = setTimeout(() => {
      this.timer = null;
      this.late = true;
      this.changed();
    }, ANSWER_WAIT_MS);
  }

  /** The answer came, or the window was closed. */
  stop(): void {
    if (this.timer !== null) clearTimeout(this.timer);
    this.timer = null;
    this.late = false;
  }

  /** Nothing came in time. */
  get isLate(): boolean { return this.late; }

  get label(): string {
    return this.late
      ? notAvailable()
      : tx('Loading...', 'Đang tải...');
  }
}
