export interface PacketGridComponentReference {
    invokeMethodAsync(methodName: "SetAtBottomAsync", isAtBottom: boolean): Promise<unknown>;
}

interface ObservedElementState {
    isAtBottom: boolean;
    componentReference: PacketGridComponentReference;
}

// The scrollable elements which are observed, with their last reported state.
const observedElements = new WeakMap<HTMLElement, ObservedElementState>();

// A tolerance of about one row, so that the view still counts as being at the bottom when the
// user scrolled almost to the end.
const bottomTolerance = 32;

// Reports to the component whether the element is scrolled to its bottom. While it isn't, the
// component stops taking new packets, so that the content doesn't move away under the user.
export function observe(element: HTMLElement | null | undefined, componentReference: PacketGridComponentReference): void {
    if (!element || observedElements.has(element)) {
        return;
    }

    const state: ObservedElementState = { isAtBottom: true, componentReference };
    observedElements.set(element, state);
    element.addEventListener(
        "scroll",
        () => {
            const isAtBottom = element.scrollHeight - element.clientHeight - element.scrollTop < bottomTolerance;
            if (isAtBottom !== state.isAtBottom) {
                state.isAtBottom = isAtBottom;
                void state.componentReference.invokeMethodAsync("SetAtBottomAsync", isAtBottom);
            }
        },
        { passive: true });
}

// Scrolls the given element to its bottom, so that the newest packet is visible.
export function scrollToBottom(element: HTMLElement | null | undefined): void {
    if (!element) {
        return;
    }

    element.scrollTop = element.scrollHeight;
    const state = observedElements.get(element);
    if (state) {
        state.isAtBottom = true;
    }
}
