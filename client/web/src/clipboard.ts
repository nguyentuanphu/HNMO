// Clipboard helper with Async Clipboard API first and iOS-safe textarea/execCommand fallback.

export interface ClipboardDeps {
  clipboard?: { writeText?: (text: string) => Promise<void> };
  isSecureContext?: boolean;
  doc?: Document;
}

/** Copies text to the clipboard; returns true only when a copy method confirms success. Never throws. */
export async function copyTextWithFallback(text: string, deps: ClipboardDeps = {}): Promise<boolean> {
  const clipboard = deps.clipboard ?? (typeof navigator !== 'undefined' ? navigator.clipboard : undefined);
  const secure = deps.isSecureContext ?? (typeof window !== 'undefined' ? window.isSecureContext : false);
  if (clipboard && typeof clipboard.writeText === 'function' && secure) {
    try {
      await clipboard.writeText(text);
      return true;
    } catch {
      // Fall through to legacy selection copy for Safari/permission edge cases.
    }
  }

  const doc = deps.doc ?? (typeof document !== 'undefined' ? document : undefined);
  if (!doc?.body || typeof doc.createElement !== 'function' || typeof doc.execCommand !== 'function') {
    return false;
  }

  let area: HTMLTextAreaElement | null = null;
  try {
    area = doc.createElement('textarea');
    area.value = text;
    // Keep editable during selection so iOS Safari allows setSelectionRange + execCommand('copy').
    area.setAttribute('aria-hidden', 'true');
    area.style.position = 'fixed';
    area.style.left = '-9999px';
    area.style.top = '0';
    area.style.fontSize = '16px';
    doc.body.appendChild(area);
    area.focus();
    area.select();
    area.setSelectionRange?.(0, text.length);
    return doc.execCommand('copy');
  } catch {
    return false;
  } finally {
    area?.remove();
  }
}
