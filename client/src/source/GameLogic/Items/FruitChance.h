#pragma once

namespace GameLogic::Items
{
/// The chance in percent that a fruit works, as the server rolls it (FruitConsumeHandlerPlugIn): the first ten points always.
[[nodiscard]] constexpr int FruitChance(int usedPoints, int maximumPoints)
{
    if (usedPoints <= 10)
        return 100;

    const int beyond = (usedPoints - 10) * 10;
    if (beyond < maximumPoints)
        return 90;
    if (beyond < maximumPoints * 3)
        return 80;
    if (beyond < maximumPoints * 5)
        return 70;
    return beyond < maximumPoints * 8 ? 60 : 50;
}
} // namespace GameLogic::Items
