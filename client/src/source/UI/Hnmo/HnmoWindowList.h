#pragma once

#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include <span>
#include <string>
#include <string_view>

namespace mu::ui::hnmo
{
// One HNMO window: what the window menu (U) calls it and how it opens.
struct HnmoWindow
{
    const char* name;     // as in the server's list of windows which are off (HnmoWindowSwitches.cs)
    const char* document; // its .rml without the ending
    const char* en;
    const char* vi;
    bool classic;       // Classic 0.97d has it
    bool arena;         // the Arena answers it
    const char* closed; // why the menu doesn't offer it yet; nullptr when it does
    void (*open)();
    void (*close)();
    bool (*isOpen)();
};

// All of them, in the order of the web game's menu.
std::span<const HnmoWindow> HnmoWindows();

// Whether the menu offers the window in this realm; `off` is the server's word that the host switched it off.
constexpr bool Offers(const HnmoWindow& window, GameLogic::SeasonNine::RealmKey realm, bool off)
{
    using GameLogic::SeasonNine::RealmKey;
    if (window.closed != nullptr || off)
        return false;
    if (realm == RealmKey::Arena)
        return window.arena;
    return realm != RealmKey::Classic || window.classic;
}

// The same for the realm the player is in now.
bool OffersNow(const HnmoWindow& window);

// The window's row in the window menu: its name, and its key when it has one.
std::string MenuLabel(const HnmoWindow& window);

// Opens the window, or closes it when it is open.
void ToggleHnmoWindow(const HnmoWindow& window);

// Closes the open HNMO windows; false when none was open.
bool CloseHnmoWindows();

// Resets per-session HNMO window state on disconnect or logout.
void ResetHnmoSessions();

// They share one place on the screen: when another one opens, by key, menu, link or packet, the one before it closes.
// Runs once per frame.
void KeepOneHnmoWindow();
} // namespace mu::ui::hnmo
