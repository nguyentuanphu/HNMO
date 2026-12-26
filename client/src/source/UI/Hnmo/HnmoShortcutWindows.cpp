#include "stdafx.h"
#include "UI/Hnmo/HnmoShortcutWindows.h"

#include "GameLogic/Commands/ChatCommandCatalog.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "UI/Core/WindowCommon.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/Hnmo/HnmoWindowList.h"

namespace mu::ui::hnmo
{
namespace
{
// The windows of the list which are not HNMO documents.
struct GameWindow
{
    const char* name;
    const char* en;
    const char* vi;
    DWORD window;
    bool (*offered)();
};

bool Always()
{
    return true;
}

bool OnSeasonNine()
{
    return GameLogic::SeasonNine::ClientState().IsSeasonNineRealm();
}

// Only servers which offer their chat commands have something to show.
bool HasChatCommands()
{
    return GameLogic::Commands::Catalog().IsAvailable();
}

const GameWindow kGameWindows[] = {
    {"chatCommands", "Chat commands", "Lệnh chat", mu::ui::window::INTERFACE_COMMAND_LIST, HasChatCommands},
    // The game's own option window holds the settings of the desktop client.
    {"settings", "Settings", "Cài đặt", mu::ui::window::INTERFACE_OPTION, Always},
    {"pentagram", "Pentagram", "Pentagram", mu::ui::window::INTERFACE_PENTAGRAM, OnSeasonNine},
    {"muun", "Muun", "Muun", mu::ui::window::INTERFACE_MUUN, OnSeasonNine},
    {"gremoryCase", "Gremory Case", "Kho Thưởng Gremory", mu::ui::window::INTERFACE_GREMORY_CASE, OnSeasonNine},
    {"matching", "Party and guild matching", "Tìm tổ đội và bang hội", mu::ui::window::INTERFACE_MATCHING,
     OnSeasonNine},
    {"storeSearch", "Store search", "Tìm cửa hàng", mu::ui::window::INTERFACE_STORE_SEARCH, OnSeasonNine},
    {"eventInventory", "Event bag", "Túi sự kiện", mu::ui::window::INTERFACE_EVENT_INVENTORY, OnSeasonNine},
};

const GameWindow* GameWindowOf(const WindowShortcut& shortcut)
{
    for (const GameWindow& window : kGameWindows)
    {
        if (std::string_view(window.name) == shortcut.name)
            return &window;
    }
    return nullptr;
}

const HnmoWindow* HnmoWindowOf(const WindowShortcut& shortcut)
{
    for (const HnmoWindow& window : HnmoWindows())
    {
        if (std::string_view(window.name) == shortcut.name)
            return &window;
    }
    return nullptr;
}
} // namespace

std::string ShortcutName(const WindowShortcut& shortcut)
{
    if (const GameWindow* window = GameWindowOf(shortcut))
        return Tx(window->en, window->vi);
    const HnmoWindow* window = HnmoWindowOf(shortcut);
    return window != nullptr ? Tx(window->en, window->vi) : std::string{};
}

bool ShortcutOffered(const WindowShortcut& shortcut)
{
    if (const GameWindow* window = GameWindowOf(shortcut))
        return window->offered();
    const HnmoWindow* window = HnmoWindowOf(shortcut);
    return window != nullptr && OffersNow(*window);
}

void ToggleShortcutWindow(const WindowShortcut& shortcut)
{
    if (const GameWindow* window = GameWindowOf(shortcut))
        g_pNewUISystem->Toggle(window->window);
    else if (const HnmoWindow* hnmo = HnmoWindowOf(shortcut))
        ToggleHnmoWindow(*hnmo);
}

bool PlainLetterPressed(int key)
{
    return IsPlainLetter(mu::ui::window::IsRepeat(VK_MENU), mu::ui::window::IsRepeat(VK_SHIFT)) &&
           mu::ui::window::IsPress(key);
}
} // namespace mu::ui::hnmo
