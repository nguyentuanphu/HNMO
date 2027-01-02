#include "doctest.h"

#include "Render/Look/CustomRanksState.h"
#include "Render/Look/CustomVisualsClient.h"

#include <cstdint>
#include <string>
#include <vector>

using Render::Look::CustomRankColorRgb;
using Render::Look::CustomRanksState;
using Render::Look::CustomVisualsClient;

namespace
{
std::vector<std::uint8_t> BuildC2F549Packet(const std::string& json, bool appendNull = false)
{
    const std::size_t payloadSize = json.size() + (appendNull ? 1 : 0);
    const std::size_t totalSize = 5 + payloadSize;
    std::vector<std::uint8_t> packet{
        0xC2,
        static_cast<std::uint8_t>((totalSize >> 8) & 0xFF),
        static_cast<std::uint8_t>(totalSize & 0xFF),
        0xF5,
        0x49,
    };
    packet.insert(packet.end(), json.begin(), json.end());
    if (appendNull)
    {
        packet.push_back(0x00);
    }
    return packet;
}

void LoadSampleVisuals(CustomVisualsClient& visuals)
{
    const std::string titlesJson = R"({
        "enabled": true,
        "titles": [
            { "titleId": "hero_dawn", "en": "Dawn Hero", "vi": "Anh Hung Binh Minh" }
        ],
        "guildCrestGlow": {
            "enabled": true,
            "colorHex": "#00ffcc",
            "intensity": 0.6,
            "zeroGameplayStatChange": true
        }
    })";
    const auto titlesRes = visuals.LoadTitlesJson(titlesJson);
    REQUIRE(titlesRes.accepted);

    const std::string ranksJson = R"({
        "enabled": true,
        "ranks": [
            {
                "rankId": "captain",
                "labelEn": "Captain",
                "labelVi": "Dai Uy",
                "pvmDamageBonusPercent": 3,
                "pvmDefenseBonusPercent": 2,
                "pvmExpBonusPercent": 5,
                "pvpBonusDisabled": true
            }
        ],
        "transformRings": []
    })";
    const auto ranksRes = visuals.LoadRanksAndRingsJson(ranksJson);
    REQUIRE(ranksRes.accepted);
}
} // namespace

TEST_CASE("CustomRanksState ParseColorHex handles valid and invalid inputs [gamelogic][ranks]")
{
    const CustomRankColorRgb lower = CustomRanksState::ParseColorHex("#0a1b2c");
    CHECK(lower.r == 0x0A);
    CHECK(lower.g == 0x1B);
    CHECK(lower.b == 0x2C);

    const CustomRankColorRgb upperNoHash = CustomRanksState::ParseColorHex("FF8800");
    CHECK(upperNoHash.r == 0xFF);
    CHECK(upperNoHash.g == 0x88);
    CHECK(upperNoHash.b == 0x00);

    // Invalid inputs fall back to #ffd166 ({255, 209, 102}).
    for (const char* invalid : {"", "#fff", "#zzzzzz", "1234567", "not-a-color"})
    {
        CAPTURE(invalid);
        const CustomRankColorRgb fallback = CustomRanksState::ParseColorHex(invalid);
        CHECK(fallback.r == 255);
        CHECK(fallback.g == 209);
        CHECK(fallback.b == 102);
    }
}

TEST_CASE("CustomRanksState ApplyJson handles wrong types and disable flags [gamelogic][ranks]")
{
    CustomRanksState state;
    CustomVisualsClient visuals;
    LoadSampleVisuals(visuals);

    CHECK_FALSE(state.ApplyJson(""));
    CHECK_FALSE(state.ApplyJson("not json"));
    CHECK_FALSE(state.ApplyJson("[1,2,3]"));

    // Wrong field types should not throw and should safely default to hidden/empty.
    REQUIRE(state.ApplyJson(R"({
        "enabled": "yes",
        "showByNameplate": 123,
        "showInChat": null,
        "me": "bad",
        "players": [42, {"name": 99}, {"name": "ValidPlayer", "titleEn": 123}]
    })"));
    CHECK_FALSE(state.IsEnabled());
    CHECK_FALSE(state.ShowByNameplate());
    CHECK_FALSE(state.ShowInChat());
    CHECK_FALSE(state.ResolvePlayerBadge("ValidPlayer", "en", visuals).visible);

    // enabled: false hides badge even when showByNameplate: true.
    REQUIRE(state.ApplyJson(R"({
        "enabled": false,
        "showByNameplate": true,
        "players": [
            { "name": "Alice", "rankId": "captain", "titleId": "hero_dawn", "titleEn": "Fallback" }
        ]
    })"));
    CHECK_FALSE(state.ResolvePlayerBadge("Alice", "en", visuals).visible);

    // showByNameplate: false hides badge even when enabled: true.
    REQUIRE(state.ApplyJson(R"({
        "enabled": true,
        "showByNameplate": false,
        "players": [
            { "name": "Alice", "rankId": "captain", "titleId": "hero_dawn", "titleEn": "Fallback" }
        ]
    })"));
    CHECK_FALSE(state.ResolvePlayerBadge("Alice", "en", visuals).visible);
}

