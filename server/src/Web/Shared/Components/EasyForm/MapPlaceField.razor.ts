const mapSize = 256;
const mapKeys = ["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Enter", " "];

function toField(position: number, start: number, length: number): number {
    const field = Math.floor((position - start) / length * mapSize);
    return Math.max(0, Math.min(mapSize - 1, field));
}

// The keys which move the mark must not scroll the map, and Enter in a number field must not send the form around it.
export function keepKeys(dialog: HTMLElement | null): void {
    dialog?.addEventListener("keydown", (event: KeyboardEvent) => {
        const target = event.target as HTMLElement;
        if (target.classList.contains("map-place__map") && mapKeys.includes(event.key)) {
            event.preventDefault();
        }
        else if (event.key === "Enter" && target.tagName === "INPUT") {
            event.preventDefault();
            target.blur();
            target.focus();
        }
    });
}

// The game's first number runs from the top to the bottom, the second one from the left to the right.
export function fieldAt(map: HTMLElement | null, clientX: number, clientY: number): number[] | null {
    const box = map?.getBoundingClientRect();
    if (!box || box.width === 0 || box.height === 0) {
        return null;
    }

    return [toField(clientY, box.top, box.height), toField(clientX, box.left, box.width)];
}

export function showMark(mark: HTMLElement | null): void {
    mark?.scrollIntoView({ block: "nearest", inline: "nearest" });
}
