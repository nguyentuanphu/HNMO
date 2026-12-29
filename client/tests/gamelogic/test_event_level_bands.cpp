// Tests of the level bands of Blood Castle and Devil Square. The numbers themselves are compared with the
// server's data by its EventLevelBandsOfTheClientsTest.

#include "doctest.h"

#include "GameLogic/Events/EventLevelBands.h"

using GameLogic::Events::BandedEvent;
using GameLogic::Events::BandOfLevel;
using GameLogic::Events::EntryOfHero;
using GameLogic::Events::LevelBands;

TEST_CASE("Classic has six castles and four squares, the last one up to level 350 [gamelogic][events]")
{
    for (const bool startsHigher : {false, true})
    {
        const auto castles = LevelBands(BandedEvent::BloodCastle, startsHigher, true);
        const auto squares = LevelBands(BandedEvent::DevilSquare, startsHigher, true);
        CHECK(castles.size() == 6);
        CHECK(squares.size() == 4);
        CHECK(BandOfLevel(castles, 350) == 5);
        CHECK(BandOfLevel(squares, 281) == 3);
        CHECK(BandOfLevel(squares, 350) == 3);
    }
}

TEST_CASE("the other seasons keep their seven castles and six squares [gamelogic][events]")
{
    CHECK(BandOfLevel(LevelBands(BandedEvent::BloodCastle, false, false), 400) == 6);
    CHECK(BandOfLevel(LevelBands(BandedEvent::DevilSquare, false, false), 281) == 4);
    CHECK(BandOfLevel(LevelBands(BandedEvent::DevilSquare, true, false), 311) == 5);
    CHECK(BandOfLevel(LevelBands(BandedEvent::BloodCastle, false, false), 5) == 0);
}

TEST_CASE("a third class goes by its present level after a reset [gamelogic][events]")
{
    const auto castles = LevelBands(BandedEvent::BloodCastle, false, false);
    CHECK(EntryOfHero(castles, 400, true) == 7);
    CHECK(EntryOfHero(castles, 331, true) == 7);
    CHECK(EntryOfHero(castles, 330, true) == 5);
    CHECK(EntryOfHero(castles, 20, true) == 0);
    CHECK(EntryOfHero(castles, 400, false) == 6);

    const auto squares = LevelBands(BandedEvent::DevilSquare, true, false);
    CHECK(EntryOfHero(squares, 311, true) == 6);
    CHECK(EntryOfHero(squares, 310, true) == 4);
}
