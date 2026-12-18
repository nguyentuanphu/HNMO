let activeContainer: HTMLElement | null = null;
let scrollTarget: Element | null = null;
let targetSpeed = 0;
let previousFrameTime = 0;
let animationFrame = 0;

const edgeSize = 72;
const maximumSpeed = 720;

interface ScrollBounds {
    top: number;
    bottom: number;
}

function isScrollable(element: Element): boolean {
    const overflowY = getComputedStyle(element).overflowY;
    return ["auto", "scroll", "overlay"].includes(overflowY)
        && element.scrollHeight > element.clientHeight;
}

function findScrollTarget(element: HTMLElement): Element {
    let current = element.parentElement;
    while (current) {
        if (isScrollable(current)) {
            return current;
        }

        current = current.parentElement;
    }

    return document.scrollingElement ?? document.documentElement;
}

function getScrollBounds(target: Element): ScrollBounds {
    if (target === document.scrollingElement
        || target === document.documentElement
        || target === document.body) {
        return { top: 0, bottom: window.innerHeight };
    }

    const bounds = target.getBoundingClientRect();
    return { top: bounds.top, bottom: bounds.bottom };
}

function isPointerInsideContainer(container: HTMLElement, event: MouseEvent): boolean {
    const bounds = container.getBoundingClientRect();
    return event.clientX >= bounds.left && event.clientX <= bounds.right;
}

function isWithinEdge(distance: number): boolean {
    return distance < edgeSize && distance > -edgeSize;
}

function getEdgeIntensity(distance: number): number {
    return Math.min(1, (edgeSize - distance) / edgeSize);
}

function getEdgeScrollSpeed(target: Element, pointerY: number): number {
    const bounds = getScrollBounds(target);
    const distanceFromTop = pointerY - bounds.top;
    const distanceFromBottom = bounds.bottom - pointerY;

    if (isWithinEdge(distanceFromTop)) {
        return -maximumSpeed * getEdgeIntensity(distanceFromTop);
    }

    if (isWithinEdge(distanceFromBottom)) {
        return maximumSpeed * getEdgeIntensity(distanceFromBottom);
    }

    return 0;
}

function isScrollActive(): boolean {
    return targetSpeed !== 0 && scrollTarget !== null;
}

function scrollFrame(timestamp: number): void {
    animationFrame = 0;
    if (!isScrollActive() || !scrollTarget) {
        previousFrameTime = 0;
        return;
    }

    const elapsed = previousFrameTime === 0 ? 16 : Math.min(timestamp - previousFrameTime, 40);
    previousFrameTime = timestamp;

    const previousScrollTop = scrollTarget.scrollTop;
    scrollTarget.scrollTop += targetSpeed * elapsed / 1000;

    if (scrollTarget.scrollTop === previousScrollTop) {
        targetSpeed = 0;
        previousFrameTime = 0;
        return;
    }

    animationFrame = requestAnimationFrame(scrollFrame);
}

function scheduleScrollFrame(): void {
    if (targetSpeed !== 0 && animationFrame === 0) {
        animationFrame = requestAnimationFrame(scrollFrame);
    }
}

function updateScrollSpeed(event: MouseEvent): void {
    if (!activeContainer || !scrollTarget || !isPointerInsideContainer(activeContainer, event)) {
        targetSpeed = 0;
        return;
    }

    targetSpeed = getEdgeScrollSpeed(scrollTarget, event.clientY);
    scheduleScrollFrame();
}

export function stop(): void {
    document.removeEventListener("dragover", updateScrollSpeed, true);
    document.removeEventListener("dragend", stop, true);
    document.removeEventListener("drop", stop, true);

    targetSpeed = 0;
    previousFrameTime = 0;
    if (animationFrame !== 0) {
        cancelAnimationFrame(animationFrame);
        animationFrame = 0;
    }

    activeContainer = null;
    scrollTarget = null;
}

export function start(container: HTMLElement | null | undefined): void {
    stop();
    if (!container) {
        return;
    }

    activeContainer = container;
    scrollTarget = findScrollTarget(container);

    document.addEventListener("dragover", updateScrollSpeed, true);
    document.addEventListener("dragend", stop, true);
    document.addEventListener("drop", stop, true);
}