TEST_CASE("CustomRanksState HandlePacket validates C2 F5 49 framing [gamelogic][ranks]")
{
    CustomRanksState state;
    CustomVisualsClient visuals;
    LoadSampleVisuals(visuals);

    // Reject null, short, wrong header, wrong subcode, truncated packet.
    CHECK_FALSE(state.HandlePacket(nullptr, 0));
    const std::uint8_t tiny[4] = {0xC2, 0x00, 0x04, 0xF5};
    CHECK_FALSE(state.HandlePacket(tiny, sizeof(tiny)));

    auto wrongHeader = BuildC2F549Packet(R"({"enabled":true,"showByNameplate":true,"players":[]})");
    wrongHeader[0] = 0xC1;
    CHECK_FALSE(state.HandlePacket(wrongHeader.data(), wrongHeader.size()));

    auto wrongSubcode = BuildC2F549Packet(R"({"enabled":true,"showByNameplate":true,"players":[]})");
    wrongSubcode[4] = 0x47;
    CHECK_FALSE(state.HandlePacket(wrongSubcode.data(), wrongSubcode.size()));

    auto truncated = BuildC2F549Packet(R"({"enabled":true,"showByNameplate":true,"players":[]})");
    CHECK_FALSE(state.HandlePacket(truncated.data(), truncated.size() - 1));

    // Accept valid C2 F5 49 with trailing null terminator.
    const auto valid = BuildC2F549Packet(
        R"({"enabled":true,"showByNameplate":true,"showInChat":true,"players":[{"name":"HeroOne","rankId":"captain","titleId":"hero_dawn","colorHex":"#123456"}]})",
        true);
    REQUIRE(state.HandlePacket(valid.data(), valid.size()));
    CHECK(state.IsEnabled());
    CHECK(state.ShowByNameplate());
    CHECK(state.ShowInChat());

    const auto badge = state.ResolvePlayerBadge("heroone", "en", visuals, true);
    CHECK(badge.visible);
    CHECK(badge.titleText == "Dawn Hero");
    CHECK(badge.badgeText == "Captain");
    CHECK(badge.color.r == 0x12);
    CHECK(badge.color.g == 0x34);
    CHECK(badge.color.b == 0x56);
    CHECK(badge.crestGlowActive);
}

