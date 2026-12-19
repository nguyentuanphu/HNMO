// <copyright file="MapEditor.razor.ts" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

export interface MapEditorDotNetRef {
    invokeMethodAsync(methodName: "OnPointerDown", x: number, y: number, shiftKey: boolean): Promise<unknown>;
    invokeMethodAsync(methodName: "OnPointerMove", x: number, y: number): Promise<unknown>;
    invokeMethodAsync(methodName: "OnPointerClickAsync"): Promise<unknown>;
    invokeMethodAsync(methodName: "OnPointerUp"): Promise<unknown>;
    invokeMethodAsync(methodName: "OnResizingEnd"): Promise<unknown>;
    invokeMethodAsync(methodName: "OnDeleteKeyPressed"): Promise<unknown>;
}

export interface WheelZoomResult {
    zoomLevel: number;
    handled: boolean;
}

interface MapTileCoords {
    x: number;
    y: number;
}

const BASE_SIZE = 768;
const MIN_ZOOM = 1.0;
const MAX_ZOOM = 4.0;
const ELEMENT_NODE_TYPE = 1;

let _element: HTMLElement | null = null;
let _dotNetRef: MapEditorDotNetRef | null = null;
let _baseScale = 3;
let _defaultZoom = 1.0;
let _zoomLevel = _defaultZoom;
let _isDragging = false;
let _isPanning = false;
let _isResizing = false;
let _hasMoved = false;
let _lastClientX = 0;
let _lastClientY = 0;

function _isElementWithClass(node: Node, className: string): node is Element {
    return node.nodeType === ELEMENT_NODE_TYPE && (node as Element).classList?.contains(className) === true;
}

/**
 * Manually walks up the DOM tree checking classList.
 * Safe for SVG elements that lack HTMLElement.closest().
 */
function _closestByClass(node: EventTarget | Node | null, className: string): HTMLElement | null {
    let current = node as Node | null;
    while (current) {
        if (_isElementWithClass(current, className)) {
            return current as HTMLElement;
        }
        current = current.parentNode;
    }
    return null;
}

function _getMapTileCoords(clientX: number, clientY: number): MapTileCoords {
    if (!_element) {
        return { x: 0, y: 0 };
    }

    const rect = _element.getBoundingClientRect();
    const contentX = (clientX - rect.left) + _element.scrollLeft;
    const contentY = (clientY - rect.top) + _element.scrollTop;
    const scale = _baseScale * _zoomLevel;

    return {
        x: Math.floor(contentY / scale),
        y: Math.floor(contentX / scale),
    };
}

function _updateZoomDisplay(): void {
    const container = _element ? _element.closest(".map-host-container") : null;
    if (!container) {
        return;
    }

    const zoomLabel = container.querySelector(".zoom-label");
    if (zoomLabel) {
        zoomLabel.textContent = Math.round(_zoomLevel * 100) + "%";
    }
}

function _applyZoom(zoom: number): void {
    if (!_element) {
        return;
    }

    const content = _element.querySelector<HTMLElement>(".map-content");
    const img = _element.querySelector<HTMLElement>(".map-content img");

    if (!content) {
        return;
    }

    const size = Math.round(BASE_SIZE * zoom);
    content.style.width = size + "px";
    content.style.height = size + "px";

    if (img) {
        img.style.width = size + "px";
        img.style.height = size + "px";
    }

    _updateZoomDisplay();
}

function _updateCoordsLabel(mapX: number, mapY: number): void {
    const container = _element ? _element.closest(".map-host-container") : null;
    if (!container) {
        return;
    }

    const coordLabel = container.querySelector(".coord-label");
    if (coordLabel) {
        coordLabel.textContent = "X: " + mapX + ", Y: " + mapY;
    }
}

function _tryStartResize(e: MouseEvent): boolean {
    const resizer = _closestByClass(e.target, "resizer");
    if (resizer) {
        _isResizing = true;
        _hasMoved = false;
        return true;
    }
    return false;
}

