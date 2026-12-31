#pragma once

#include <cstdint>
#include <string>

namespace hnmo::gamelogic::items
{

struct VaultPageState
{
    int activePage = 1;
    int totalPages = 1;
    int unlockedPages = 1;
    bool isVip = false;
};

struct VaultPageBadge
{
    int effectivePage = 1;
    int totalPages = 1;
    int unlockedPages = 1;
    bool wasClamped = false;
    bool hasLockedPages = false;
    std::string badgeText;
    std::string lockHint;
};

enum class PentagramElement : std::uint8_t
{
    None = 0,
    Fire = 1,
    Water = 2,
    Earth = 3,
    Wind = 4,
    Darkness = 5,
};

struct MarketItemListing
{
    std::string baseName;
    int level = 0;
    bool hasSkill = false;
    bool hasLuck = false;
    int excellentOptionCount = 0;
    std::string ancientSetName;
    PentagramElement element = PentagramElement::None;
    int errtelCount = 0;
    int errtelMaxSlots = 0;
    std::int64_t petExp = -1;
};

int ClampVaultActivePage(int activePage, int totalPages, int unlockedPages);

VaultPageBadge FormatVaultPageBadge(const VaultPageState& state, bool useVietnamese = false);

std::string FormatMarketListingLine(const MarketItemListing& item, bool useVietnamese = false);

} // namespace hnmo::gamelogic::items
