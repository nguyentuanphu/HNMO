// The HNMO windows against the answers the server's own writers make (server-answers/*.json): a window which reads
// another name than the server writes would stay empty.

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoGroup3Windows.h"
#include "UI/Hnmo/HnmoWindowCommon.h"

namespace
{
using UI::Tests::Answer;
using UI::Tests::AnswerPacket;

struct Language
{
    std::wstring before = GameConfig::GetInstance().GetLanguageSelection();
    explicit Language(const wchar_t* language) { GameConfig::GetInstance().SetLanguageSelection(language); }
    ~Language() { GameConfig::GetInstance().SetLanguageSelection(before); }
};

template <typename Window>
bool Show(Window& window, std::uint8_t subCode, const std::string& name)
{
    const auto packet = AnswerPacket(subCode, Answer(name));
    return window.HandlePacket(packet.data(), packet.size());
}
} // namespace

TEST_CASE("numbers and times of the HNMO windows [ui][hnmo]")
{
    using namespace mu::ui::hnmo;
    Language english(L"Eng");
    CHECK(Grouped(0) == "0");
    CHECK(Grouped(999) == "999");
    CHECK(Grouped(1234567) == "1,234,567");
    CHECK(Grouped(-1234) == "-1,234");
    CHECK(TimeLeft(-5) == "0m");
    CHECK(TimeLeft(1) == "1m");
    CHECK(TimeLeft(185 * 60000) == "3h 5m");
    CHECK(TimeLeft(51LL * 3600000) == "2d 3h");
    CHECK(LocalTimeOf(0).empty());
    CHECK(LocalTimeOf(1794821700000).size() == 16);
}

TEST_CASE("the timetable shows the server's events, the open one first [ui][hnmo]")
{
    auto& window = mu::ui::hnmo::CHnmoTimetableWindow::Instance();
    const auto& model = window.ModelForTesting();
    {
        Language english(L"Eng");
        REQUIRE(Show(window, 0x33, "timetable"));
        CHECK_FALSE(model.loading);
        CHECK_FALSE(model.isEmpty);
        REQUIRE(model.rows.size() == 3);
        CHECK(model.rows[0].name == "Golden Invasion");
        CHECK(model.rows[0].active);
        CHECK(model.rows[0].status == "Open, 15m left");
        CHECK(model.rows[0].maps == "Map: Lorencia");
        CHECK(model.rows[0].drops == "Drops: Boxes of Kundun");
        CHECK(model.rows[1].name == "Blood Castle");
        CHECK_FALSE(model.rows[1].active);
        CHECK(model.rows[1].status == "In 25m");
        CHECK(model.rows[1].time.find("Next: ") == 0);
    }
    Language vietnamese(L"Vietnamese");
    REQUIRE(Show(window, 0x33, "timetable"));
    CHECK(model.rows[0].name == "Quai Vang");

    REQUIRE(Show(window, 0x33, "timetable-off"));
    CHECK(model.isEmpty);
    CHECK(model.emptyLabel.find("t\xE1\xBA\xAFt") != std::string::npos); // switched off
}

TEST_CASE("the world boss window shows the fight, the next spawn and the waiting rewards [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoWorldBossWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x0C, "world-bosses"));
    CHECK_FALSE(model.loading);
    REQUIRE(model.rows.size() == 3);

    CHECK_FALSE(model.rows[0].alive);
    CHECK(model.rows[0].status.find("Next: in ") == 0);
    CHECK_FALSE(model.rows[0].when.empty());

    const auto& fight = model.rows[1];
    CHECK(fight.alive);
    CHECK(fight.map == "Map 2");
    CHECK(fight.status.find("On the map now at 120, 45: leaves in ") == 0);
    CHECK(fight.mine == "Your damage: 12,000 (rank 2 of 2)");
    REQUIRE(fight.top.size() == 2);
    CHECK(fight.top[0].line == "1. B - 28,000");

    CHECK(model.hasOwed);
    REQUIRE(model.owed.size() == 2);
    CHECK(model.owed[0].line.find("Rank 1") != std::string::npos);
    CHECK(model.pointsText.find("Boss-hunt points this week: 10 (rank 1).") == 0);
    CHECK(model.hintText.find("Rewards go by the damage") == 0);

    REQUIRE(Show(window, 0x0C, "world-bosses-bag-full"));
    CHECK(model.hintText.find("Your bag is full") == 0);
}

TEST_CASE("the top races window shows the race, the player's rank and the prizes [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoTopRacesWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x18, "top-races"));
    CHECK_FALSE(model.loading);
    REQUIRE(model.rows.size() == 1);
    const auto& race = model.rows[0];
    CHECK(race.title == "weekly");
    CHECK(race.about == "Monsters defeated - weekly - all classes");
    CHECK(race.time.find("Ends in ") == 0);
    CHECK(race.mine == "Your rank: 1 (4 monsters)");
    REQUIRE(race.top.size() == 1);
    CHECK(race.top[0].line == "1. Ann - 4 monsters");
    REQUIRE(race.prizes.size() == 1);
    CHECK(race.prizes[0].line.find("Ranks 1-3: 1,000,000 Zen") == 0);
}

TEST_CASE("the lucky number window shows the draw and picks only a number that was typed [ui][hnmo]")
{
    using mu::ui::hnmo::CHnmoLuckyNumberWindow;
    Language english(L"Eng");
    auto& window = CHnmoLuckyNumberWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x35, "lucky-number"));
    CHECK_FALSE(model.loading);
    CHECK_FALSE(model.isOff);
    CHECK_FALSE(model.canPick); // the one pick of the day is made
    CHECK(model.roundText.find("Next draw in 23h 55m") == 0);
    CHECK(model.poolText == "Numbers 0 to 99.");
    CHECK(model.myPicksText == "Your picks (1 of 1): 7");
    CHECK(model.statusText == "You picked 7.");
    CHECK(model.prizes.size() == 2);
    REQUIRE(model.owed.size() == 1);
    CHECK(model.owed[0].line == "Jewel of Bless x2 (2026-11-16)");
    REQUIRE(model.draws.size() == 1);
    CHECK(model.draws[0].line == "2026-11-16: 42 - ExactHero, LastHero");

    CHECK(CHnmoLuckyNumberWindow::PickOf("7", 0, 99) == 7);
    CHECK(CHnmoLuckyNumberWindow::PickOf("0", 0, 99) == 0);
    CHECK(CHnmoLuckyNumberWindow::PickOf("", 0, 99) == -1);
    CHECK(CHnmoLuckyNumberWindow::PickOf("x", 0, 99) == -1);
    CHECK(CHnmoLuckyNumberWindow::PickOf("7x", 0, 99) == -1);
    CHECK(CHnmoLuckyNumberWindow::PickOf("-1", 0, 99) == -1);
    CHECK(CHnmoLuckyNumberWindow::PickOf("100", 0, 99) == -1);
    CHECK(CHnmoLuckyNumberWindow::PickOf("99999999999", 0, 99) == -1);
    CHECK(CHnmoLuckyNumberWindow::PickOf("0", 0, -1) == -1); // no answer from the server yet
}
