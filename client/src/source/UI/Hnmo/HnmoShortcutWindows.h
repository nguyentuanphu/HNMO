#pragma once

#include "UI/Hnmo/HnmoShortcuts.h"

#include <string>

namespace mu::ui::hnmo
{
// The window's name in the player's language, without the key.
std::string ShortcutName(const WindowShortcut& shortcut);

// Whether this realm and this host offer the window; its key does nothing otherwise.
bool ShortcutOffered(const WindowShortcut& shortcut);

// Opens the window, or closes it when it is open.
void ToggleShortcutWindow(const WindowShortcut& shortcut);

// Whether a letter was pressed alone, so that its Alt and Shift variants stay with their own windows.
bool PlainLetterPressed(int key);
} // namespace mu::ui::hnmo
