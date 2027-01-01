#include "UI/Inventory/PickedStackRules.h"
#include "doctest.h"

TEST_CASE("PickedStackRules updates picked stack durability and restores non-empty stack")
{
    constexpr int kInv = 0;
    constexpr int kVault = 1;

    CHECK(mu::ui::inventory::ShouldUpdatePickedDurability(true, kInv, 14, kInv, 14));
    CHECK_FALSE(mu::ui::inventory::ShouldUpdatePickedDurability(true, kInv, 14, kInv, 15));
    CHECK_FALSE(mu::ui::inventory::ShouldUpdatePickedDurability(true, kVault, 14, kInv, 14));
    CHECK_FALSE(mu::ui::inventory::ShouldUpdatePickedDurability(false, kInv, 14, kInv, 14));

    CHECK(mu::ui::inventory::ShouldRestorePickedStackOnModify(true, kInv, 14, kInv, 20, 4));
    CHECK_FALSE(mu::ui::inventory::ShouldRestorePickedStackOnModify(true, kInv, 14, kInv, 20, 0));
    CHECK_FALSE(mu::ui::inventory::ShouldRestorePickedStackOnModify(true, kInv, 14, kInv, 14, 4));
    CHECK_FALSE(mu::ui::inventory::ShouldRestorePickedStackOnModify(false, kInv, 14, kInv, 20, 4));
}
