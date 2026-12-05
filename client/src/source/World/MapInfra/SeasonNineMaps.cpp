#include "World/MapInfra/SeasonNineMaps.h"

#include <algorithm>
#include <initializer_list>

namespace World::SeasonNineMaps
{
namespace
{
bool InRange(int type, int first, int last)
{
    return type >= first && type <= last;
}

bool OneOf(int type, std::initializer_list<int> types)
{
    return std::find(types.begin(), types.end(), type) != types.end();
}
} // namespace

bool IsSeasonNineMap(int serverMap)
{
    return serverMap == 91 || serverMap == 92 || InRange(serverMap, 95, 102);
}

int SharedFilesFolder(int serverMap)
{
    switch (serverMap)
    {
    case 91: // Acheron and Acheron (Arca War)
    case 92:
        return 92;
    case 95: // Debenter and Debenter (Arca War)
    case 96:
        return 96;
    case 97: // Chaos Castle Survival: Chaos Castle's files
        return 19;
    case 98: // Illusion Temple League 1 and 2
    case 99:
        return 99;
    case 100: // Uruk Mountain and Uruk Mountain (Arca War)
    case 101:
        return 101;
    default:
        return 0;
    }
}

bool IsMarkerObject(int serverMap, int type)
{
    switch (serverMap)
    {
    case 91: // Acheron
    case 92:
        return OneOf(type, {38, 54, 55, 56, 57, 69, 80});
    case 95: // Debenter
    case 96:
        return InRange(type, 56, 67);
    case 97: // Chaos Castle Survival (Chaos Castle's files: its cloud boxes)
        return InRange(type, 6, 12);
    case 98: // Illusion Temple League
    case 99:
        return InRange(type, 70, 79);
    case 100: // Uruk Mountain
    case 101:
        return type == 27 || InRange(type, 87, 94) || type == 105 || type == 106;
    default:
        return false;
    }
}
} // namespace World::SeasonNineMaps
