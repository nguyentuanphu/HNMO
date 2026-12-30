// Tracks missing or fallback textures, models, and RmlUi assets once per (map, objectId, file).

export interface MissingAssetEntry {
  map: number | null;
  objectId: number | null;
  file: string;
  kind: 'texture' | 'model' | 'rmlui';
}

const seenKeys = new Set<string>();
const entries: MissingAssetEntry[] = [];
let currentMap: number | null = null;

export function setCurrentMapForDiagnostics(mapNumber: number | null): void {
  if (currentMap !== mapNumber) {
    seenKeys.clear();
    entries.length = 0;
  }
  currentMap = mapNumber;
}

export function getCurrentMapForDiagnostics(): number | null {
  return currentMap;
}

export function recordMissingAsset(entry: {
  map?: number | null;
  objectId?: number | null;
  file: string;
  kind: 'texture' | 'model' | 'rmlui';
}): boolean {
  const map = entry.map !== undefined ? entry.map : currentMap;
  const objectId = entry.objectId ?? null;
  const key = `${map ?? 'none'}|${objectId ?? 'none'}|${entry.file.toLowerCase()}`;
  if (seenKeys.has(key)) return false;
  seenKeys.add(key);
  entries.push({ map, objectId, file: entry.file, kind: entry.kind });
  return true;
}

export function getMissingAssets(): readonly MissingAssetEntry[] {
  return entries;
}

export function getMissingAssetCount(): number {
  return entries.length;
}

export function resetMissingAssetsForTests(): void {
  seenKeys.clear();
  entries.length = 0;
  currentMap = null;
}
