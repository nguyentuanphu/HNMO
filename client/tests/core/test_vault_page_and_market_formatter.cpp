#include <doctest/doctest.h>

#include "GameLogic/Items/VaultPageAndMarketFormatter.h"

using hnmo::gamelogic::items::ClampVaultActivePage;
using hnmo::gamelogic::items::FormatMarketListingLine;
using hnmo::gamelogic::items::FormatVaultPageBadge;
using hnmo::gamelogic::items::MarketItemListing;
using hnmo::gamelogic::items::PentagramElement;
using hnmo::gamelogic::items::VaultPageState;

TEST_CASE("ClampVaultActivePage handles out-of-range, zero, and VIP expiry bounds safely")
{
    CHECK(ClampVaultActivePage(0, 0, 0) == 1);
    CHECK(ClampVaultActivePage(-5, 3, 1) == 1);
    CHECK(ClampVaultActivePage(2, 3, 3) == 2);
    CHECK(ClampVaultActivePage(3, 3, 1) == 1);
    CHECK(ClampVaultActivePage(5, 3, 2) == 2);
}

TEST_CASE("FormatVaultPageBadge formats EN/VI page badges and VIP lock/expiry hints")
{
    VaultPageState vipState{2, 3, 3, true};
    const auto vipBadge = FormatVaultPageBadge(vipState, false);
    CHECK(vipBadge.effectivePage == 2);
    CHECK(vipBadge.wasClamped == false);
    CHECK(vipBadge.hasLockedPages == false);
    CHECK(vipBadge.badgeText == "Page 2/3");
    CHECK(vipBadge.lockHint.empty());

    VaultPageState lockedFreeState{1, 3, 1, false};
    const auto freeEn = FormatVaultPageBadge(lockedFreeState, false);
    CHECK(freeEn.badgeText == "Page 1/3");
    CHECK(freeEn.hasLockedPages == true);
    CHECK(freeEn.lockHint == "VIP required for pages 2-3");

    const auto freeVi = FormatVaultPageBadge(lockedFreeState, true);
    CHECK(freeVi.badgeText == "Trang 1/3");
    CHECK(freeVi.lockHint == "Cần VIP cho trang 2-3");

    VaultPageState expiredVipState{3, 3, 1, false};
    const auto expiredEn = FormatVaultPageBadge(expiredVipState, false);
    CHECK(expiredEn.effectivePage == 1);
    CHECK(expiredEn.wasClamped == true);
    CHECK(expiredEn.badgeText == "Page 1/3");
    CHECK(expiredEn.lockHint == "VIP expired: returned to Page 1/3");

    const auto expiredVi = FormatVaultPageBadge(expiredVipState, true);
    CHECK(expiredVi.badgeText == "Trang 1/3");
    CHECK(expiredVi.lockHint == "Hết hạn VIP: đã quay về Trang 1/3");
}

TEST_CASE("FormatMarketListingLine formats Ancient, Excellent, Skill/Luck, Pentagram/Errtel, and Pet EXP")
{
    MarketItemListing sword;
    sword.baseName = "Bone Blade";
    sword.level = 13;
    sword.ancientSetName = "Hyon";
    sword.excellentOptionCount = 4;
    sword.hasSkill = true;
    sword.hasLuck = true;

    CHECK(FormatMarketListingLine(sword, false)
        == "Bone Blade +13 [Ancient: Hyon] [Exc x4] [Skill] [Luck]");
    CHECK(FormatMarketListingLine(sword, true)
        == "Bone Blade +13 [Thần: Hyon] [Hoàn hảo x4] [Tuyệt chiêu] [May mắn]");

    MarketItemListing pentagram;
    pentagram.baseName = "Kundun's Seal";
    pentagram.level = 9;
    pentagram.element = PentagramElement::Fire;
    pentagram.errtelCount = 3;
    pentagram.errtelMaxSlots = 5;
    CHECK(FormatMarketListingLine(pentagram, false)
        == "Kundun's Seal +9 [Fire Errtel 3/5]");
    CHECK(FormatMarketListingLine(pentagram, true)
        == "Kundun's Seal +9 [Lửa Errtel 3/5]");

    MarketItemListing pet;
    pet.baseName = "Dark Raven";
    pet.level = 50;
    pet.petExp = 1234567;
    CHECK(FormatMarketListingLine(pet, false)
        == "Dark Raven +50 [Pet EXP: 1,234,567]");
    CHECK(FormatMarketListingLine(pet, true)
        == "Dark Raven +50 [EXP Thú: 1,234,567]");
}