function _notifyPointerDown(x: number, y: number, shiftKey: boolean): void {
    if (_dotNetRef) {
        void _dotNetRef.invokeMethodAsync("OnPointerDown", x, y, shiftKey);
    }
}

function _handlePanning(e: MouseEvent): void {
    if (!_element) {
        return;
    }
    _element.scrollLeft = Math.max(0, _element.scrollLeft - (e.clientX - _lastClientX));
    _element.scrollTop = Math.max(0, _element.scrollTop - (e.clientY - _lastClientY));
    _lastClientX = e.clientX;
    _lastClientY = e.clientY;
}

function _notifyPointerMove(x: number, y: number): void {
    if (_dotNetRef) {
        void _dotNetRef.invokeMethodAsync("OnPointerMove", x, y);
    }
}

function _handlePanEnd(): void {
    if (!_hasMoved && _dotNetRef) {
        void _dotNetRef.invokeMethodAsync("OnPointerClickAsync");
    }

    _isPanning = false;
}

function _notifyPointerUp(): void {
    if (_dotNetRef) {
        void _dotNetRef.invokeMethodAsync("OnPointerUp");
    }
}

function _notifyResizingEnd(): void {
    if (_dotNetRef) {
        void _dotNetRef.invokeMethodAsync("OnResizingEnd");
    }
}

function _handleDragOrResizeEnd(): void {
    if (_hasMoved && _isDragging) {
        _isDragging = false;
        _notifyPointerUp();
    }

    if (_isResizing) {
        _isResizing = false;
        _notifyResizingEnd();
    }
}

function _onDocumentMouseDown(e: MouseEvent): void {
    const container = _closestByClass(e.target, "map-host");
    if (!container) {
        return;
    }

    if (container !== _element) {
        _element = container;
    }

    if (_tryStartResize(e)) {
        return;
    }

    e.preventDefault();

    _lastClientX = e.clientX;
    _lastClientY = e.clientY;
    _hasMoved = false;
    _isDragging = e.ctrlKey;

    const coords = _getMapTileCoords(e.clientX, e.clientY);
    const x = Math.max(0, Math.min(255, coords.x));
    const y = Math.max(0, Math.min(255, coords.y));

    _notifyPointerDown(x, y, e.shiftKey);
}

function _isValidMouseMoveTarget(e: MouseEvent): boolean {
    if (!_element) {
        return false;
    }
    const container = _closestByClass(e.target, "map-host");
    return container !== null && _element.contains(e.target as Node | null);
}

function _updateElementIfChanged(e: MouseEvent): void {
    const container = _closestByClass(e.target, "map-host");
    if (container !== _element) {
        _element = container;
    }
}

function _applyMouseMoveAction(e: MouseEvent, x: number, y: number): void {
    if (_isPanning) {
        _handlePanning(e);
    } else if (_isDragging || _isResizing) {
        _notifyPointerMove(x, y);
    }
}

function _onDocumentMouseMove(e: MouseEvent): void {
    if (!_isValidMouseMoveTarget(e)) {
        return;
    }

    _updateElementIfChanged(e);

    const coords = _getMapTileCoords(e.clientX, e.clientY);
    const x = Math.max(0, Math.min(255, coords.x));
    const y = Math.max(0, Math.min(255, coords.y));

    _updateCoordsLabel(x, y);
    _hasMoved = true;

    _applyMouseMoveAction(e, x, y);
}

function _onDocumentMouseUp(): void {
    if (!_element) {
        return;
    }

    if (_isPanning) {
        _handlePanEnd();
        return;
    }

    _handleDragOrResizeEnd();

    _isDragging = false;
    _isResizing = false;
    _hasMoved = false;
}

function _onDocumentKeyDown(e: KeyboardEvent): void {
    if (e.key !== "Delete" && e.key !== "Del") {
        return;
    }

    // Don't interfere with text editing in input/textarea/select elements.
    const target = e.target as Element | null;
    const tag = target?.tagName;
    if (tag === "INPUT" || tag === "TEXTAREA") {
        return;
    }

    e.preventDefault();
    if (_dotNetRef) {
        void _dotNetRef.invokeMethodAsync("OnDeleteKeyPressed");
    }
}

