#pragma once

#include "GameLogic/SeasonNine/SeasonNineClientState.h"

#include <functional>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

// What the pentagram window says, in English or Vietnamese: the names of elements and options, the effects of a worn
// pentagram, and what an action costs, needs and risks. The web game's texts are the same (web/src/game/pentagram.ts).
namespace GameLogic::SeasonNine
{
// The name of an item of group 12 by its number.
using PentagramItemName = std::function<std::string(int number)>;

const char* ElementName(int element, bool vietnamese);

// The elements as a wearer of `own` meets them, from the one he is weak against, over his own, to the one he is strong
// against. Empty for no element.
std::vector<int> ElementsByStrength(int own);

struct ElementBonus
{
    int attack = 0;
    int defense = 0;
};
// What the errtels of a worn pentagram add against an element, in percent.
ElementBonus BonusAgainst(const PentagramWornEntry& worn, int element);

// An option with its value and level.
std::string ErrtelOptionText(const ErrtelOptionEntry& option, bool vietnamese);

// An errtel of the bag in a menu: its element, rank and levels.
std::string ErrtelLabel(const ErrtelEntry& errtel, bool vietnamese);

// What the worn pentagram and its errtels do, a line for each.
std::vector<std::string> PentagramLines(const PentagramWornEntry& worn, const PentagramItemName& itemName,
                                        bool vietnamese);

// What the server's answer to an action means; empty for none.
std::string PentagramResultText(std::string_view result, bool vietnamese);

// What the player reads before an action, and what the confirmation sends.
struct PentagramCard
{
    // The numbers are the actions of the command.
    enum class Kind
    {
        Extract = 5,
        LevelUp = 6,
        RankUp = 7,
        Mix = 8
    };
    Kind kind = Kind::Extract;
    std::string title;
    std::vector<std::string> lines;
    std::string warning;
    std::string blocked; // why it can't be confirmed; empty when it can
    int slot = 0;
    int index = 0;
    std::uint32_t terms = 0;
};

// The card of an action as the state offers it now: for the extraction `index` is the errtel's slot, for a mix its
// number, for the level up and the rank up the state's own second errtel is taken. Nothing when it isn't offered.
std::optional<PentagramCard> MakePentagramCard(const PentagramStateData& state, PentagramCard::Kind kind, int slot,
                                               int index, bool vietnamese);

// Whether the state still offers the action exactly as the card showed it.
bool IsStillOffered(const PentagramStateData& state, const PentagramCard& card);

// A mix in a list, short.
std::string MixLabel(const PentagramMixEntry& mix, bool vietnamese);
} // namespace GameLogic::SeasonNine
