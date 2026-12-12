#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct StoreSearchUiRow
{
    Rml::String name;
    Rml::String where;
    int sellerId = 0;
    bool nearby = false; // in view: "Inspect"; otherwise "Walk there to buy"
    bool excellent = false;

    bool operator==(const StoreSearchUiRow&) const = default;
};

struct StoreSearchRmlModel
{
    float textPx = 0.f;
    Rml::String title;
    Rml::String exitTooltip;
    Rml::String searchLabel;
    Rml::String searchButton;
    Rml::String introText;
    Rml::String statusText;
    bool statusError = false; // an error (red); otherwise a neutral notice such as the partial search
    Rml::String emptyText;
    Rml::String moreText;
    Rml::String inspectLabel;
    Rml::String walkLabel;
    Rml::String query;
    bool searched = false;

    std::vector<StoreSearchUiRow> results;
};
} // namespace mu::ui::window
