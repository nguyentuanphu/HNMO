// The gift box window (Alt+G) against the answers the server's own writer makes: server-answers/gift-box-*.json,
// kept by GiftBoxStateWriterTests of the server.

#include "App/stdafx.h"

#include <doctest.h>

#include <set>

#include "Data/GameConfig/GameConfig.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoGiftBoxWindow.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoShortcuts.h"
#include "json.hpp"

#include <chrono>
#include <cstdint>
#include <string>
#include <vector>

namespace
{
using UI::Tests::Answer;
using mu::ui::hnmo::CHnmoGiftBoxWindow;
constexpr const char* kNewLetter = "22222222-2222-4222-8222-222222222222";

std::vector<std::uint8_t> Packet(std::uint32_t requestId, const std::string& json)
{
    const std::size_t total = 9 + json.size();
    std::vector<std::uint8_t> packet{0xC2, static_cast<std::uint8_t>(total >> 8), static_cast<std::uint8_t>(total),
                                     0xF5, 0x28};
    for (int shift = 0; shift < 32; shift += 8)
        packet.push_back(static_cast<std::uint8_t>(requestId >> shift));
    packet.insert(packet.end(), json.begin(), json.end());
    return packet;
}

struct Box
{
    struct Request
    {
        std::uint32_t id;
        nlohmann::json json;
    };
    std::wstring language = GameConfig::GetInstance().GetLanguageSelection();
    CHnmoGiftBoxWindow& window = CHnmoGiftBoxWindow::Instance();
    std::vector<Request> sent;

    Box()
    {
        GameConfig::GetInstance().SetUILocale(L"en");
        window.ResetSession();
        window.SetRequestSenderForTesting([this](std::uint32_t id, const std::string& json) {
            CHECK(json.size() <= 247);
            sent.push_back({id, nlohmann::json::parse(json)});
        });
    }
    ~Box()
    {
        window.SetRequestSenderForTesting({});
        window.ResetSession();
        GameConfig::GetInstance().SetLanguageSelection(language);
    }
    bool Reply(const std::string& json)
    {
        REQUIRE(!sent.empty());
        const auto packet = Packet(sent.back().id, json);
        return window.HandlePacket(packet.data(), packet.size());
    }
    const mu::ui::hnmo::GiftBoxRmlModel& Model() const { return window.ModelForTesting(); }
};
} // namespace

TEST_CASE("each key opens one window, and a letter with Alt or Shift is no plain letter [ui][hnmo]")
{
    using mu::ui::hnmo::KeyOfWindow;
    using mu::ui::hnmo::kWindowShortcuts;
    using mu::ui::hnmo::ShortcutOf;
    std::set<std::string> keys;
    std::set<std::string> names;
    for (const auto& shortcut : kWindowShortcuts)
    {
        CAPTURE(shortcut.name);
        const std::string key = shortcut.key;
        CHECK(keys.insert(key).second);
        CHECK(names.insert(shortcut.name).second);
        const bool alt = key.starts_with("Alt+");
        const bool shift = key.starts_with("Shift+");
        const bool ctrl = key.starts_with("Ctrl+");
        CHECK(ShortcutOf(key.back(), alt, shift, ctrl) == &shortcut);
    }
    CHECK(KeyOfWindow("giftBox") == "Alt+G");
    CHECK(KeyOfWindow("vip") == "Alt+U");
    CHECK(KeyOfWindow("guide").empty());
    for (const char letter : {'G', 'U', 'T', 'P', 'M'})
        CHECK(ShortcutOf(letter, false, false, false) == nullptr); // the game's own windows
    CHECK(ShortcutOf('G', true, false, true) == nullptr);          // AltGr
    CHECK(ShortcutOf('M', true, false, false) == nullptr);
    static_assert(mu::ui::hnmo::IsPlainLetter(false, false));
    static_assert(!mu::ui::hnmo::IsPlainLetter(true, false));
    static_assert(!mu::ui::hnmo::IsPlainLetter(false, true));
}

TEST_CASE("no window takes the potion keys Q, W, E and R, with or without Shift [ui][hnmo]")
{
    for (const char letter : {'Q', 'W', 'E', 'R'})
    {
        CHECK(mu::ui::hnmo::ShortcutOf(letter, false, false, false) == nullptr);
        CHECK(mu::ui::hnmo::ShortcutOf(letter, false, true, false) == nullptr);
    }
}