TEST_CASE("CustomRanksState ResolvePlayerBadge uses visuals, falls back to server titles, and Clear resets [gamelogic][ranks]")
{
    CustomRanksState state;
    CustomVisualsClient visuals;
    LoadSampleVisuals(visuals);

    REQUIRE(state.ApplyJson(R"({
        "enabled": true,
        "showByNameplate": true,
        "showInChat": true,
        "me": {
            "character": "MyHero",
            "resolvedRankId": "captain",
            "activeTitleId": "hero_dawn",
            "activeBadgeId": "badge_1",
            "titleEn": "Server Me EN",
            "titleVi": "Server Me VI",
            "colorHex": "#00ff88"
        },
        "players": [
            {
                "name": "FallbackPlayer",
                "rankId": "unknown_rank",
                "titleId": "unknown_title",
                "titleEn": "  Veteran Knight  ",
                "titleVi": "  Hiep Si Ky Cuu  ",
                "colorHex": "invalid"
            }
        ]
    })"));

    // Resolve `me`: packet titleEn/titleVi wins over conflicting CustomVisualsClient slice
    // entries while still keeping crest glow metadata from ResolveOverheadTitle.
    const auto meEn = state.ResolvePlayerBadge("MYHERO", "en", visuals, true, false, true, false, false);
    CHECK(meEn.visible);
    CHECK(meEn.titleText.empty());
    CHECK(meEn.badgeText == "Server Me EN");
    CHECK(meEn.crestGlowActive);
    CHECK(meEn.color.r == 0x00);
    CHECK(meEn.color.g == 0xFF);
    CHECK(meEn.color.b == 0x88);

    const auto meVi = state.ResolvePlayerBadge("myhero", "vi", visuals, false, false, true, false, false);
    CHECK(meVi.visible);
    CHECK(meVi.titleText.empty());
    CHECK(meVi.badgeText == "Server Me VI");
    CHECK_FALSE(meVi.crestGlowActive);

    // Office compat disables crest glow.
    const auto meOffice = state.ResolvePlayerBadge("myhero", "en", visuals, true, false, true, true, false);
    CHECK_FALSE(meOffice.crestGlowActive);

    // ResolveChatPrefix returns trimmed localized packet text when enabled && showInChat.
    CHECK(state.ResolveChatPrefix("MYHERO", "en") == "Server Me EN");
    CHECK(state.ResolveChatPrefix("myhero", "vi") == "Server Me VI");
    CHECK(state.ResolveChatPrefix("fallbackplayer", "en") == "Veteran Knight");
    CHECK(state.ResolveChatPrefix("FallbackPlayer", "vi") == "Hiep Si Ky Cuu");

    // Packet titleEn/titleVi trimmed, invalid colorHex falls back to #ffd166.
    const auto fbEn = state.ResolvePlayerBadge("fallbackplayer", "en", visuals);
    CHECK(fbEn.visible);
    CHECK(fbEn.titleText.empty());
    CHECK(fbEn.badgeText == "Veteran Knight");
    CHECK(fbEn.color.r == 255);
    CHECK(fbEn.color.g == 209);
    CHECK(fbEn.color.b == 102);

    const auto fbVi = state.ResolvePlayerBadge("FallbackPlayer", "vi", visuals);
    CHECK(fbVi.visible);
    CHECK(fbVi.badgeText == "Hiep Si Ky Cuu");

    // When showInChat is false, ResolveChatPrefix returns empty even if enabled is true.
    REQUIRE(state.ApplyJson(R"({
        "enabled": true,
        "showByNameplate": true,
        "showInChat": false,
        "players": [
            { "name": "ChatHidden", "titleEn": "Hidden EN", "titleVi": "Hidden VI" }
        ]
    })"));
    CHECK(state.ResolveChatPrefix("ChatHidden", "en").empty());
    CHECK(state.ResolveChatPrefix("ChatHidden", "vi").empty());

    // When enabled is false, ResolveChatPrefix returns empty even if showInChat is true.
    REQUIRE(state.ApplyJson(R"({
        "enabled": false,
        "showByNameplate": true,
        "showInChat": true,
        "players": [
            { "name": "ChatDisabled", "titleEn": "Disabled EN", "titleVi": "Disabled VI" }
        ]
    })"));
    CHECK(state.ResolveChatPrefix("ChatDisabled", "en").empty());

    // Re-populate then Clear resets both ResolvePlayerBadge and ResolveChatPrefix.
    REQUIRE(state.ApplyJson(R"({
        "enabled": true,
        "showByNameplate": true,
        "showInChat": true,
        "me": { "character": "MyHero", "titleEn": "Me EN", "titleVi": "Me VI" },
        "players": [ { "name": "FallbackPlayer", "titleEn": "FB EN", "titleVi": "FB VI" } ]
    })"));
    REQUIRE(state.ResolveChatPrefix("MyHero", "en") == "Me EN");
    state.Clear();
    CHECK_FALSE(state.IsEnabled());
    CHECK_FALSE(state.ShowByNameplate());
    CHECK_FALSE(state.ShowInChat());
    CHECK_FALSE(state.ResolvePlayerBadge("myhero", "en", visuals).visible);
    CHECK_FALSE(state.ResolvePlayerBadge("FallbackPlayer", "en", visuals).visible);
    CHECK(state.ResolveChatPrefix("myhero", "en").empty());
    CHECK(state.ResolveChatPrefix("FallbackPlayer", "en").empty());
}
