#pragma once

// What the client needs to know of the maps only Season 9 has (Acheron 91/92, Debenter 95/96, Chaos Castle
// Survival 97, Illusion Temple League 98/99, Uruk Mountain 100/101, Tormented Square 102), whose files a
// Season 9 Realm reads from Data_S9 (Data/SeasonData/SeasonDataRoot.h). The client has no code of its own
// for them; the numbers are the web game's (web/src/world.ts). None of them is a Season 6.3 map.
namespace World::SeasonNineMaps
{
// True for a map only Season 9 has (91, 92, 95-102): a server that sends it is a Season 9 server, whatever
// realm the client thinks it plays, and its files are only in Data_S9.
[[nodiscard]] bool IsSeasonNineMap(int serverMap);

// The data folder (World<n>, Object<n>) of a map that shares another's (CMapManager::GetFilesFolder), or 0
// for a map that is not one of them.
[[nodiscard]] int SharedFilesFolder(int serverMap);

// True for a world object that only marks where an effect plays: a bare 50-unit cube on a plain texture
// (BosBB.jpg, runeword_r.jpg, br001.jpg), named for the fog, smoke, fire or sparkles it stands for. The
// client hides it as it hides the markers of the older maps.
[[nodiscard]] bool IsMarkerObject(int serverMap, int type);
} // namespace World::SeasonNineMaps
