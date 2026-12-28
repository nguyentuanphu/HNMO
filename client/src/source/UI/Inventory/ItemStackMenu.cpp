#include "stdafx.h"
#include "UI/Inventory/ItemStackMenu.h"

#include "Core/Utilities/StringUtils.h"
#include "GameLogic/Items/ItemStackLimits.h"
#include "I18N/All.h"
#include "Network/Server/WSclient.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Dialogs/CustomMessageBox.h"
#include "UI/Dialogs/GenericConfirmDialog.h"
#include "UI/Dialogs/GenericMenuDialog.h"
#include "UI/Hnmo/HnmoRewards.h"
#include "UI/Hnmo/HnmoWindowCommon.h"

#include <string>

namespace mu::ui::window
{
namespace
{
using GameLogic::Items::ItemStackKind;
using GameLogic::Items::StackLimits;
using mu::ui::hnmo::Tx;

constexpr BYTE UnlockAction = 2;

std::wstring Wide(const std::string& text)
{
    return StringUtils::NarrowToWide(text);
}

std::string Price(long long coins)
{
    return mu::ui::hnmo::Grouped(coins) + " " + mu::ui::hnmo::CoinName(StackLimits().CoinType());
}

void AskToUnlock(const ItemStackKind& kind)
{
    GenericDialogConfig cfg;
    cfg.showCancel = true;
    cfg.lines = {
        {Wide(Tx("Unlock stacking: ", "Mở khoá xếp chồng: ") + kind.name), true},
        {Wide(Tx("Up to ", "Tối đa ") + std::to_string(kind.limit) + Tx(" in one slot", " món một ô")), false},
        {Wide(Tx("Price: ", "Giá: ") + Price(kind.price)), false},
        {Wide(Tx("You have: ", "Bạn có: ") + Price(StackLimits().Balance())), false},
    };
    cfg.onPrimary = [key = mu::ui::hnmo::Utf8ToU16(kind.key)]
    {
        if (SocketClient != nullptr && SocketClient->ToGameServer() != nullptr)
            SocketClient->ToGameServer()->SendHnmoItemStackCommand(UnlockAction, 0, 0, 0, key.c_str());
    };
    if (g_pGenericConfirmDialog == nullptr)
        return;
    g_pGenericConfirmDialog->Show(std::move(cfg));
}

GenericMenuConfig::MenuButton KindButton(const ItemStackKind& kind)
{
    GenericMenuConfig::MenuButton button;
    button.lines.push_back({Wide(kind.name + " (" + std::to_string(kind.limit) + ")"), false});
    if (kind.unlocked)
    {
        button.label = Wide(kind.free ? Tx("Free", "Miễn phí") : Tx("Unlocked", "Đã mở"));
        button.enabled = false;
    }
    else if (kind.price <= 0)
    {
        button.label = Wide(Tx("Locked", "Chưa mở"));
        button.enabled = false;
    }
    else
    {
        button.label = Wide(Tx("Unlock: ", "Mở khoá: ") + Price(kind.price));
        button.onClick = [kind] { AskToUnlock(kind); };
    }
    return button;
}
} // namespace

void ShowItemStackMenu()
{
    GenericMenuConfig cfg;
    cfg.id = "item-stacks";
    cfg.title = Wide(Tx("Item stacks", "Xếp chồng đồ"));
    for (const ItemStackKind& kind : StackLimits().Kinds())
        cfg.buttons.push_back(KindButton(kind));

    GenericMenuConfig::MenuButton close;
    close.label = I18N::Game::Close388;
    close.compact = true;
    close.dismiss = true;
    cfg.buttons.push_back(std::move(close));
    if (g_pGenericMenuDialog == nullptr)
        return;
    g_pGenericMenuDialog->Show(std::move(cfg));
}

void ShowItemStackAnswer()
{
    if (const std::string message = StackLimits().TakeMessage(); !message.empty())
        CreateOkMessageBox(Wide(message).c_str());
}
} // namespace mu::ui::window
