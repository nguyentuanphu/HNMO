#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct WindowMenuRowEntry
{
    Rml::String label;
    int index = 0; // CWindowMenu::MenuEntry

    bool operator==(const WindowMenuRowEntry& other) const { return label == other.label && index == other.index; }
};

struct WindowMenuRmlModel
{
    float textPx = 0.f; // native text size in physical px (RmlNativeTextSize.h)
    bool compact = false;

    std::vector<WindowMenuRowEntry> rows;
    // The Season 9 windows, in their own box above the six (empty off a Season 9 Realm).
    std::vector<WindowMenuRowEntry> s9Rows;
    // The HNMO windows of this Realm, in two columns left of the six.
    std::vector<WindowMenuRowEntry> hnmoLeft;
    std::vector<WindowMenuRowEntry> hnmoRight;
};
} // namespace mu::ui::window