function _applyAnchoredZoom(element: HTMLElement, newZoom: number, anchorX: number, anchorY: number): number {
    const oldZoom = _zoomLevel;
    const clampedZoom = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, newZoom));
    const rect = element.getBoundingClientRect();

    const baseX = (element.scrollLeft + anchorX) / oldZoom;
    const baseY = (element.scrollTop + anchorY) / oldZoom;

    _zoomLevel = clampedZoom;
    _applyZoom(_zoomLevel);

    const maxScrollLeft = Math.max(0, BASE_SIZE * clampedZoom - rect.width);
    const maxScrollTop = Math.max(0, BASE_SIZE * clampedZoom - rect.height);

    element.scrollLeft = Math.max(0, Math.min((baseX * clampedZoom) - anchorX, maxScrollLeft));
    element.scrollTop = Math.max(0, Math.min((baseY * clampedZoom) - anchorY, maxScrollTop));

    return clampedZoom;
}

/**
 * Initializes the map editor for the given host element.
 * @param element - The map host element.
 * @param dotNetRef - JSInvokable reference to the Blazor component.
 * @param initialZoom - The initial zoom level to apply.
 * @param baseScale - The base pixel scale factor for the map.
 */
export function initialize(
    element: HTMLElement | null | undefined,
    dotNetRef: MapEditorDotNetRef | null,
    initialZoom: number,
    baseScale: number,
): void {
    if (!element) {
        return;
    }

    _element = element;
    _dotNetRef = dotNetRef;
    _baseScale = baseScale || _baseScale;
    _defaultZoom = initialZoom;
    _zoomLevel = _defaultZoom;
    _applyZoom(_zoomLevel);

    document.removeEventListener("mousedown", _onDocumentMouseDown);
    document.removeEventListener("mousemove", _onDocumentMouseMove);
    document.removeEventListener("mouseup", _onDocumentMouseUp);
    document.removeEventListener("keydown", _onDocumentKeyDown);
    document.addEventListener("mousedown", _onDocumentMouseDown);
    document.addEventListener("mousemove", _onDocumentMouseMove);
    document.addEventListener("mouseup", _onDocumentMouseUp);
    document.addEventListener("keydown", _onDocumentKeyDown);
}

/**
 * Scrolls the map host by the given delta.
 * @param element - The map host element.
 * @param deltaX - The horizontal scroll delta.
 * @param deltaY - The vertical scroll delta.
 */
export function scrollBy(element: HTMLElement | null | undefined, deltaX: number, deltaY: number): void {
    if (!element) {
        return;
    }
    element.scrollLeft = Math.max(0, element.scrollLeft - deltaX);
    element.scrollTop = Math.max(0, element.scrollTop - deltaY);
}

/**
 * Sets the value of a select element without triggering a change event.
 * @param selectElement - The select element to update.
 * @param value - The value to select.
 */
export function setSelectValue(selectElement: HTMLSelectElement | null | undefined, value: string): void {
    if (!selectElement) {
        return;
    }
    selectElement.value = value;
}

/**
 * Sets the scroll position of the map host element.
 * @param element - The map host element.
 * @param scrollLeft - The horizontal scroll offset.
 * @param scrollTop - The vertical scroll offset.
 */
export function setScroll(element: HTMLElement | null | undefined, scrollLeft: number, scrollTop: number): void {
    if (!element) {
        return;
    }
    element.scrollLeft = Math.max(0, scrollLeft);
    element.scrollTop = Math.max(0, scrollTop);
}

/**
 * Scrolls the map host so that the given map coordinates are centered in the viewport.
 * @param element - The map host element.
 * @param mapX - The map X coordinate to center on.
 * @param mapY - The map Y coordinate to center on.
 * @param baseScale - The base pixel scale factor.
 */