TEST_CASE("the gift box shows the server's letters, the chosen one and its gifts [ui][hnmo]")
{
    Box box;
    box.window.Refresh();
    REQUIRE(box.sent.size() == 1);
    CHECK(box.sent[0].id != 0);
    CHECK(box.sent[0].json == nlohmann::json{{"action", "state"}, {"offset", 0}, {"language", "en"}});

    REQUIRE(box.Reply(Answer("gift-box-list")));
    REQUIRE(box.Model().rows.size() == 2);
    CHECK_FALSE(box.Model().loading);
    CHECK_FALSE(box.Model().hasDetail);
    CHECK_FALSE(box.Model().canClaim);
    int ready = 0;
    for (const auto& row : box.Model().rows)
    {
        CHECK_FALSE(row.id.empty());
        CHECK_FALSE(row.sent.empty());
        CHECK(row.title == (row.id == kNewLetter ? "New year" : "Old gift"));
        CHECK(row.state == (row.id == kNewLetter ? "Ready" : "Expired"));
        ready += row.state == "Ready";
    }
    CHECK(ready == 1);

    box.window.Choose(kNewLetter);
    REQUIRE(box.sent.size() == 2);
    CHECK(box.sent[1].json["letterId"] == kNewLetter);
    REQUIRE(box.Reply(Answer("gift-box-letter")));
    CHECK(box.Model().hasDetail);
    CHECK(box.Model().detailTitle == "New year");
    CHECK(box.Model().detailMessage == "Thank you.\nSee you.");
    CHECK(box.Model().canClaim);
    REQUIRE(box.Model().rewards.size() == 3);
    CHECK(box.Model().rewards[0].line == "1,500 Goblin Points");
    CHECK(box.Model().rewards[1].line == "2,000,000 Zen");
    CHECK(box.Model().rewards[2].line == "Short Sword +7 + Luck + Option 2 x2");
}

TEST_CASE("the gift box collects once, for the letter on the screen, and says what became of it [ui][hnmo]")
{
    Box box;
    box.window.Claim();
    CHECK(box.sent.empty()); // no letter, nothing to collect

    box.window.Choose(kNewLetter);
    REQUIRE(box.Reply(Answer("gift-box-letter")));
    box.window.Claim();
    box.window.Claim(); // a second click while the first is under way
    REQUIRE(box.sent.size() == 2);
    CHECK(box.sent[1].json["action"] == "collect");
    CHECK(box.sent[1].json["letterId"] == kNewLetter);
    CHECK(box.Model().busy);
    CHECK_FALSE(box.Model().canClaim);

    REQUIRE(box.Reply(Answer("gift-box-full")));
    CHECK(box.Model().statusText.find("bag is too full") != std::string::npos);
    CHECK(box.Model().canClaim); // still owed

    auto waiting = nlohmann::json::parse(Answer("gift-box-full"));
    waiting["status"] = "CoinsNotAvailable";
    box.window.Claim();
    REQUIRE(box.Reply(waiting.dump()));
    CHECK(box.Model().statusText.find("Coins aren't available right now") == 0);
    CHECK(box.Model().canClaim); // the letter waits

    auto collected = nlohmann::json::parse(Answer("gift-box-letter"));
    REQUIRE(collected["detail"].contains("collected"));
    REQUIRE(collected["detail"].contains("collectedBy"));
    collected["detail"]["collected"] = true;
    collected["detail"]["collectedBy"] = "AnnHero";
    collected["status"] = "Applied";
    box.window.Claim();
    REQUIRE(box.Reply(collected.dump()));
    CHECK_FALSE(box.Model().canClaim);
    CHECK(box.Model().detailTimes.find("AnnHero") != std::string::npos);
    box.window.Claim();
    CHECK(box.sent.size() == 4);
}

TEST_CASE("the gift box leaves alone what isn't its answer, and a silent server ends the wait [ui][hnmo]")
{
    Box box;
    box.window.Refresh();
    const auto other = Packet(box.sent[0].id + 1, Answer("gift-box-letter"));
    CHECK_FALSE(box.window.HandlePacket(other.data(), other.size()));
    CHECK_FALSE(box.Reply("{\"letters\":"));
    CHECK(box.Model().rows.empty());

    box.window.Tick(std::chrono::steady_clock::now() + CHnmoGiftBoxWindow::kRequestTimeout + std::chrono::seconds(1));
    CHECK_FALSE(box.Model().busy);
    CHECK(box.Model().hasStatus);
    const auto late = Packet(box.sent[0].id, Answer("gift-box-letter"));
    CHECK_FALSE(box.window.HandlePacket(late.data(), late.size()));

    // Another account: the answer to the one before doesn't show.
    box.window.Refresh();
    box.window.ResetSession();
    CHECK_FALSE(box.Reply(Answer("gift-box-letter")));
    CHECK(box.Model().rows.empty());
}

TEST_CASE("the gift box is Vietnamese in the Vietnamese game [ui][hnmo]")
{
    Box box;
    GameConfig::GetInstance().SetUILocale(L"vi");
    box.window.Choose(kNewLetter);
    CHECK(box.sent[0].json["language"] == "vi");
    REQUIRE(box.Reply(Answer("gift-box-letter-vi")));
    CHECK(box.Model().detailTitle == "N\xC4\x83m m\xE1\xBB\x9Bi");
    CHECK(box.Model().claimLabel == "Nh\xE1\xBA\xADn qu\xC3\xA0");
}

TEST_CASE("coins have one name in every HNMO window [ui][hnmo]")
{
    GameConfig::GetInstance().SetUILocale(L"en");
    CHECK(mu::ui::hnmo::CoinName("GoblinPoints") == "Goblin Points");
    CHECK(mu::ui::hnmo::CoinName("WCoinP") == "W Coin (P)");
    CHECK(mu::ui::hnmo::CoinName("WCoinC") == "W Coin (C)");
    GameConfig::GetInstance().SetUILocale(L"vi");
    CHECK(mu::ui::hnmo::CoinName("GoblinPoints") == "\xC4\x90i\xE1\xBB\x83m Goblin");
    GameConfig::GetInstance().SetUILocale(L"en");
}
