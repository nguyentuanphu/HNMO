// ../../server/src/Web/AdminPanel/Scripts/cashShopCatalog.ts
var INTERACTIVE_SELECTOR = "button, input, select, textarea, a";
function reorderBySequence(items, sourceKey, targetKey, getKey) {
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
function mountCashShopDragDrop(root, dotNetHelper) {
  if (!root) {
    return { dispose: () => void 0 };
  }
  const controller = new AbortController();
  const { signal } = controller;
  let active = null;
  let highlighted = null;
  const clearHighlight = () => {
    if (highlighted) {
      highlighted.classList.remove("is-drop-target");
      highlighted = null;
    }
  };
  const resetDrag = () => {
    clearHighlight();
    if (active) {
      active.node.classList.remove("is-dragging");
      active = null;
    }
  };
  root.addEventListener(
    "dragstart",
    (event) => {
      const target = event.target;
      if (!target || target.closest(INTERACTIVE_SELECTOR)) {
        return;
      }
      const item = target.closest("[data-drag-kind][data-drag-key]");
      const kind = item?.dataset.dragKind;
      const key = item?.dataset.dragKey;
      if (!item || !kind || !key) {
        return;
      }
      active = { kind, key, node: item };
      item.classList.add("is-dragging");
      if (event.dataTransfer) {
        event.dataTransfer.effectAllowed = "move";
        event.dataTransfer.setData("text/plain", key);
      }
    },
    { signal }
  );
  root.addEventListener(
    "dragover",
    (event) => {
      if (!active) {
        return;
      }
      const target = event.target?.closest("[data-drag-kind][data-drag-key]");
      if (!target || target.dataset.dragKind !== active.kind || target.dataset.dragKey === active.key) {
        clearHighlight();
        return;
      }
      event.preventDefault();
      if (event.dataTransfer) {
        event.dataTransfer.dropEffect = "move";
      }
      if (highlighted !== target) {
        clearHighlight();
        target.classList.add("is-drop-target");
        highlighted = target;
      }
    },
    { signal }
  );
  root.addEventListener(
    "dragleave",
    (event) => {
      if (!highlighted) {
        return;
      }
      const related = event.relatedTarget;
      if (!related || !highlighted.contains(related)) {
        clearHighlight();
      }
    },
    { signal }
  );
  root.addEventListener(
    "drop",
    (event) => {
      if (!active) {
        return;
      }
      const target = event.target?.closest("[data-drag-kind][data-drag-key]");
      const sourceKind = active.kind;
      const sourceKey = active.key;
      const targetKey = target?.dataset.dragKind === sourceKind ? target.dataset.dragKey : void 0;
      event.preventDefault();
      resetDrag();
      if (!targetKey || targetKey === sourceKey) {
        return;
      }
      const method = sourceKind === "product" ? "OnProductReorderedAsync" : "OnPackageReorderedAsync";
      void dotNetHelper.invokeMethodAsync(method, sourceKey, targetKey);
    },
    { signal }
  );
  root.addEventListener("dragend", resetDrag, { signal });
  return {
    dispose() {
      resetDrag();
      controller.abort();
    }
  };
}
export {
  mountCashShopDragDrop,
  reorderBySequence
};
