/**
 * Drag-and-drop sequence reorder helper for the AdminPanel Card-Grid Cash Shop Editor.
 */

export interface CashShopDotNetRef {
  invokeMethodAsync<T = unknown>(methodName: string, ...args: unknown[]): Promise<T>;
}

export interface CashShopDragDropHandle {
  dispose(): void;
}

interface ActiveDrag {
  kind: string;
  key: string;
  node: HTMLElement;
}

const INTERACTIVE_SELECTOR = 'button, input, select, textarea, a';

/**
 * Pure reorder helper returning a new array where the item matching {@link sourceKey}
 * is moved to the index currently occupied by {@link targetKey}.
 */
export function reorderBySequence<T>(
  items: readonly T[],
  sourceKey: string,
  targetKey: string,
  getKey: (item: T) => string,
): T[] {
  if (!sourceKey || !targetKey || sourceKey === targetKey) {
    return [...items];
  }

  const fromIndex = items.findIndex((item) => getKey(item) === sourceKey);
  const toIndex = items.findIndex((item) => getKey(item) === targetKey);
  if (fromIndex < 0 || toIndex < 0 || fromIndex === toIndex) {
    return [...items];
  }

  const next = [...items];
  const [moved] = next.splice(fromIndex, 1);
  next.splice(toIndex, 0, moved);
  return next;
}

/**
 * Mounts delegated drag-and-drop handlers on a Blazor CashShopCatalog root element.
 * Delegating at the root keeps drag handlers intact across Blazor card/product re-renders.
 */
export function mountCashShopDragDrop(
  root: HTMLElement | null | undefined,
  dotNetHelper: CashShopDotNetRef,
): CashShopDragDropHandle {
  if (!root) {
    return { dispose: () => undefined };
  }

  const controller = new AbortController();
  const { signal } = controller;
  let active: ActiveDrag | null = null;
  let highlighted: HTMLElement | null = null;

  const clearHighlight = (): void => {
    if (highlighted) {
      highlighted.classList.remove('is-drop-target');
      highlighted = null;
    }
  };

  const resetDrag = (): void => {
    clearHighlight();
    if (active) {
      active.node.classList.remove('is-dragging');
      active = null;
    }
  };

  root.addEventListener(
    'dragstart',
    (event: DragEvent) => {
      const target = event.target as HTMLElement | null;
      if (!target || target.closest(INTERACTIVE_SELECTOR)) {
        return;
      }

      const item = target.closest<HTMLElement>('[data-drag-kind][data-drag-key]');
      const kind = item?.dataset.dragKind;
      const key = item?.dataset.dragKey;
      if (!item || !kind || !key) {
        return;
      }

      active = { kind, key, node: item };
      item.classList.add('is-dragging');
      if (event.dataTransfer) {
        event.dataTransfer.effectAllowed = 'move';
        event.dataTransfer.setData('text/plain', key);
      }
    },
    { signal },
  );

  root.addEventListener(
    'dragover',
    (event: DragEvent) => {
      if (!active) {
        return;
      }

      const target = (event.target as HTMLElement | null)?.closest<HTMLElement>('[data-drag-kind][data-drag-key]');
      if (!target || target.dataset.dragKind !== active.kind || target.dataset.dragKey === active.key) {
        clearHighlight();
        return;
      }

      event.preventDefault();
      if (event.dataTransfer) {
        event.dataTransfer.dropEffect = 'move';
      }

      if (highlighted !== target) {
        clearHighlight();
        target.classList.add('is-drop-target');
        highlighted = target;
      }
    },
    { signal },
  );

  root.addEventListener(
    'dragleave',
    (event: DragEvent) => {
      if (!highlighted) {
        return;
      }

      const related = event.relatedTarget as Node | null;
      if (!related || !highlighted.contains(related)) {
        clearHighlight();
      }
    },
    { signal },
  );

  root.addEventListener(
    'drop',
    (event: DragEvent) => {
      if (!active) {
        return;
      }

      const target = (event.target as HTMLElement | null)?.closest<HTMLElement>('[data-drag-kind][data-drag-key]');
      const sourceKind = active.kind;
      const sourceKey = active.key;
      const targetKey = target?.dataset.dragKind === sourceKind ? target.dataset.dragKey : undefined;
      event.preventDefault();
      resetDrag();

      if (!targetKey || targetKey === sourceKey) {
        return;
      }

      const method = sourceKind === 'product' ? 'OnProductReorderedAsync' : 'OnPackageReorderedAsync';
      void dotNetHelper.invokeMethodAsync(method, sourceKey, targetKey);
    },
    { signal },
  );

  root.addEventListener('dragend', resetDrag, { signal });

  return {
    dispose(): void {
      resetDrag();
      controller.abort();
    },
  };
}
