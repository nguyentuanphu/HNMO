// Asks the browser's built-in confirmation dialog before closing/reloading/leaving the tab
// while a character is in the world (N129). Registered ONLY while in the world so BFCache
// continues to work on login, server selection, and character selection screens.
//
// Note: Browsers only trigger `beforeunload` after the user has interacted with the page.
// On mobile browsers (especially iOS Safari / background tab eviction), `beforeunload` is
// not reliable — no custom workaround is used.

let active = false;

function handleBeforeUnload(event: BeforeUnloadEvent): void {
  event.preventDefault();
  event.returnValue = '';
}

/** Enable or disable the browser's "leave site?" prompt. */
export function setLeaveGuardActive(next: boolean): void {
  if (typeof window === 'undefined' || active === next) return;
  active = next;
  if (active) {
    window.addEventListener('beforeunload', handleBeforeUnload);
  } else {
    window.removeEventListener('beforeunload', handleBeforeUnload);
  }
}

/** Returns true when the leave prompt is currently armed. */
export function isLeaveGuardActive(): boolean {
  return active;
}

/** Disarms the leave prompt and reloads the current page (intentional game exit / switch / reload). */
export function leavePageReload(): void {
  setLeaveGuardActive(false);
  window.location.reload();
}

/** Disarms the leave prompt and navigates to `url` (intentional redirect / session end).
 * If `url` only changes the `#hash` on the same page, the document is not unloaded, so the guard is re-armed if it was active. */
export function leavePageTo(url: string): void {
  const wasActive = active;
  let sameDocumentHashOnly = false;
  if (typeof window !== 'undefined' && window.location) {
    try {
      const current = new URL(window.location.href);
      const next = new URL(url, current.href);
      sameDocumentHashOnly =
        current.origin === next.origin &&
        current.pathname === next.pathname &&
        current.search === next.search &&
        current.hash !== next.hash;
    } catch {
      sameDocumentHashOnly = false;
    }
  }
  setLeaveGuardActive(false);
  window.location.href = url;
  if (sameDocumentHashOnly && wasActive) {
    setLeaveGuardActive(true);
  }
}
