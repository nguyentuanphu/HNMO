// The rankings window shows what the server really sends (server-answers/rankings.json).

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoRankingWindow.h"

namespace
{
using mu::ui::hnmo::CHnmoRankingWindow;
using UI::Tests::Answer;
using UI::Tests::AnswerPacket;

struct Language
{
    std::wstring before = GameConfig::GetInstance().GetUILocale();
    explicit Language(const wchar_t* language) { GameConfig::GetInstance().SetUILocale(language); }
    ~Language() { GameConfig::GetInstance().SetUILocale(before); }
};

bool Show(const std::string& json)
{
    const auto packet = AnswerPacket(0x47, json);
    return CHnmoRankingWindow::Instance().HandlePacket(packet.data(), packet.size());
}

void Realm(const std::string& json)
{
    const auto packet = AnswerPacket(0x59, json);
    REQUIRE(GameLogic::SeasonNine::ClientState().HandlePacket(packet.data(), static_cast<int32_t>(packet.size())));
}
} // namespace

TEST_CASE("the rankings show characters, players online, guilds and events [ui][hnmo]")
{
    Language english(L"Eng");
    Realm(R"({"season":"s6","isClassic":false})");
    auto& window = CHnmoRankingWindow::Instance();
    const auto& model = window.ModelForTesting();
    REQUIRE(Show(Answer("rankings")));
    CHECK_FALSE(model.loading);
    CHECK_FALSE(model.isOff);
    CHECK(model.mineText.find("RankHero: number 1") == 0);

    window.SelectTab(CHnmoRankingWindow::Characters);
    REQUIRE(model.rows.size() == 2);
    CHECK(model.rows[0].rank == "1");
    CHECK(model.rows[0].name == "RankHero");
    CHECK(model.rows[0].className == "Blade Knight");
    CHECK(model.rows[0].first == "2");
    CHECK(model.rows[0].second == "400 +50");
    CHECK(model.rows[0].third == "Online");
    CHECK(model.rows[0].isMine);
    CHECK(model.rows[1].second == "350");
    CHECK(model.rows[1].third == "-");
    CHECK_FALSE(model.rows[1].isMine);

    window.SelectTab(CHnmoRankingWindow::Online);
    REQUIRE(model.rows.size() == 1);
    CHECK(model.rows[0].name == "RankHero");

    window.SelectTab(CHnmoRankingWindow::Guilds);
    REQUIRE(model.rows.size() == 2);
    CHECK_FALSE(model.hasClass);
    CHECK(model.rows[0].name == "Heroes");
    CHECK(model.rows[0].first == "1,200");
    CHECK(model.rows[0].third == "Rivals");
    CHECK(model.rows[1].third == "-");

    window.SelectTab(CHnmoRankingWindow::Events);
    REQUIRE(model.rows.size() == 3); // the event nobody played isn't listed
    CHECK(model.rows[0].isHead);
    CHECK(model.rows[0].name == "Blood Castle");
    CHECK(model.rows[1].first == "12,500");
    CHECK(model.rows[1].second == "1");

    window.SelectTab(CHnmoRankingWindow::ByClass);
    REQUIRE(model.rows.size() == 3);
    CHECK(model.rows[0].isHead);
    CHECK(model.rows[0].name == "Blade Knight");
    CHECK(model.rows[1].name == "RankHero");
    CHECK(model.rows[1].first == "2");
    CHECK(model.rows[1].second == "400 +50");
    CHECK_FALSE(model.isScoreFirst);

    window.SelectTab(CHnmoRankingWindow::Defeated);
    REQUIRE(model.rows.size() == 2);
    CHECK(model.isScoreFirst);
    CHECK(model.rows[0].first == "4");
    CHECK(model.rows[0].second == "400 +50");
    CHECK(model.rows[1].first == "2");

    window.SelectTab(CHnmoRankingWindow::PlayTime);
    REQUIRE(model.rows.size() == 2);
    CHECK(model.isScoreFirst);
    CHECK(model.rows[0].first == "3h 5m");
    CHECK(model.rows[1].first == "1h");

    window.SelectTab(9);
    CHECK(model.tab == CHnmoRankingWindow::PlayTime);

    Language vietnamese(L"vi");
    REQUIRE(Show(Answer("rankings")));
    CHECK(model.title == "Bảng xếp hạng");
    CHECK(model.rows[0].first == "3g 5p");
    window.SelectTab(CHnmoRankingWindow::Events);
    CHECK(model.rows[0].name == "Huyết Lâu");
    window.SelectTab(CHnmoRankingWindow::Characters);
}

TEST_CASE("the rankings leave out what the host switched off and Classic doesn't have [ui][hnmo]")
{
    Language english(L"Eng");
    auto& window = CHnmoRankingWindow::Instance();
    const auto& model = window.ModelForTesting();
    auto answer = nlohmann::json::parse(Answer("rankings"));

    Realm(R"({"season":"classic","isClassic":true})");
    REQUIRE(Show(answer.dump()));
    window.SelectTab(CHnmoRankingWindow::Characters);
    CHECK(model.rows[0].second == "400");
    CHECK(model.mineText.find("+") == std::string::npos);
    GameLogic::SeasonNine::ClientState().Reset();

    window.SelectTab(CHnmoRankingWindow::Guilds);
    answer["showGuilds"] = false;
    answer["myRank"]["rank"] = 0;
    REQUIRE(Show(answer.dump()));
    CHECK_FALSE(model.hasGuilds);
    CHECK(model.tab == CHnmoRankingWindow::Characters);
    CHECK(model.mineText.find("RankHero: not in the top 10") == 0);

    window.SelectTab(CHnmoRankingWindow::ByClass);
    answer["showByClass"] = false;
    REQUIRE(Show(answer.dump()));
    CHECK_FALSE(model.hasByClass);
    CHECK(model.tab == CHnmoRankingWindow::Characters);

    window.SelectTab(CHnmoRankingWindow::Defeated);
    answer["showDefeated"] = false;
    REQUIRE(Show(answer.dump()));
    CHECK_FALSE(model.hasDefeated);
    CHECK(model.tab == CHnmoRankingWindow::Characters);

    window.SelectTab(CHnmoRankingWindow::PlayTime);
    answer["showPlayTime"] = false;
    REQUIRE(Show(answer.dump()));
    CHECK_FALSE(model.hasPlayTime);
    CHECK(model.tab == CHnmoRankingWindow::Characters);

    answer["characters"] = nlohmann::json::array();
    REQUIRE(Show(answer.dump()));
    CHECK(model.isEmpty);

    answer["enableRankings"] = false;
    REQUIRE(Show(answer.dump()));
    CHECK(model.isOff);
}

TEST_CASE("the rankings ask the server when they open and when asked again [ui][hnmo]")
{
    auto& window = CHnmoRankingWindow::Instance();
    int asked = 0;
    window.SetRequestSenderForTesting([&] { ++asked; });
    window.Open();
    CHECK(window.IsOpen());
    window.Refresh();
    window.Close();
    window.SetRequestSenderForTesting(nullptr);
    CHECK_FALSE(window.IsOpen());
    CHECK(asked == 2);
}
