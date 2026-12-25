#pragma once

typedef struct tagITEM ITEM;

namespace GameLogic::Items
{
    bool IsPersonalShopBan(const ITEM* pItem);
    bool IsSellingBan(const ITEM* pItem);
    bool IsRepairBan(const ITEM* pItem);
    // What "repair all" repairs, as the server does it: the worn items, but not the pet and nothing in the bag.
    bool IsRepairedWithAll(int equipmentIndex);
}
