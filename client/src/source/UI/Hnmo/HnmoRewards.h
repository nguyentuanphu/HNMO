#pragma once

// Coins, items and rewards as the HNMO windows write them.

#include "Engine/Object/ZzzInventory.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "UI/Hnmo/HnmoWindowCommon.h"

#include <string>

namespace mu::ui::hnmo
{
inline std::string CoinName(const std::string& type)
{
    return type == "GoblinPoints" ? Tx("Goblin Points", "Điểm Goblin") : type == "WCoinP" ? "W Coin (P)" : "W Coin (C)";
}

// A season without a cash shop (Classic) shows no coins.
inline bool ShowsCoins()
{
    return GameLogic::SeasonNine::ClientState().CashShopEnabled();
}

inline std::string ItemLine(const nlohmann::json& item)
{
    // The name as in the bag, in the player's language; the server's own (English) one only for an item this client
    // doesn't know.
    const int group = JsonInt(item, "group", -1);
    const int number = JsonInt(item, "number", -1);
    std::string name;
    if (group >= 0 && number >= 0 && number < MAX_ITEM_INDEX && ItemAttribute != nullptr)
        name = StringUtils::WideToNarrow(GetItemNameText(group * MAX_ITEM_INDEX + number, 0).c_str());
    if (name.empty())
        name = JsonStr(item, "name");
    if (name.empty())
        name = Tx("Item ", "Vật phẩm ") + std::to_string(group) + ":" + std::to_string(number);
    if (const int level = JsonInt(item, "level"); level > 0)
        name += " +" + std::to_string(level);
    return name + " x" + std::to_string(JsonInt(item, "count", 1));
}

// "10,000 Zen, 50 W Coin (C), Jewel of Bless x1".
inline std::string RewardText(const nlohmann::json& reward, bool withCoins)
{
    std::string text;
    const auto add = [&text](const std::string& part) { text += (text.empty() ? "" : ", ") + part; };
    if (const auto zen = JsonLong(reward, "zen"); zen > 0)
        add(Grouped(zen) + " Zen");
    if (const auto coins = JsonLong(reward, "coins"); withCoins && coins > 0 && ShowsCoins())
        add(Grouped(coins) + " " + CoinName(JsonStr(reward, "coinType")));
    for (const auto& item : JsonList(reward, "items"))
        add(ItemLine(item));
    return text;
}
} // namespace mu::ui::hnmo
