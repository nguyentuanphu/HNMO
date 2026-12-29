#include "stdafx.h"

#include "UI/Inventory/TradeUpdates.h"

#include "UI/Core/WindowSystem.h"
#include "UI/Inventory/Trade.h"

#include <string>

namespace UI::Trade
{
bool RequestReceived(std::wstring_view requester)
{
    if (!g_pTrade)
        return false;
    return g_pTrade->ProcessToReceiveTradeRequest(std::wstring(requester).c_str());
}

void RequestAnswered(RequestReply reply, const Partner& partner)
{
    if (!g_pTrade)
        return;
    g_pTrade->ProcessToReceiveTradeResult(reply, partner);
}

void OwnItemPlaced(int slot, std::span<const std::uint8_t> itemData)
{
    if (!g_pTrade)
        return;
    g_pTrade->ProcessToReceiveTradeItems(slot, itemData);
}

void PartnerItemAdded(int slot, std::span<const std::uint8_t> itemData)
{
    if (!g_pTrade)
        return;
    g_pTrade->ProcessToReceiveYourItemAdd(static_cast<BYTE>(slot), itemData);
}

void PartnerItemRemoved(int slot)
{
    if (!g_pTrade)
        return;
    g_pTrade->ProcessToReceiveYourItemDelete(static_cast<BYTE>(slot));
}

void OwnGoldAnswered(bool accepted)
{
    if (!g_pTrade)
        return;
    g_pTrade->ProcessToReceiveMyTradeGold(accepted ? 1 : 0);
}

void PartnerGoldChanged(int gold)
{
    if (!g_pTrade)
        return;
    g_pTrade->SetYourTradeGold(gold);
}

void PartnerConfirmChanged(PartnerConfirm state)
{
    if (!g_pTrade)
        return;
    g_pTrade->ProcessToReceiveYourConfirm(state);
}

void Closed(CloseReason reason)
{
    if (!g_pTrade)
        return;
    g_pTrade->ProcessToReceiveTradeExit(reason);
}
}
