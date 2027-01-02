// "Xem live" / "Watch live" of the account page (i311): the real game around a character, drawn on this device, only
// to watch. The game's modules keep state for a whole page (season, sound, textures, window listeners), so the view
// runs in a frame of its own (live-watch.html): taking the frame away ends all of it.

export interface LiveWatchOptions {
  /** The realm's key: s6, s9, arena or classic. */
  realm: string;
  character: string;
  /** Default `'character'`; `'event'` streams a host-local 3D event room via `/portal/live-events/spectate`. */
  mode?: 'character' | 'event';
  /** Event room id (required when `mode === 'event'`). */
  roomId?: string;
  /** Display title for event rooms. */
  eventTitle?: string;
  getLanguage: () => 'en' | 'vi';
  /** The view is over by itself, with the server's reason. At most once, and never after dispose(). */
  onEnd: (errorCode?: string) => void;
}

/** What the frame's page finds on its own frame element. Another site's page can't put it there. */
export interface LiveWatchFrame extends HTMLIFrameElement { hnmoLiveWatch?: LiveWatchOptions }

export function mountLiveWatch(host: HTMLElement, options: LiveWatchOptions): { dispose(): void } {
  let over = false;
  const frame = document.createElement('iframe') as LiveWatchFrame;
  const label = options.mode === 'event' ? (options.eventTitle || options.roomId || 'Event') : options.character;
  frame.title = options.getLanguage() === 'vi' ? `Xem live ${label}` : `Watch ${label} live`;
  frame.allow = 'fullscreen; autoplay';
  frame.style.cssText = 'display:block;width:100%;height:100%;border:0;background:#000';
  const finish = (): boolean => {
    if (over) return false;
    over = true;
    delete frame.hnmoLiveWatch;
    frame.remove();
    return true;
  };
  frame.hnmoLiveWatch = { ...options, onEnd: (errorCode) => { if (finish()) options.onEnd(errorCode); } };
  frame.src = '/live-watch.html';
  host.append(frame);
  return { dispose: () => { finish(); } };
}
