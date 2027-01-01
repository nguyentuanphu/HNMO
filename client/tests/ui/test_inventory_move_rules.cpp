#include "UI/Inventory/InventoryMoveRules.h"

#include "doctest.h"

TEST_CASE("ShouldSendInventoryMove allows same slot across different storages")
{
    constexpr int kInventory = 0;
    constexpr int kVault = 1;

    CHECK(mu::ui::window::ShouldSendInventoryMove(kVault, 5, kInventory, 5));
    CHECK(mu::ui::window::ShouldSendInventoryMove(kInventory, 5, kVault, 5));
    CHECK(mu::ui::window::ShouldSendInventoryMove(kInventory, 5, kInventory, 6));
    CHECK_FALSE(mu::ui::window::ShouldSendInventoryMove(kInventory, 5, kInventory, 5));
    CHECK_FALSE(mu::ui::window::ShouldSendInventoryMove(kVault, 0, kVault, 0));
}

TEST_CASE("IsPersonalShopSourceInventory accepts main, extended, and null owner")
{
    CHECK(mu::ui::window::IsPersonalShopSourceInventory(true, false, false));
    CHECK(mu::ui::window::IsPersonalShopSourceInventory(false, true, false));
    CHECK(mu::ui::window::IsPersonalShopSourceInventory(false, false, true));
    CHECK_FALSE(mu::ui::window::IsPersonalShopSourceInventory(false, false, false));
}
