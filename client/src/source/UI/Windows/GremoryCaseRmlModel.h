#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct GremoryCaseUiRow
{
    int id = 0;
    Rml::String name;
    Rml::String meta;

    bool operator==(const GremoryCaseUiRow&) const = default;
};

struct GremoryCaseRmlModel
{
    float textPx = 0.f;
    Rml::String title;
    Rml::String exitTooltip;
    Rml::String hintText;
    Rml::String tabCharLabel;
    Rml::String tabAcctLabel;
    Rml::String claimLabel;
    Rml::String emptyText;
    int activeTab = 0;

    std::vector<GremoryCaseUiRow> items;
};
} // namespace mu::ui::window
