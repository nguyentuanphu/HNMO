// The HNMO windows against the answers the server's own writers make (server-answers/*.json): a window which reads
// another name than the server writes would stay empty.

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoGroup2Windows.h"
#include "UI/Hnmo/HnmoGroup3Windows.h"
#include "UI/Hnmo/HnmoGroup4Windows.h"
#include "UI/Hnmo/HnmoGroup5Windows.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"
#include "UI/Hnmo/HnmoMoneyAnswer.h"
#include "UI/Hnmo/HnmoRankingWindow.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoStatWindows.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/Hnmo/HnmoWindowList.h"

namespace
{
using UI::Tests::Answer;
using UI::Tests::AnswerPacket;

struct Language
{
    std::wstring before = GameConfig::GetInstance().GetUILocale();
    explicit Language(const wchar_t* language) { GameConfig::GetInstance().SetUILocale(language); }
    ~Language() { GameConfig::GetInstance().SetUILocale(before); }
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
    Language vietnamese(L"vi");
    REQUIRE(Show(window, 0x33, "timetable"));
    CHECK(model.rows[0].name == "Quai Vang");

    REQUIRE(Show(window, 0x33, "timetable-off"));
    CHECK(model.isEmpty);
    CHECK(model.emptyLabel.find("t\xE1\xBA\xAFt") != std::string::npos); // switched off
    CHECK(model.emptyLabel.find("M\xC3\xA1y ch\xE1\xBB\xA7") == std::string::npos);
    CHECK(model.emptyLabel.find("m\xC3\xA1y ch\xE1\xBB\xA7") == std::string::npos);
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
    Language vietnamese(L"vi");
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

TEST_CASE("a reward's item is named as in the bag, not by the server's English name [ui][hnmo]")
{
    Language english(L"en");
    std::vector<ITEM_ATTRIBUTE> items(MAX_ITEM);
    struct Restore
    {
        ITEM_ATTRIBUTE* before = ItemAttribute;
        ~Restore() { ItemAttribute = before; }
    } restore;
    ItemAttribute = items.data();
    wcscpy_s(items[14 * MAX_ITEM_INDEX + 13].Name, L"Ng\u1ECDc \u01AF\u1EDBc Nguy\u1EC7n");
    const auto known = nlohmann::json::parse(R"({"group":14,"number":13,"level":0,"count":2,"name":"Jewel of Bless"})");
    CHECK(mu::ui::hnmo::ItemLine(known) == "Ng\xE1\xBB\x8D" "c \xC6\xAF\xE1\xBB\x9B" "c Nguy\xE1\xBB\x87n x2");
    // An item this client doesn't know keeps the server's name.
    const auto unknown = nlohmann::json::parse(R"({"group":14,"number":500,"count":1,"name":"Host's Medal"})");
    CHECK(mu::ui::hnmo::ItemLine(unknown) == "Host's Medal x1");
}

TEST_CASE("without a cash shop the windows promise no coins [ui][hnmo]")
{
    Language english(L"en");
    struct Realm
    {
        Realm()
        {
            const std::string json = R"({"season":"classic","isClassic":true,"cashShop":false})";
            const auto packet = AnswerPacket(0x59, json);
            REQUIRE(GameLogic::SeasonNine::ClientState().HandlePacket(packet.data(), static_cast<int32_t>(packet.size())));
        }
        ~Realm() { GameLogic::SeasonNine::ClientState().Reset(); }
    } classic;
    REQUIRE_FALSE(GameLogic::SeasonNine::ClientState().CashShopEnabled());

    auto& guild = mu::ui::hnmo::CHnmoGuildLevelsWindow::Instance();
    REQUIRE(Show(guild, 0x12, "guild-levels"));
    CHECK(guild.ModelForTesting().rewardsText.empty()); // these ranks give coins only

    auto& lucky = mu::ui::hnmo::CHnmoLuckyNumberWindow::Instance();
    REQUIRE(Show(lucky, 0x35, "lucky-number"));
    REQUIRE(lucky.ModelForTesting().prizes.size() == 2);
    for (const auto& prize : lucky.ModelForTesting().prizes)
    {
        CHECK(prize.line.find("Jewel of Bless") != std::string::npos);
        CHECK(prize.line.find("Coin") == std::string::npos);
        CHECK(prize.line.find("Goblin") == std::string::npos);
    }

    auto& missions = mu::ui::hnmo::CHnmoMissionsWindow::Instance();
    REQUIRE(Show(missions, 0x09, "missions"));
    CHECK(missions.ModelForTesting().coinsLabel == "Streak");
    CHECK(missions.ModelForTesting().earnedHead.empty());

    auto& codes = mu::ui::hnmo::CHnmoGiftCodesWindow::Instance();
    REQUIRE(Show(codes, 0x1B, "gift-codes"));
    CHECK(codes.ModelForTesting().introText.find("coin") == std::string::npos);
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

TEST_CASE("the gift code window shows the accepted code, a wrong one and the last codes [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoGiftCodesWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x1B, "gift-codes"));
    CHECK(model.resultOk);
    CHECK(model.resultText.find("Gift code PUBLIC accepted: ") == 0);
    CHECK_FALSE(model.hasOwed);
    REQUIRE(model.hasRecent);
    CHECK(model.recent[0].line.find("PUBLIC - ") == 0);
    CHECK(model.recent[0].line.find("AnnKnight") != std::string::npos);

    REQUIRE(Show(window, 0x1B, "gift-codes-wrong"));
    CHECK_FALSE(model.resultOk);
    CHECK(model.resultText.find("That gift code doesn't exist (") == 0);

    REQUIRE(Show(window, 0x1B, "gift-codes-without-coins"));
    CHECK(model.resultOk);
    CHECK(model.resultText.find("Coins aren't available right now") != std::string::npos);

    REQUIRE(Show(window, 0x1B, "gift-codes-coins-only"));
    CHECK_FALSE(model.resultOk);
    CHECK(model.resultText.find("This gift code gives only coins") == 0);
}

TEST_CASE("the season plan shows each stage, what it needs and whether it is open [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoSeasonPlanWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x3F, "season-plan"));
    CHECK_FALSE(model.loading);
    REQUIRE(model.rows.size() == 4);
    CHECK(model.rows[0].title == "Launch");
    CHECK(model.rows[0].open);
    CHECK(model.rows[0].state == "Open");
    CHECK(model.rows[1].needs == "players of level 400: 2/2");
    CHECK(model.rows[2].needs == "Boss red-dragon: 1/1");
    CHECK_FALSE(model.rows[3].open);
    CHECK(model.rows[3].state == "Locked");
    CHECK(model.rows[3].needs.find("from ") == 0);
}

TEST_CASE("the news window shows the newest post and tells it once in the chat [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoNewsWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x2A, "news"));
    REQUIRE(model.rows.size() == 1);
    CHECK(model.rows[0].title == "Weekend Double EXP");
    CHECK(model.rows[0].body.find("Starts 20:00 Sydney.") == 0);
    CHECK(window.TakeNotice() == "[News] Weekend Double EXP - Starts 20:00 Sydney. Have fun!");
    CHECK(window.TakeNotice().empty());
}

TEST_CASE("the bug report window shows the kinds, the reports left and the player's own [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoBugReportWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x55, "bug-report"));
    CHECK(model.on);
    CHECK(model.canSend);
    CHECK(model.categories.size() == 7);
    CHECK_FALSE(model.statusText.empty());
    CHECK(model.leftText.find("You can send 4 more today") == 0);
    REQUIRE(model.mine.size() == 1);
    CHECK(model.mine[0].title == "B1 - 24/12/2026 20:15 - Skill - waiting");
    CHECK(model.mine[0].text == "Twisting Slash has no effect");

    const std::string off = R"({"off":true,"message":"Bug reports are off on this server."})";
    const auto packet = AnswerPacket(0x55, off);
    REQUIRE(window.HandlePacket(packet.data(), packet.size()));
    CHECK_FALSE(model.on);
    CHECK(model.statusText == "Bug reports are off on this server.");
}

TEST_CASE("a bug report is sent as the fields the server reads [ui][hnmo]")
{
    const auto sent = nlohmann::json::parse(mu::ui::hnmo::BugReportPayload("skill", "L\xE1\xBB\x97i \"x\"", "desktop game"));
    CHECK(sent["category"] == "skill");
    CHECK(sent["text"] == "L\xE1\xBB\x97i \"x\"");
    CHECK(sent["info"] == "desktop game");
    CHECK(nlohmann::json::parse(mu::ui::hnmo::BugReportPayload("cheating", "x", "desktop game"))["info"] == "");
}

TEST_CASE("the Arena window offers what can be joined or left [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = mu::ui::hnmo::CHnmoArenaWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(window, 0x53, "arena-waiting"));
    CHECK_FALSE(model.loading);
    CHECK_FALSE(model.answerText.empty());
    CHECK(model.travelText.find("To go home") == 0);
    REQUIRE(model.sections.size() == 4);
    const auto& war = model.sections[0];
    CHECK(war.head == "Guild war");
    CHECK(war.status.find("Next: Sat 20:00 server time (in 2:05).") == 0);
    CHECK(war.action == 9);
    const auto& royale = model.sections[1];
    CHECK(royale.status.find("Next match: 22:00 server time (in 1:05). Signed up: 1 ") == 0);
    CHECK(royale.action == 8);
    CHECK(royale.enabled);
    CHECK(model.sections[2].action == 6);
    CHECK(model.sections[2].button == "Leave the team queue (1 waiting)");
    CHECK(model.sections[3].action == 3);
    CHECK(model.sections[3].rules.find("Rating 1000 - 0 wins") == 0);

    REQUIRE(Show(window, 0x53, "arena-fighting"));
    REQUIRE(model.sections.size() == 3);
    CHECK(model.sections[0].status.find("6 left - zone (130, 120) radius 60") == 0);
    CHECK(model.sections[0].button.empty());
    CHECK(model.sections[1].head == "Team battle 3v3");
    CHECK(model.sections[1].status == "Red 0 : 0 Blue - 2:05 - you: Red");
    CHECK(model.sections[1].button.empty());
    REQUIRE(model.sections[1].lines.size() == 2);
    CHECK(model.sections[1].lines[0].line == "Red: Fighter0 (0), Fighter1 (0), Fighter2 (0)");

    REQUIRE(Show(window, 0x53, "arena-home"));
    CHECK(model.travelText.find("To fight") == 0);
    REQUIRE(model.sections.size() == 1);
    CHECK(model.sections[0].rules.find("You have 30 Arena points") == 0);
    CHECK(model.sections[0].button.empty());
    CHECK(model.sections[0].lines.empty()); // the items have their own rows with a button

    {
        Language vietnamese(L"vi");
        REQUIRE(Show(window, 0x53, "arena-waiting"));
        CHECK(model.introText.find("server nhà") != std::string::npos);
        CHECK(model.introText.find("máy chủ nhà") == std::string::npos);
        CHECK(model.travelText.find("server") != std::string::npos);
        CHECK(model.travelText.find("m\xC3\xA1y ch\xE1\xBB\xA7") == std::string::npos);
        REQUIRE(model.sections.size() == 4);
        const auto& warVi = model.sections[0];
        CHECK(warVi.head == "Bang chiến");
        CHECK(warVi.rules.find("Thung lũng Loren, Thứ Bảy, Chủ Nhật lúc 21:00") == 0);
        CHECK(warVi.rules.find("Sat") == std::string::npos);
        CHECK(warVi.rules.find("Sun") == std::string::npos);
        CHECK(warVi.status.find("Lần tới: Thứ Bảy 20:00") == 0);
        CHECK(warVi.status.find("Sat") == std::string::npos);

        auto custom = nlohmann::json::parse(Answer("arena-waiting"));
        custom["guildWar"]["days"] = "Saturday";
        const auto packet = AnswerPacket(0x53, custom.dump());
        REQUIRE(window.HandlePacket(packet.data(), packet.size()));
        CHECK(model.sections[0].rules.find("Thung lũng Loren, Thứ Bảy lúc 21:00") == 0);
        CHECK(model.sections[0].rules.find("Saturday") == std::string::npos);

        REQUIRE(Show(window, 0x53, "arena-home"));
        CHECK(model.travelText.find("server") != std::string::npos);
        CHECK(model.travelText.find("m\xC3\xA1y ch\xE1\xBB\xA7") == std::string::npos);
    }
}

TEST_CASE("session reset clears community, marriage and party options state [ui][hnmo]")
{
    Language english(L"Eng");
    auto& community = mu::ui::hnmo::CHnmoCommunityWindow::Instance();
    REQUIRE(Show(community, 0x15, "community-new-account"));
    const std::uint8_t code[16] = {0xC1, 16, 0xF5, 0x05, 0, 'A', 'B', '1', '2', '3', '4', 0, 0, 0, 0, 10};
    REQUIRE(community.HandleLinkCode(code, sizeof(code)));
    CHECK_FALSE(community.ModelForTesting().loading);
    CHECK(community.ModelForTesting().discordCode == "AB1234");
    CHECK_FALSE(community.ModelForTesting().events.empty());

    auto& marriage = mu::ui::hnmo::CHnmoMarriageWindow::Instance();
    REQUIRE(Show(marriage, 0x37, "marriage"));
    CHECK_FALSE(marriage.ModelForTesting().loading);
    CHECK(marriage.ModelForTesting().on);
    CHECK(marriage.ModelForTesting().titleInput == "Eternal Flame");
    CHECK_FALSE(marriage.ModelForTesting().couples.empty());

    auto& party = mu::ui::hnmo::CHnmoPartyOptionsWindow::Instance();
    REQUIRE(Show(party, 0x45, "party-options"));
    CHECK_FALSE(party.ModelForTesting().loading);
    CHECK(party.ModelForTesting().on);
    CHECK_FALSE(party.ModelForTesting().spotInput.empty());
    CHECK_FALSE(party.ModelForTesting().ads.empty());

    mu::ui::hnmo::ResetHnmoSessions();

    CHECK(community.ModelForTesting().loading);
    CHECK(community.ModelForTesting().discordCode.empty());
    CHECK(community.ModelForTesting().hintText.empty());
    CHECK(community.ModelForTesting().events.empty());
    CHECK(community.ModelForTesting().owed.empty());
    CHECK(marriage.ModelForTesting().loading);
    CHECK_FALSE(marriage.ModelForTesting().on);
    CHECK(marriage.ModelForTesting().titleInput.empty());
    CHECK(marriage.ModelForTesting().couples.empty());
    CHECK(party.ModelForTesting().loading);
    CHECK_FALSE(party.ModelForTesting().on);
    CHECK(party.ModelForTesting().spotInput.empty());
    CHECK(party.ModelForTesting().ads.empty());

    REQUIRE(Show(community, 0x15, "community-new-account"));
    CHECK(community.ModelForTesting().discordCode.empty());
}

TEST_CASE("disabled HNMO window notices use server wording in Vietnamese [ui][hnmo]")
{
    Language vietnamese(L"vi");
    const auto checkNoOldWording = [](const std::string& text) {
        CAPTURE(text);
        CHECK_FALSE(text.empty());
        CHECK(text.find("m\xC3\xA1y ch\xE1\xBB\xA7") == std::string::npos);
        CHECK(text.find("M\xC3\xA1y ch\xE1\xBB\xA7") == std::string::npos);
    };

    const auto showRaw = [](auto& window, std::uint8_t subCode, const std::string& json) {
        const auto packet = AnswerPacket(subCode, json);
        REQUIRE(window.HandlePacket(packet.data(), packet.size()));
    };

    auto& community = mu::ui::hnmo::CHnmoCommunityWindow::Instance();
    showRaw(community, 0x15, R"({"discord":{"on":false},"zalo":{"on":false},"events":[]})");
    checkNoOldWording(community.ModelForTesting().offLabel);
    const std::uint8_t unavailable[16] = {0xC1, 16, 0xF5, 0x05, 1, 0};
    REQUIRE(community.HandleLinkCode(unavailable, sizeof(unavailable)));
    checkNoOldWording(community.ModelForTesting().hintText);

    auto& marriage = mu::ui::hnmo::CHnmoMarriageWindow::Instance();
    showRaw(marriage, 0x37, R"({"enabled":false})");
    checkNoOldWording(marriage.ModelForTesting().answerText);

    auto& lucky = mu::ui::hnmo::CHnmoLuckyNumberWindow::Instance();
    showRaw(lucky, 0x35, R"({"enabled":false})");
    checkNoOldWording(lucky.ModelForTesting().offLabel);

    auto& ranking = mu::ui::hnmo::CHnmoRankingWindow::Instance();
    showRaw(ranking, 0x47, R"({"enableRankings":false})");
    checkNoOldWording(ranking.ModelForTesting().offLabel);

    auto& milestones = mu::ui::hnmo::CHnmoTopUpMilestonesWindow::Instance();
    showRaw(milestones, 0x31, R"({"v":1,"enabled":false,"totalVnd":0,"steps":[]})");
    checkNoOldWording(milestones.ModelForTesting().offLabel);

    auto& mountChain = mu::ui::hnmo::CHnmoMountChainWindow::Instance();
    showRaw(mountChain, 0x43, R"({"enabled":false})");
    checkNoOldWording(mountChain.ModelForTesting().offLabel);

    auto& jewelBank = mu::ui::hnmo::CHnmoJewelBankWindow::Instance();
    REQUIRE(Show(jewelBank, 0x3B, "jewel-bank-off"));
    checkNoOldWording(jewelBank.ModelForTesting().offLabel);

    auto& market = mu::ui::hnmo::CHnmoMarketWindow::Instance();
    REQUIRE(Show(market, 0x39, "market-off"));
    checkNoOldWording(market.ModelForTesting().offLabel);

    auto& escrow = mu::ui::hnmo::CHnmoEscrowWindow::Instance();
    showRaw(escrow, 0x4D, R"({"enabled":false})");
    checkNoOldWording(escrow.ModelForTesting().offLabel);

    auto& leftovers = mu::ui::hnmo::CHnmoLeftoversWindow::Instance();
    showRaw(leftovers, 0x41, R"({"enabled":false})");
    checkNoOldWording(leftovers.ModelForTesting().offLabel);

    checkNoOldWording(mu::ui::hnmo::UnreadableAnswer());
}
