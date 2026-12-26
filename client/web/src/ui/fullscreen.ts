// Fullscreen helpers with Safari/WebKit fallback (standard Fullscreen API, webkit* fallback, safe no-op on iPhone Safari).

export interface FullscreenDocumentLike {
  fullscreenElement?: Element | null;
  webkitFullscreenElement?: Element | null;
  exitFullscreen?: () => Promise<void> | void;
  webkitExitFullscreen?: () => Promise<void> | void;
  documentElement?: FullscreenElementLike | null;
  addEventListener?: (type: string, listener: EventListener) => void;
  removeEventListener?: (type: string, listener: EventListener) => void;
}

export interface FullscreenElementLike {
  requestFullscreen?: () => Promise<void> | void;
  webkitRequestFullscreen?: () => Promise<void> | void;
}

function asDoc(doc?: FullscreenDocumentLike): FullscreenDocumentLike | null {
  if (doc) return doc;
  return typeof document !== 'undefined' ? (document as unknown as FullscreenDocumentLike) : null;
}

/** Returns the active fullscreen element across standard and WebKit-prefixed APIs. */
export function activeFullscreenElement(doc?: FullscreenDocumentLike): Element | null {
  const target = asDoc(doc);
  if (!target) return null;
  return target.fullscreenElement ?? target.webkitFullscreenElement ?? null;
}

/** Returns true when this browser supports entering fullscreen on the root document element (false on iPhone Safari). */
export function isFullscreenSupported(doc?: FullscreenDocumentLike): boolean {
  const root = asDoc(doc)?.documentElement;
  if (!root) return false;
  return typeof root.requestFullscreen === 'function' || typeof root.webkitRequestFullscreen === 'function';
}

/** Enters fullscreen on the root document element; never throws synchronously when unsupported. */
export async function enterFullscreen(doc?: FullscreenDocumentLike): Promise<boolean> {
  const root = asDoc(doc)?.documentElement;
  if (!root) return false;
  const request = root.requestFullscreen ?? root.webkitRequestFullscreen;
  if (typeof request !== 'function') return false;
  try {
    await request.call(root);
    return true;
  } catch {
    return false;
  }
}

/** Toggles fullscreen on the root document element using standard or WebKit-prefixed APIs; never throws. */
export async function toggleFullscreen(doc?: FullscreenDocumentLike): Promise<boolean> {
  const target = asDoc(doc);
  if (!target) return false;
  if (activeFullscreenElement(target)) {
    const exit = target.exitFullscreen ?? target.webkitExitFullscreen;
    if (typeof exit !== 'function') return false;
    try {
      await exit.call(target);
      return true;
    } catch {
      return false;
    }
  }
  return enterFullscreen(target);
}

/** Listens for both standard `fullscreenchange` and WebKit `webkitfullscreenchange`. Returns an unsubscribe callback. */
export function addFullscreenChangeListener(listener: EventListener, doc?: FullscreenDocumentLike): () => void {
  const target = asDoc(doc);
  if (!target?.addEventListener) return () => undefined;
  target.addEventListener('fullscreenchange', listener);
  target.addEventListener('webkitfullscreenchange', listener);
  return () => {
    target.removeEventListener?.('fullscreenchange', listener);
    target.removeEventListener?.('webkitfullscreenchange', listener);
  };
}
