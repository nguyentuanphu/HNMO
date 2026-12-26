#pragma once

// The value of a seed sphere's option at a sphere level, as the server gives it. The game's file (socketitem_*.bmd) has
// one list for every season, but the seasons differ in three options:
//   Shield protection, sphere level 5:  20 %, Season 9 30 % (the file says 30)
//   Maximum AG:                         25 to 50 (as the file), Season 9 50 to 130
//   AG recovery:                        3 to 15 (as the file), Season 9 5 to 13
// The server's numbers: SocketSystem.cs and SeasonNineSocketOptionsUpdatePlugIn.cs.
namespace GameLogic::Items
{
[[nodiscard]] constexpr int SocketOptionValue(bool isSeasonNine, int option, int sphereLevel, int valueOfFile)
{
    constexpr int ShieldProtection = 12, MaximumAg = 25, AgRecovery = 26;
    constexpr int SeasonNineMaximumAg[] = {50, 70, 90, 110, 130};
    constexpr int SeasonNineAgRecovery[] = {5, 7, 9, 11, 13};
    if (sphereLevel < 1 || sphereLevel > 5)
    {
        return valueOfFile;
    }

    if (option == ShieldProtection && sphereLevel == 5)
    {
        return isSeasonNine ? 30 : 20;
    }

    if (isSeasonNine && option == MaximumAg)
    {
        return SeasonNineMaximumAg[sphereLevel - 1];
    }

    return isSeasonNine && option == AgRecovery ? SeasonNineAgRecovery[sphereLevel - 1] : valueOfFile;
}
}
