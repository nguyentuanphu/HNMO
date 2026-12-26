// Reads whether a native <details> element is currently open.
export function isOpen(element: HTMLDetailsElement | null | undefined): boolean {
    return Boolean(element && element.open);
}
