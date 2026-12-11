#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct StoreSearchUiRow
{
    int playerKey = 0;
    Rml::String seller;
    Rml::String title;

    bool operator==(const StoreSearchUiRow&) const = default;
};

struct StoreSearchRmlModel
{
    float textPx = 0.f;
    Rml::String title;
    Rml::String exitTooltip;
    Rml::String refreshLabel;
    Rml::String inspectLabel;
    Rml::String emptyText;
    Rml::String query;

    std::vector<StoreSearchUiRow> stores;
};
} // namespace mu::ui::window
