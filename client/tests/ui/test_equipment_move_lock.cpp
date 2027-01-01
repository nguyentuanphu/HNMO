#include "UI/Inventory/EquipmentMoveLock.h"
#include "doctest.h"

TEST_CASE("EquipmentMoveLock enforces timeout and clears on release")
{
    auto& lock = mu::ui::inventory::EquipmentMoveLock::Instance();
    lock.Release();

    CHECK_FALSE(lock.IsLocked(false, 1000));

    lock.Acquire(1000);
    CHECK(lock.IsLocked(true, 1000));
    CHECK(lock.IsLocked(true, 10999));
    CHECK_FALSE(lock.IsLocked(true, 11000));

    lock.Release();
    CHECK_FALSE(lock.IsLocked(false, 1500));
}