export function centerOn(element: HTMLElement | null | undefined, mapX: number, mapY: number, baseScale: number): void {
    if (!element) {
        return;
    }

    const scale = baseScale * _zoomLevel;

    const pixelX = mapY * scale;
    const pixelY = mapX * scale;

    const maxScrollLeft = element.scrollWidth - element.clientWidth;
    const maxScrollTop = element.scrollHeight - element.clientHeight;

    element.scrollTo({
        left: Math.max(0, Math.min(pixelX - (element.clientWidth / 2), maxScrollLeft)),
        top: Math.max(0, Math.min(pixelY - (element.clientHeight / 2), maxScrollTop)),
        behavior: "smooth",
    });
}

/**
 * Handles a mouse wheel event to zoom in or out centered on the cursor position.
 * @param element - The map host element.
 * @param deltaY - The vertical scroll delta from the wheel event.
 * @param clientX - The client X position of the cursor.
 * @param clientY - The client Y position of the cursor.
 */
export function handleWheel(
    element: HTMLElement | null | undefined,
    deltaY: number,
    clientX: number,
    clientY: number,
): WheelZoomResult {
    if (!element) {
        return {
            zoomLevel: _defaultZoom,
            handled: false,
        };
    }

    const sensitivity = 0.001;
    const zoomDelta = -deltaY * sensitivity;
    const rect = element.getBoundingClientRect();
    const zoomLevel = _applyAnchoredZoom(element, _zoomLevel * (1.0 + zoomDelta), clientX - rect.left, clientY - rect.top);

    return {
        zoomLevel,
        handled: true,
    };
}

/**
 * Zooms the map to a specific level, keeping the viewport center stationary.
 * @param element - The map host element.
 * @param newZoom - The target zoom level.
 * @returns The applied zoom level.
 */
export function zoomTo(element: HTMLElement | null | undefined, newZoom: number): number {
    if (!element) {
        return _defaultZoom;
    }

    const rect = element.getBoundingClientRect();
    return _applyAnchoredZoom(element, newZoom, rect.width / 2, rect.height / 2);
}

/**
 * Resets the zoom level to 1.0 and scrolls the map back to the origin.
 * @param element - The map host element.
 * @returns The reset zoom level (always 1.0).
 */
export function resetZoom(element: HTMLElement | null | undefined): number {
    if (!element) {
        return _defaultZoom;
    }

    _zoomLevel = _defaultZoom;
    _applyZoom(_defaultZoom);
    element.scrollLeft = 0;
    element.scrollTop = 0;

    return _defaultZoom;
}

/**
 * Sets the pan state. Called from Blazor to signal panning mode.
 * @param panning - Whether panning is active.
 */
export function setPanning(panning: boolean): void {
    _isPanning = panning;
    _hasMoved = false;
}

/**
 * Sets the drag state. Called from Blazor to signal dragging mode.
 * @param dragging - Whether dragging is active.
 */
export function setDragging(dragging: boolean): void {
    _isDragging = dragging;
    _hasMoved = false;
}

/**
 * Triggers a click on the file input used for importing map spawn data.
 */
export function triggerFileInput(): void {
    document.getElementById("import-file-input")?.click();
}

/**
 * Downloads a base64-encoded byte array as a file via a temporary anchor element.
 * @param fileName - The suggested download file name.
 * @param base64 - The base64-encoded file content.
 */
export function downloadFile(fileName: string, base64: string): void {
    const bytes = Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));
    const blob = new Blob([bytes], { type: "application/json" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    URL.revokeObjectURL(url);
}

/**
 * Cleans up the state associated with the map editor module.
 * Called when the Blazor component is disposed.
 */
export function dispose(): void {
    document.removeEventListener("mousedown", _onDocumentMouseDown);
    document.removeEventListener("mousemove", _onDocumentMouseMove);
    document.removeEventListener("mouseup", _onDocumentMouseUp);
    document.removeEventListener("keydown", _onDocumentKeyDown);
    _element = null;
    _dotNetRef = null;
}
