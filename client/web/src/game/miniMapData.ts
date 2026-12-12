// The full-screen mini map's data (CMiniMap::LoadImages): the world folder whose mini_map texture it
// shows, and the markers of Data/Local/Eng/Minimap/Minimap_WorldN_eng.bmd — 100 records of 116 bytes
// (Kind, 3 bytes padding, Location[2], Rotation as int32, Name[100] in UTF-8), each xor'ed with the
// BUX code, then 45 unused bytes and a GenerateCheckSum2 (key 0x2BC1) of everything before it.

import { fetchBytes } from '../bmd.js';
import { currentSeason, onSeasonChange } from '../dataRoot.js';
import { filesFolder } from '../world.js';

/** A marker: Kind 1 an NPC, Kind 2 a gate; location in cells (Location[0] is the cell's x). */
export interface MiniMapMarker {
  kind: number;
  location: [number, number];
  rotation: number;
  name: string;
}

export interface MiniMapData {
  /** The world folder, e.g. "World1". */
  worldName: string;
  /** The world's mini_map picture (Data/WorldN/mini_map.ozt, served as .tga). */
  pictureUrl: string;
  /** Season 9 NaviMap fallback picture (Interface/GFx/NaviMap/NavimapNN.OZP served as .png). */
  naviMapUrl?: string;
  markers: MiniMapMarker[];
}

/** Season 9 NaviMap URL for a world folder when playing on a Season 9 realm. */
export function naviMapPictureUrl(folder: number, isS9: boolean): string | undefined {
  if (!isS9 || folder <= 0) return undefined;
  return `/data/s9/Interface/GFx/NaviMap/Navimap${String(folder).padStart(2, '0')}.png`;
}

const MAX_MINI_MAP_DATA = 100;
const RECORD = 116;
const TRAILER = 45;
const CHECKSUM_KEY = 0x2bc1;
const BUX = [0xfc, 0xcf, 0xab];
const LANGUAGE = 'Eng';
// MapManager: these worlds keep the mini map of the world before them.
const KEEPS_PREVIOUS = new Set([74, 75]);

/** GenerateCheckSum2 (ZzzInfomation.h). */
export function generateCheckSum2(buffer: Uint8Array, size: number, key: number): number {
  const view = new DataView(buffer.buffer, buffer.byteOffset, buffer.byteLength);
  let result = (key << 9) >>> 0;
  for (let checked = 0; checked <= size - 4; checked += 4) {
    const value = view.getUint32(checked, true);
    if (((checked / 4 + key) % 2) === 0) result = (result ^ value) >>> 0;
    else result = (result + value) >>> 0;
    if (checked % 16 === 0) result = (result ^ (((key + result) >>> 0) >>> (((checked / 4) % 8) + 1))) >>> 0;
  }
  return result;
}

/** The marker records of a Minimap_*.bmd file; empty when it is short or its checksum is wrong. */
export function parseMiniMapMarkers(bytes: Uint8Array): MiniMapMarker[] {
  const size = RECORD * MAX_MINI_MAP_DATA + TRAILER;
  if (bytes.length < size + 4) return [];
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  if (view.getUint32(size, true) !== generateCheckSum2(bytes, size, CHECKSUM_KEY)) {
    console.warn('Mini map markers: file corrupted.');
    return [];
  }
  const decoder = new TextDecoder();
  const markers: MiniMapMarker[] = [];
  for (let i = 0; i < MAX_MINI_MAP_DATA; i++) {
    const record = new Uint8Array(RECORD);
    for (let j = 0; j < RECORD; j++) record[j] = bytes[i * RECORD + j] ^ BUX[j % 3];
    const r = new DataView(record.buffer);
    const name = record.subarray(16, RECORD);
    const end = name.indexOf(0);
    markers.push({
      kind: record[0],
      location: [r.getInt32(4, true), r.getInt32(8, true)],
      rotation: r.getInt32(12, true),
      name: decoder.decode(end < 0 ? name : name.subarray(0, end)),
    });
  }
  return markers;
}

const cache = new Map<string, Promise<MiniMapData | null>>();
let previous: Promise<MiniMapData | null> = Promise.resolve(null);
let s9MarkersPromise: Promise<Record<string, Array<{ id: number; kind: number; npcIndex: number; x: number; y: number; name: string }>>> | null = null;

// The Season 9 realm's admin setting (sent by the server, game/seasonNineClient.ts); shown until it says otherwise.
let seasonNineMarkers = true;

onSeasonChange(() => {
  cache.clear();
  previous = Promise.resolve(null);
  seasonNineMarkers = true;
});

/** Shows or hides the Season 9 minimap markers (the realm's admin setting); the mini maps are read again. */
export function setSeasonNineMinimapMarkers(enabled: boolean): void {
  if (enabled === seasonNineMarkers) return;
  seasonNineMarkers = enabled;
  cache.clear();
  previous = Promise.resolve(null);
}

/** Whether the Season 9 minimap markers are shown. */
export function seasonNineMinimapMarkers(): boolean {
  return seasonNineMarkers;
}

async function loadS9MinimapMarkers(): Promise<Record<string, Array<{ id: number; kind: number; npcIndex: number; x: number; y: number; name: string }>>> {
  s9MarkersPromise ??= fetch('/data/Season9/minimap.json')
    .then((r) => (r.ok ? r.json() : {}))
    .catch(() => ({}));
  return s9MarkersPromise;
}

async function loadFolder(folder: number, mapNumber: number): Promise<MiniMapData | null> {
  const worldName = `World${folder}`;
  const isS9 = currentSeason() === 's9';
  const s9OnlyWorld = folder === 83 || folder === 92 || (folder >= 94 && folder <= 103);
  // LoadImages(): a world without a mini_map picture has no mini map (the view finds that out
  // when the picture does not load).
  const pictureUrl = isS9 && s9OnlyWorld ? `/data/s9/${worldName}/mini_map.tga` : `/data/${worldName}/mini_map.tga`;
  const naviMapUrl = naviMapPictureUrl(folder, isS9);
  const lang = LANGUAGE.toLowerCase();
  const bytes = await fetchBytes(`/data/Local/${LANGUAGE}/Minimap/Minimap_${worldName}_${lang}.bmd`).catch(() => null);
  const markers = bytes ? parseMiniMapMarkers(bytes) : [];
  if (isS9 && seasonNineMarkers) {
    const s9All = await loadS9MinimapMarkers();
    const s9Entries = s9All[String(mapNumber)] ?? [];
    for (const entry of s9Entries) {
      const duplicate = markers.some((m) => m.location[0] === entry.x && m.location[1] === entry.y && m.name === entry.name);
      if (!duplicate) {
        markers.push({
          kind: entry.kind,
          location: [entry.x, entry.y],
          rotation: 0,
          name: entry.name,
        });
      }
    }
  }
  return { worldName, pictureUrl, naviMapUrl, markers };
}

/** The mini map data of a map number (its world folder, picture URL and markers). */
export function loadMiniMapData(mapNumber: number): Promise<MiniMapData | null> {
  const folder = filesFolder(mapNumber);
  if (KEEPS_PREVIOUS.has(folder)) return previous;
  const cacheKey = `${currentSeason()}:${folder}:${mapNumber}`;
  if (!cache.has(cacheKey)) cache.set(cacheKey, loadFolder(folder, mapNumber));
  previous = cache.get(cacheKey)!;
  return previous;
}
