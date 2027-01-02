import { localizedTable, localText } from './i18n.js';

const MAP_NAMES_EN: Record<number, string> = {
  0: 'Lorencia', 1: 'Dungeon', 2: 'Devias', 3: 'Noria', 4: 'Lost Tower', 6: 'Arena', 7: 'Atlans', 8: 'Tarkan',
  9: 'Devil Square', 10: 'Icarus', 11: 'Blood Castle', 18: 'Chaos Castle', 24: 'Kalima', 30: 'Valley of Loren',
  31: 'Land of Trials', 36: 'Lost Kalima', 33: 'Aida', 34: 'Crywolf Fortress', 37: 'Kanturu', 38: 'Kanturu Relics', 39: 'Kanturu Refinery Tower',
  40: 'Silent Map', 41: 'Barracks of Balgass', 42: 'Balgass Refuge', 45: 'Illusion Temple', 51: 'Elveland',
  56: 'Swamp of Calmness', 57: 'Raklion', 58: 'Raklion Hatchery', 62: 'Santa Village', 63: 'Vulcanus', 64: 'Duel Arena',
  65: 'Doppelganger', 69: 'Imperial Guardian', 79: 'Loren Market', 80: 'Karutan 1', 81: 'Karutan 2',
  91: 'Acheron', 95: 'Debenter', 98: 'Illusion Temple League', 100: 'Uruk Mountain', 102: 'Tormented Square',
};

const MAP_NAMES: Record<number, string> = localizedTable(MAP_NAMES_EN);

export const KNOWN_MAPS = Object.keys(MAP_NAMES_EN).map(Number);

// FindMapName's event maps: every map of an event has the event's name (EventMapName).
export const EVENT_MAP_NAMES = [
  { maps: [12, 13, 14, 15, 16, 17, 52], name: 'Blood Castle' }, { maps: [19, 20, 21, 22, 23, 53], name: 'Chaos Castle' }, { maps: [32], name: 'Devil Square' },
  { maps: [45, 46, 47, 48, 49, 50], name: 'Illusion Temple' }, { maps: [65, 66, 67, 68], name: 'Doppelganger' },
  { maps: [69, 70, 71, 72], name: 'Varka' }, { maps: [25, 26, 27, 28, 29], name: 'Kalima' },
  { maps: [92], name: 'Acheron' }, { maps: [96], name: 'Debenter' }, { maps: [97], name: 'Chaos Castle Survival' },
  { maps: [99], name: 'Illusion Temple League' }, { maps: [101], name: 'Uruk Mountain' },
];

export function mapName(mapNumber: number): string {
  // The event names come first (CMapManager::FindMapName).
  const eventName = EVENT_MAP_NAMES.find((entry) => entry.maps.includes(mapNumber))?.name;
  return (eventName ? localText(eventName) : undefined) ?? MAP_NAMES[mapNumber] ?? `Map ${mapNumber}`;
}

/** Plain English map name for chat commands such as `/move <name>` (never localized). */
export function mapNameEn(mapNumber: number): string {
  return EVENT_MAP_NAMES.find((entry) => entry.maps.includes(mapNumber))?.name ?? MAP_NAMES_EN[mapNumber] ?? `Map ${mapNumber}`;
}
