#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct GremoryCaseUiRow
{
    Rml::String id;
    Rml::String name;
    Rml::String meta;
    Rml::String claimLabel;
    bool disabled = false;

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
    Rml::String refreshLabel;
    Rml::String statusText;
    Rml::String emptyText;
    int activeTab = 0;

    std::vector<GremoryCaseUiRow> items;
};
} // namespace mu::ui::window
