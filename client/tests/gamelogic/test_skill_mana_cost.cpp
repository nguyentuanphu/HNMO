// Tests of the mana a master skill costs at its level: the client shows and checks what the server charges.

#include "doctest.h"

#include "GameLogic/Skills/SkillManaCost.h"

using GameLogic::Skills::MasterSkillManaCost;
using GameLogic::Skills::MasterSkillManaRate;

TEST_CASE("a skill at level 0 costs its base mana [gamelogic][skills]")
{
    CHECK(MasterSkillManaCost(126, 0) == 126);
    CHECK(MasterSkillManaCost(110, 0) == 110);
    CHECK(MasterSkillManaRate(0) == 0.f);
}

TEST_CASE("a level 20 strengthener costs what the server took in the live hotbar pass [gamelogic][skills]")
{
    // i174, Season 9: the mana bar dropped 144 for Blind Strengthener (126 in the data) and 126 for Blood Howling
    // Strengthener (110), both learned at level 20.
    CHECK(MasterSkillManaCost(126, 20) == 144);
    CHECK(MasterSkillManaCost(110, 20) == 126);
}

TEST_CASE("the mana rate follows the server's formula at every level [gamelogic][skills]")
{
    // Values of the server's MasterSkillExtensions.CalculateManaRateValue and AttackableExtensions.GetRequiredValue,
    // computed with its float arithmetic.
    struct Case
    {
        int baseMana;
        int level;
        int cost;
    };
    constexpr Case cases[] = {
        {126, 1, 130}, {126, 5, 135}, {126, 10, 140}, {126, 15, 143}, {126, 19, 144},
        {87, 1, 89},   {87, 10, 97},  {87, 20, 100},  {198, 20, 227}, {525, 20, 603},
        {24, 1, 24},   {24, 20, 27},  {70, 20, 80},
    };
    for (const Case& c : cases)
    {
        CAPTURE(c.baseMana);
        CAPTURE(c.level);
        CHECK(MasterSkillManaCost(c.baseMana, c.level) == c.cost);
    }
    CHECK(MasterSkillManaRate(20) == doctest::Approx(0.15024f).epsilon(0.0001));
}

TEST_CASE("levels outside 1-20 add nothing, as on the server [gamelogic][skills]")
{
    CHECK(MasterSkillManaCost(126, 21) == 126);
    CHECK(MasterSkillManaCost(126, -1) == 126);
}

TEST_CASE("ApplyManaUsageReduction matches server reduction for skill 346 and edge cases [gamelogic][skills]")
{
    using GameLogic::Skills::ApplyManaUsageReduction;
    const int level20 = MasterSkillManaCost(87, 20);
    CHECK(level20 == 100);
    CHECK(ApplyManaUsageReduction(level20, 0.f) == 100);
    CHECK(ApplyManaUsageReduction(level20, -10.f) == 100);
    CHECK(ApplyManaUsageReduction(level20, 52.f) == 48);
    CHECK(ApplyManaUsageReduction(level20, 100.f) == 0);
    CHECK(ApplyManaUsageReduction(level20, 150.f) == 0);
}
