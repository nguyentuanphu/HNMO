#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct MatchingUiRow
{
    Rml::String title;
    Rml::String meta;

    bool operator==(const MatchingUiRow&) const = default;
};

struct MatchingRmlModel
{
    float textPx = 0.f;
    Rml::String title;
    Rml::String exitTooltip;
    Rml::String tabPartyLabel;
    Rml::String tabGuildLabel;
    Rml::String postLabel;
    Rml::String emptyText;
    Rml::String query;
    int activeTab = 0;

    std::vector<MatchingUiRow> listings;
};
} // namespace mu::ui::window
