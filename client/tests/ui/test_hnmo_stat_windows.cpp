// The stat point window counts what the server would accept, and the top-up milestones show what it really sends
// (server-answers/topup-milestones.json).

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoStatWindows.h"

#include <utility>
#include <vector>

namespace
{
using namespace mu::ui::hnmo;
using UI::Tests::Answer;
using UI::Tests::AnswerPacket;

struct Language
{
    std::wstring before = GameConfig::GetInstance().GetUILocale();
    explicit Language(const wchar_t* language) { GameConfig::GetInstance().SetUILocale(language); }
    ~Language() { GameConfig::GetInstance().SetUILocale(before); }
};

void Realm(const std::string& json)
{
    const auto packet = AnswerPacket(0x59, json);
    REQUIRE(GameLogic::SeasonNine::ClientState().HandlePacket(packet.data(), static_cast<int32_t>(packet.size())));
}

bool ShowMilestones(const std::string& json)
{
    const auto packet = AnswerPacket(0x31, json);
    return CHnmoTopUpMilestonesWindow::Instance().HandlePacket(packet.data(), packet.size());
}
} // namespace

TEST_CASE("typed stat points are a number between nothing and the free points [ui][hnmo]")
{
    CHECK(TypedPoints("", 500) == 0);
    CHECK(TypedPoints("007", 500) == 7);
    CHECK(TypedPoints("-12a", 500) == 12);
    CHECK(TypedPoints("999999999999", 500) == 500);
    CHECK(TypedPoints("5", 0) == 0);
    CHECK(StatRoom({10, 20, 0, 0, 0}, 0, 100) == 80);
    CHECK(StatRoom({10, 200, 0, 0, 0}, 0, 100) == 0);
}

TEST_CASE("the stat point window never plans more than the free points [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = CHnmoAddStatsWindow::Instance();
    const auto& model = window.ModelForTesting();
    std::vector<std::string> sent;
    window.SetSenderForTesting([&](const std::string& payload) { sent.push_back(payload); });

    window.Show({120, 80, 60, 30, 0}, 1000, false);
    window.ResetDraft();
    REQUIRE(model.rows.size() == 4); // only the Dark Lord has Command
    CHECK(model.pointsText == "Free points: 1,000, left: 1,000");
    CHECK_FALSE(model.canApply);
    window.Apply();
    CHECK(sent.empty());

    window.Add(0, 100);
    window.Type(1, "850");
    window.Add(2, 100); // 50 are left
    CHECK(model.rows[0].change == "120 -> 220");
    CHECK(model.rows[1].amount == "850");
    CHECK(model.rows[2].amount == "50");
    CHECK_FALSE(model.canAdd);
    CHECK(model.canApply);
    window.Type(4, "10");
    window.Type(-1, "10");

    // 700 points were spent elsewhere meanwhile.
    window.Show({120, 780, 60, 30, 0}, 300, false);
    int planned = 0;
    for (const auto& row : model.rows)
        planned += std::stoi(row.amount);
    CHECK(planned <= 300);

    window.ResetDraft();
    window.FillUp(3);
    window.Apply();
    REQUIRE(sent.size() == 1);
    const auto payload = nlohmann::json::parse(sent[0]);
    CHECK(payload == nlohmann::json{{"str", 0}, {"agi", 0}, {"vit", 0}, {"ene", 300}, {"cmd", 0}});
    CHECK_FALSE(model.canApply); // a second click sends nothing
    window.Apply();
    CHECK(sent.size() == 1);

    window.Show({120, 780, 60, 30, 25}, 300, true);
    REQUIRE(model.rows.size() == 5);
    CHECK(model.rows[4].name == "Command");
    window.SetSenderForTesting({});
}

TEST_CASE("the top-up milestones show each step and claim only a reached one [ui][hnmo]")
{
    Language english(L"Eng");
    Realm(R"({"season":"s6","isClassic":false,"cashShop":true})");
    auto& window = CHnmoTopUpMilestonesWindow::Instance();
    const auto& model = window.ModelForTesting();
    std::vector<std::pair<CHnmoTopUpMilestonesWindow::Command, std::string>> sent;
    window.SetSenderForTesting([&](auto command, const std::string& argument) { sent.emplace_back(command, argument); });

    REQUIRE(ShowMilestones(Answer("topup-milestones")));
    CHECK_FALSE(model.loading);
    CHECK_FALSE(model.isOff);
    CHECK(model.totalText == "Confirmed total: 520,000 VND");
    CHECK(model.nextText == "Next milestone: 1,000,000 VND");
    CHECK(model.width == "52%");
    CHECK(model.messageText == "Milestone claimed.");
    REQUIRE(model.rows.size() >= 3);
    CHECK(model.rows[0].claimed);
    CHECK(model.rows[0].state == "Claimed");
    CHECK(model.rows[0].reward == "200 W Coin (C), Item 14:13 x2");
    CHECK(model.rows[1].claimable);
    CHECK_FALSE(model.rows[2].claimable);
    CHECK(model.hasOwed);

    window.Claim(model.rows[0].id);
    window.Claim(model.rows[2].id);
    CHECK(sent.empty());
    window.Claim(model.rows[1].id);
    window.TakeOwed();
    REQUIRE(sent.size() == 2);
    CHECK(sent[0].first == CHnmoTopUpMilestonesWindow::Command::Claim);
    CHECK(sent[0].second == "step-500k");
    CHECK(sent[1].first == CHnmoTopUpMilestonesWindow::Command::TakeOwed);

    // A season without a cash shop names no coins.
    Realm(R"({"season":"s6","isClassic":true,"cashShop":false})");
    REQUIRE(ShowMilestones(Answer("topup-milestones")));
    CHECK(model.rows[0].reward == "Item 14:13 x2");

    REQUIRE(ShowMilestones(R"({"v":1,"enabled":false,"totalVnd":0,"steps":[]})"));
    CHECK(model.isOff);
    window.SetSenderForTesting({});
    GameLogic::SeasonNine::ClientState().Reset();
}
