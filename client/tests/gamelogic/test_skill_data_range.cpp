// Tests of which skill numbers from the server the client has data for (SkillAttribute's MAX_SKILLS entries).

#include "doctest.h"

#include "GameLogic/Skills/SkillDataRange.h"

using GameLogic::Skills::HasClientSkillData;

namespace
{
constexpr int SkillCount = 650; // MAX_SKILLS, _define.h
} // namespace

TEST_CASE("skills inside the client's skill table have data [gamelogic][skills]")
{
    CHECK(HasClientSkillData(0, SkillCount)); // the empty slot
    CHECK(HasClientSkillData(76, SkillCount));
    CHECK(HasClientSkillData(463, SkillCount));
    CHECK(HasClientSkillData(567, SkillCount));
    CHECK(HasClientSkillData(649, SkillCount));
}

TEST_CASE("the server's skills from 700 up have no client data [gamelogic][skills]")
{
    // i174: the Rage Fighter's Dragon Fist, Whirl Kicks and Iron Body (724-726) and the Summoner's 720-723 drew as
    // white or grey cells with no tooltip.
    CHECK_FALSE(HasClientSkillData(650, SkillCount));
    for (int skill = 700; skill <= 727; ++skill)
    {
        CAPTURE(skill);
        CHECK_FALSE(HasClientSkillData(skill, SkillCount));
    }
    CHECK_FALSE(HasClientSkillData(-1, SkillCount));
    CHECK_FALSE(HasClientSkillData(65535, SkillCount));
}
