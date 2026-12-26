// The desktop pentagram window's reading of the state the server's own writer made (server-answers/pentagram.json), and
// what the player is shown before Zen, materials or an errtel are at stake.

#include "App/stdafx.h"

#include <doctest.h>

#include <algorithm>
#include <string>

#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/PentagramTexts.h"
#include "ServerAnswer.h"

namespace
{
using namespace GameLogic::SeasonNine;
using Card = PentagramCard;

constexpr int FirstBagSlot = 12;

struct ServerState
{
    ServerState()
    {
        // The checks read the English texts; without a settings file the game starts in Vietnamese.
        GameConfig::GetInstance().SetUILocale(L"en");
        const auto packet = UI::Tests::AnswerPacket(0x5C, UI::Tests::Answer("pentagram"));
        REQUIRE(ClientState().HandlePacket(packet.data(), static_cast<int32_t>(packet.size())));
    }
    ~ServerState()
    {
        ClientState().Reset();
        GameConfig::GetInstance().SetLanguageSelection(language);
    }
    const std::wstring language = GameConfig::GetInstance().GetLanguageSelection();
    PentagramStateData state() const { return ClientState().Pentagram(); }
};

bool Contains(const std::vector<std::string>& lines, const std::string& text)
{
    return std::ranges::any_of(lines, [&](const std::string& line) { return line.find(text) != std::string::npos; });
}
} // namespace

TEST_CASE("the pentagram state holds every action's price, chance and terms [ui][pentagram]")
{
    const ServerState server;
    const auto state = server.state();
    CHECK(state.hasTerms);
    CHECK(state.open);
    CHECK(state.lastMessage.find("Nothing was done") != std::string::npos);
    REQUIRE(state.hasWorn);
    REQUIRE(state.worn.extract.size() == state.worn.errtels.size());
    REQUIRE(state.worn.extract[0]);
    CHECK(state.worn.extract[0]->terms != 0);
    CHECK_FALSE(state.worn.extract[1]);
    CHECK(state.worn.set.size() == 2);
    CHECK(state.mixes.size() == 4);
    CHECK(std::ranges::count_if(state.mixes, &PentagramMixEntry::usesPentagram) == 1);
}

TEST_CASE("taking an errtel out says that it may break and sends the shown terms [ui][pentagram]")
{
    const ServerState server;
    auto state = server.state();
    const auto card = MakePentagramCard(state, Card::Kind::Extract, 0, 0, false);
    REQUIRE(card);
    CHECK(card->terms == state.worn.extract[0]->terms);
    CHECK(card->index == 0);
    CHECK(card->blocked.empty());
    CHECK(card->warning.find("BREAKS") != std::string::npos);
    CHECK(Contains(card->lines, "Price: "));
    CHECK(Contains(card->lines, "Success rate: "));
    CHECK(IsStillOffered(state, *card));
    CHECK_FALSE(MakePentagramCard(state, Card::Kind::Extract, 0, 1, false)); // an empty place

    // The host changed the price while the player was reading.
    ++state.worn.extract[0]->terms;
    CHECK_FALSE(IsStillOffered(state, *card));
}

TEST_CASE("an errtel's level up and rank up name what is missing [ui][pentagram]")
{
    const ServerState server;
    const auto state = server.state();
    const auto levelUp = MakePentagramCard(state, Card::Kind::LevelUp, FirstBagSlot, 0, false);
    REQUIRE(levelUp);
    CHECK(levelUp->blocked.empty());
    CHECK(Contains(levelUp->lines, "Elemental Rune 1/1"));
    CHECK(Contains(levelUp->lines, "row 1, column 1"));
    CHECK(levelUp->terms != 0);

    const auto rankUp = MakePentagramCard(state, Card::Kind::RankUp, FirstBagSlot, 0, false);
    REQUIRE(rankUp);
    CHECK(rankUp->blocked.find("Jewel of Soul x1") != std::string::npos);
    CHECK_FALSE(IsStillOffered(state, *rankUp)); // never sent while something is missing
}

TEST_CASE("a pentagram with errtels inside can't be broken down [ui][pentagram]")
{
    const ServerState server;
    const auto state = server.state();
    const auto mix = std::ranges::find_if(state.mixes, &PentagramMixEntry::usesPentagram);
    REQUIRE(mix != state.mixes.end());
    const auto card = MakePentagramCard(state, Card::Kind::Mix, mix->slot, mix->mix, false);
    REQUIRE(card);
    CHECK(card->title.find("Frozen Pentagram") != std::string::npos);
    CHECK(card->blocked == "Take all Errtels out of this pentagram first.");
    CHECK(Contains(card->lines, "50%"));
}

TEST_CASE("every result of the server has a text in both languages [ui][pentagram]")
{
    for (const char* result : {"Ok", "Disabled", "InvalidItem", "Occupied", "Empty", "ElementMismatch", "BagFull", "SaveFailed",
                               "WrongPlace", "NotEnoughZen", "MaximumReached", "Failed", "Broken", "TermsChanged",
                               "MissingMaterials", "Busy", "ErrtelsInside"})
    {
        CAPTURE(result);
        CHECK_FALSE(PentagramResultText(result, false).empty());
        CHECK_FALSE(PentagramResultText(result, true).empty());
        CHECK(PentagramResultText(result, false) != PentagramResultText(result, true));
    }
    CHECK(PentagramResultText("", false).empty());
}

TEST_CASE("the elements go from the one which hurts to the one which is hurt [ui][pentagram]")
{
    // Fire is strong against darkness and weak against water.
    CHECK(ElementsByStrength(1) == std::vector<int>{2, 3, 1, 4, 5});
    CHECK(ElementsByStrength(0).empty());
}

TEST_CASE("an option's value is written into its name [ui][pentagram]")
{
    ErrtelOptionEntry option;
    option.name = "+%d%% Attack Against Fire Element (in PvP)";
    option.value = 18;
    option.level = 2;
    CHECK(ErrtelOptionText(option, false) == "+18% Attack Against Fire Element (in PvP) (+2)");
    CHECK(ErrtelOptionText(option, true).find("(PvP)") != std::string::npos);
    option.name = "Something new";
    CHECK(ErrtelOptionText(option, true) == "Something new 18 (+2)");
}
