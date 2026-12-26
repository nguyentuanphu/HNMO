// Copies the given text to the clipboard. Returns false when the browser refuses it, which
// happens without a secure context - the caller then leaves the value on screen to select.
export async function copyText(text: string): Promise<boolean> {
    try {
        if (navigator.clipboard && window.isSecureContext) {
            await navigator.clipboard.writeText(text);
            return true;
        }
    } catch {
        // Fall through to the fallback below.
    }

    let textArea: HTMLTextAreaElement | null = null;
    try {
        textArea = document.createElement("textarea");
        textArea.value = text;
        // Keep editable during selection so iOS Safari accepts setSelectionRange + execCommand('copy').
        textArea.setAttribute("aria-hidden", "true");
        textArea.style.position = "fixed";
        textArea.style.left = "-9999px";
        textArea.style.top = "0";
        textArea.style.fontSize = "16px";
        document.body.appendChild(textArea);
        textArea.focus?.();
        textArea.select();
        textArea.setSelectionRange?.(0, text.length);
        return document.execCommand("copy");
    } catch {
        return false;
    } finally {
        if (textArea) {
            if (typeof textArea.remove === "function") {
                textArea.remove();
            } else if (typeof document.body.removeChild === "function") {
                document.body.removeChild(textArea);
            }
        }
    }
}

export interface SelectableElement {
    select?: () => void;
}

// Selects the text of the given input, so the user can copy it by hand when the clipboard
// isn't available.
export function selectElementText(element: SelectableElement | null | undefined): void {
    if (element && typeof element.select === "function") {
        element.select();
    }
}
