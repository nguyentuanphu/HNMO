#pragma once

#include "Core/Globals/_enum.h"

namespace GameLogic::Skills
{
/// The range of a skill in cells. The data file says 3 for Cometfall, the server lets it reach 6, except in Classic.
[[nodiscard]] constexpr int SkillDistance(int skill, int distanceInData, bool isClassic) noexcept
{
    constexpr int kCometfallDistance = 6;
    const bool isCometfall = skill == AT_SKILL_BLAST || skill == AT_SKILL_BLAST_STR || skill == AT_SKILL_BLAST_STR_MG;
    return isCometfall && !isClassic ? kCometfallDistance : distanceInData;
}
} // namespace GameLogic::Skills
