// Numbers the client shows and the server calculates with; client/web/tests/class-combat-rates.test.mjs compares the
// class formulas of both clients with the server's sources.

#include "stdafx.h"

#include "doctest.h"

#include "GameLogic/Combat/ClassCombatRates.h"
#include "GameLogic/Items/FruitChance.h"
#include "GameLogic/Skills/SkillDistances.h"

TEST_CASE("A fruit works as often as the server rolls it [gamelogic]")
{
    using GameLogic::Items::FruitChance;
    CHECK(FruitChance(10, 127) == 100);
    CHECK(FruitChance(12, 127) == 90);
    CHECK(FruitChance(23, 127) == 80);
    CHECK(FruitChance(49, 127) == 70);
    CHECK(FruitChance(74, 127) == 60);
    CHECK(FruitChance(112, 127) == 50);
    CHECK(FruitChance(11, 0) == 50);
}

TEST_CASE("Cometfall reaches 6 cells, in Classic 3 [gamelogic]")
{
    using GameLogic::Skills::SkillDistance;
    CHECK(SkillDistance(AT_SKILL_BLAST, 3, false) == 6);
    CHECK(SkillDistance(AT_SKILL_BLAST_STR_MG, 3, false) == 6);
    CHECK(SkillDistance(AT_SKILL_BLAST, 3, true) == 3);
    CHECK(SkillDistance(AT_SKILL_POISON, 6, false) == 6);
}

TEST_CASE("The attack rate counts above 65535 [gamelogic]")
{
    using GameLogic::Combat::BaseAttackRate;
    CHECK(BaseAttackRate(CLASS_DARK_LORD, 600, 400, 32000, 1000) == 99200);
    CHECK(BaseAttackRate(CLASS_RAGEFIGHTER, 100, 60, 40, 0) == 360);
}
