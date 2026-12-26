// Reads whether a native <details> element is currently open.
export function isOpen(element) {
    return Boolean(element && element.open);
}
