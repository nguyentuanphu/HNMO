// The HNMO windows against the answers the server's own writers make (server-answers/*.json): a window which reads
// another name than the server writes would stay empty.

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoGroup2Windows.h"
#include "UI/Hnmo/HnmoGroup3Windows.h"
#include "UI/Hnmo/HnmoGroup5Windows.h"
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
    CHECK(fight.map == "Map 0");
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

TEST_CASE("the missions window sorts the missions by tab and shows progress, streak and coins [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoMissionsWindow::Instance();
    const auto& model = window.ModelForTesting();
    window.ShowTab("daily");
    REQUIRE(Show(window, 0x09, "missions"));
    CHECK_FALSE(model.loading);
    REQUIRE_FALSE(model.rows.empty());
    const std::size_t daily = model.rows.size();
    bool found = false;
    for (const auto& row : model.rows)
    {
        CHECK_FALSE(row.title.empty());
        CHECK_FALSE(row.reward.empty());
        if (row.id != "daily-kill")
            continue;
        found = true;
        CHECK(row.count == "12 / 300");
        CHECK(row.fillWidth == "4%");
        CHECK_FALSE(row.claimable);
        CHECK(row.state == "In progress");
    }
    CHECK(found);
    CHECK(model.resetText.find("Starts again in ") == 0);
    CHECK(model.streakText.find("days in a row") != std::string::npos);
    CHECK_FALSE(model.streakClaimable);
    CHECK(model.days.size() == 30);
    CHECK(model.inviteCode.find("Your code: ") == 0);

    window.ShowTab("weekly");
    CHECK(model.rows.size() + daily == 9);

    window.ShowTab("daily");
    REQUIRE(Show(window, 0x09, "missions-bag-full"));
    CHECK(model.resetText.find("Your bag is full") == 0);
    Language vietnamese(L"Vietnamese");
    REQUIRE(Show(window, 0x09, "missions"));
    CHECK(model.closeLabel == "\xC4\x90\xC3\xB3ng");
}

TEST_CASE("the new-player guide shows its step, where it leads and the waiting starter kit [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoOnboardingWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x0F, "onboarding"));
    CHECK_FALSE(model.loading);
    CHECK(model.running);
    CHECK(model.stepHead.find("Step 1 of ") == 0);
    CHECK_FALSE(model.stepTitle.empty());
    CHECK(model.whereText.find("Potion Girl Amy: ") == 0);
    CHECK(model.whereText.find("(127, 86)") != std::string::npos);
    CHECK(model.countText == "Not yet");
    CHECK(model.hasOwed);
    REQUIRE_FALSE(model.owed.empty());
    CHECK(model.owed[0].line.find("Starter kit: ") == 0);
    REQUIRE(model.hasSteps);
    CHECK(model.steps[0].current);
    CHECK_FALSE(model.steps[1].current);
    CHECK(model.finalText.find("When every step is done: ") == 0);
}

TEST_CASE("the community window shows the event, its answer and the way to link Discord [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoCommunityWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x15, "community"));
    CHECK_FALSE(model.loading);
    CHECK(model.discordDone);
    CHECK_FALSE(model.canLink);
    REQUIRE(model.events.size() == 1);
    CHECK(model.events[0].title == "Party");
    CHECK(model.events[0].status == "Code entered.");
    CHECK(model.events[0].done);
    CHECK_FALSE(model.hasCodeEvents);
    CHECK(model.hintText.find("Code accepted: Party.") == 0);

    REQUIRE(Show(window, 0x15, "community-new-account"));
    CHECK_FALSE(model.discordDone);
    CHECK(model.canLink);
    CHECK(model.discordCode.empty());
    CHECK(model.hasCodeEvents);
    CHECK(model.events[0].status == "Enter the event code below.");
    CHECK(model.hintText.empty());

    const std::uint8_t code[16] = {0xC1, 16, 0xF5, 0x05, 0, 'A', 'B', '1', '2', '3', '4', 0, 0, 0, 0, 10};
    REQUIRE(window.HandleLinkCode(code, sizeof(code)));
    CHECK(model.discordCode == "AB1234");
    CHECK(model.hintText.find("/link AB1234 (valid for 10 minutes)") != std::string::npos);
    CHECK_FALSE(window.HandleLinkCode(code, 15));
}

TEST_CASE("the guild level window shows level, rank, buff and ladder [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoGuildLevelsWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x12, "guild-levels"));
    CHECK(model.inGuild);
    CHECK(model.guildName == "Alpha");
    CHECK(model.levelText == "Level 3");
    CHECK(model.xpText == "Guild XP: 6,500 / 12,000 (level 4)");
    CHECK(model.rankText.find("This week: 6,500 points, rank 1. The week ends in ") == 0);
    CHECK(model.mineText == "Your part this week: 6,500");
    CHECK(model.buffText.find("+2% zen from monsters") != std::string::npos);
    REQUIRE_FALSE(model.ladder.empty());
    CHECK(model.ladder[0].line == "1. Alpha, level 3: 6,500");
    CHECK(model.ladder[0].mine);
    CHECK(model.rewardsText.find("Monday rewards for every member: #1 ") == 0);
}

TEST_CASE("the marriage window shows a proposal, then the couple [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoMarriageWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x37, "marriage-proposal"));
    CHECK(model.on);
    CHECK(model.single);
    CHECK_FALSE(model.married);
    CHECK(model.hasProposal);
    CHECK(model.proposalText == "Proposal from Romeo!");
    CHECK(model.rulesText.find("Requirements: level 100+.") == 0);
    CHECK(model.rulesText.find("Devias Church (210, 23).") != std::string::npos);

    REQUIRE(Show(window, 0x37, "marriage"));
    CHECK(model.married);
    CHECK_FALSE(model.single);
    CHECK_FALSE(model.hasProposal);
    CHECK(model.statusText == "Married to Juliet. Couple title: Eternal Flame");
    CHECK(model.answerText == "Title saved.");
    REQUIRE(model.couples.size() == 1);
    CHECK(model.couples[0].line.find("Eternal Flame") != std::string::npos);
}

TEST_CASE("the quick party window lists the parties and offers Join only where it works [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoPartyOptionsWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x45, "party-options"));
    CHECK(model.on);
    CHECK(model.canPassword);
    CHECK(model.isLeader);
    CHECK_FALSE(model.hasOwnAd);
    CHECK(model.answerText == "Party advertised.");
    CHECK_FALSE(model.spotInput.empty());
    REQUIRE(model.ads.size() == 2);
    for (const auto& ad : model.ads)
        CHECK(ad.canJoin == (ad.leader == "ElfOpen"));
}
