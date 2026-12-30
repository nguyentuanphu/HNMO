#include "VaultPageAndMarketFormatter.h"

#include <algorithm>
#include <vector>

namespace hnmo::gamelogic::items
{
namespace
{

std::string FormatGroupingInt(std::int64_t value)
{
    if (value < 0)
    {
        return "-" + FormatGroupingInt(-value);
    }
    std::string digits = std::to_string(value);
    std::string out;
    out.reserve(digits.size() + digits.size() / 3);
    int count = 0;
    for (auto it = digits.rbegin(); it != digits.rend(); ++it)
    {
        if (count > 0 && count % 3 == 0)
        {
            out.push_back(',');
        }
        out.push_back(*it);
        ++count;
    }
    std::reverse(out.begin(), out.end());
    return out;
}

std::string ElementLabel(PentagramElement element, bool useVietnamese)
{
    switch (element)
    {
    case PentagramElement::Fire:
        return useVietnamese ? "Lửa" : "Fire";
    case PentagramElement::Water:
        return useVietnamese ? "Nước" : "Water";
    case PentagramElement::Earth:
        return useVietnamese ? "Đất" : "Earth";
    case PentagramElement::Wind:
        return useVietnamese ? "Gió" : "Wind";
    case PentagramElement::Darkness:
        return useVietnamese ? "Bóng tối" : "Darkness";
    case PentagramElement::None:
    default:
        return {};
    }
}

} // namespace

int ClampVaultActivePage(int activePage, int totalPages, int unlockedPages)
{
    const int safeTotal = std::max(1, totalPages);
    const int safeUnlocked = std::clamp(unlockedPages, 1, safeTotal);
    return std::clamp(activePage, 1, safeUnlocked);
}

VaultPageBadge FormatVaultPageBadge(const VaultPageState& state, bool useVietnamese)
{
    VaultPageBadge result;
    result.totalPages = std::max(1, state.totalPages);
    result.unlockedPages = std::clamp(state.unlockedPages, 1, result.totalPages);
    result.effectivePage = ClampVaultActivePage(state.activePage, result.totalPages, result.unlockedPages);
    result.wasClamped = state.activePage > result.unlockedPages;
    result.hasLockedPages = result.unlockedPages < result.totalPages;

    result.badgeText = (useVietnamese ? "Trang " : "Page ")
        + std::to_string(result.effectivePage)
        + "/"
        + std::to_string(result.totalPages);

    if (result.wasClamped && !state.isVip)
    {
        result.lockHint = useVietnamese
            ? ("Hết hạn VIP: đã quay về Trang " + std::to_string(result.effectivePage) + "/" + std::to_string(result.totalPages))
            : ("VIP expired: returned to Page " + std::to_string(result.effectivePage) + "/" + std::to_string(result.totalPages));
    }
    else if (result.hasLockedPages && !state.isVip)
    {
        const int firstLocked = result.unlockedPages + 1;
        result.lockHint = useVietnamese
            ? ("Cần VIP cho trang " + std::to_string(firstLocked) + "-" + std::to_string(result.totalPages))
            : ("VIP required for pages " + std::to_string(firstLocked) + "-" + std::to_string(result.totalPages));
    }

    return result;
}

std::string FormatMarketListingLine(const MarketItemListing& item, bool useVietnamese)
{
    std::string title = item.baseName.empty()
        ? (useVietnamese ? "Vật phẩm" : "Item")
        : item.baseName;

    if (item.level > 0)
    {
        title += " +" + std::to_string(item.level);
    }

    std::vector<std::string> tags;
    if (!item.ancientSetName.empty())
    {
        tags.push_back(
            std::string("[") + (useVietnamese ? "Thần: " : "Ancient: ") + item.ancientSetName + "]");
    }

    if (item.excellentOptionCount > 0)
    {
        const int safeExc = std::min(item.excellentOptionCount, 6);
        tags.push_back(
            std::string("[") + (useVietnamese ? "Hoàn hảo x" : "Exc x") + std::to_string(safeExc) + "]");
    }

    if (item.hasSkill)
    {
        tags.push_back(useVietnamese ? "[Tuyệt chiêu]" : "[Skill]");
    }

    if (item.hasLuck)
    {
        tags.push_back(useVietnamese ? "[May mắn]" : "[Luck]");
    }

    if (item.element != PentagramElement::None || item.errtelMaxSlots > 0)
    {
        const std::string elem = ElementLabel(item.element, useVietnamese);
        const int safeMax = std::max(0, item.errtelMaxSlots);
        const int safeCount = std::clamp(item.errtelCount, 0, safeMax);
        std::string summary = "[";
        if (!elem.empty())
        {
            summary += elem + " ";
        }
        summary += "Errtel " + std::to_string(safeCount) + "/" + std::to_string(safeMax) + "]";
        tags.push_back(summary);
    }

    if (item.petExp >= 0)
    {
        tags.push_back(
            std::string("[") + (useVietnamese ? "EXP Thú: " : "Pet EXP: ") + FormatGroupingInt(item.petExp) + "]");
    }

    if (tags.empty())
    {
        return title;
    }

    std::string line = title;
    for (const std::string& tag : tags)
    {
        line += " ";
        line += tag;
    }
    return line;
}

} // namespace hnmo::gamelogic::items
