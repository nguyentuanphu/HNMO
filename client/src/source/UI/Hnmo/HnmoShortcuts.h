#pragma once

#include <string_view>

namespace mu::ui::hnmo
{
// A window and its key: 'J', 'Shift+T', 'Alt+G' or 'Ctrl+P'.
struct WindowShortcut
{
    const char* name; // as in HnmoWindows(), or a window of HnmoShortcutWindows.cpp
    const char* key;
};

// The same keys as in the web game: client/web/src/game/windowKeys.ts holds the same list, and
// client/web/tests/window-keys.test.mjs compares the two. Sorted as the help shows them: single keys, Shift, Alt, Ctrl.
inline constexpr WindowShortcut kWindowShortcuts[] = {
    {"missions", "J"},
    {"timetable", "H"},
    {"worldBosses", "N"},
    {"onboarding", "Y"},
    {"settings", "O"},
    {"community", "K"},
    {"luckyNumber", "L"},
    {"chatCommands", "Shift+J"},
    {"market", "Shift+T"},
    {"escrow", "Shift+C"},
    {"jewelBank", "Shift+B"},
    {"seasonPlan", "Shift+V"},
    {"topRaces", "Shift+D"},
    {"leftovers", "Shift+O"},
    {"rankings", "Shift+H"},
    {"giftCodes", "Shift+X"},
    {"guildLevels", "Shift+G"},
    {"partyOptions", "Shift+P"},
    {"mountChain", "Shift+U"},
    {"marriage", "Shift+M"},
    {"addStats", "Shift+A"},
    {"news", "Shift+N"},
    {"giftBox", "Alt+G"},
    {"vip", "Alt+U"},
    {"arena", "Alt+A"},
    {"bugReport", "Alt+B"},
    {"topUpMilestones", "Alt+T"},
    {"muun", "Alt+N"},
    {"gremoryCase", "Alt+K"},
    {"matching", "Alt+L"},
    {"storeSearch", "Alt+S"},
    {"eventInventory", "Alt+E"},
    {"pentagram", "Ctrl+P"},
};

constexpr char LetterOf(const WindowShortcut& shortcut)
{
    return std::string_view(shortcut.key).back();
}

// Whether the shortcut is meant by its letter with these keys held. A letter alone ignores Ctrl, which players hold to
// attack others; AltGr (Ctrl and Alt) writes its letter and is no shortcut.
constexpr bool Matches(const WindowShortcut& shortcut, char letter, bool alt, bool shift, bool ctrl)
{
    const std::string_view key = shortcut.key;
    if (key.back() != letter)
        return false;
    if (key.starts_with("Alt+"))
        return alt && !shift && !ctrl;
    if (key.starts_with("Shift+"))
        return shift && !alt && !ctrl;
    if (key.starts_with("Ctrl+"))
        return ctrl && !alt && !shift;
    return !alt && !shift;
}

// The window a letter asks for; nullptr when none does. A shortcut with a held key goes before the letter alone.
constexpr const WindowShortcut* ShortcutOf(char letter, bool alt, bool shift, bool ctrl)
{
    const WindowShortcut* plain = nullptr;
    for (const WindowShortcut& shortcut : kWindowShortcuts)
    {
        if (!Matches(shortcut, letter, alt, shift, ctrl))
            continue;
        if (std::string_view(shortcut.key).size() > 1)
            return &shortcut;
        plain = &shortcut;
    }
    return plain;
}

// K and L belong to the bag (its extension, the repair) while the bag is open.
constexpr bool NeedsClosedBag(const WindowShortcut& shortcut)
{
    const std::string_view key = shortcut.key;
    return key == "K" || key == "L";
}

// The key of a window; empty when it has none.
constexpr std::string_view KeyOfWindow(std::string_view name)
{
    for (const WindowShortcut& shortcut : kWindowShortcuts)
    {
        if (name == shortcut.name)
            return shortcut.key;
    }
    return {};
}

// Whether a letter's own window may open. Ctrl stays allowed: players hold it to attack others.
constexpr bool IsPlainLetter(bool alt, bool shift)
{
    return !alt && !shift;
}
} // namespace mu::ui::hnmo
