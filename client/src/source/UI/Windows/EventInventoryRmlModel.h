#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct RummySlotUiRow
{
    int index = 0;
    bool selected = false;

    bool operator==(const RummySlotUiRow&) const = default;
};

struct EventInventoryRmlModel
{
    float textPx = 0.f;
    Rml::String title;
    Rml::String exitTooltip;
    Rml::String hintText;
    Rml::String inventoryLabel;
    Rml::String comingSoonLabel;
    Rml::String comingSoonText;
    Rml::String btnStatusLabel;
    Rml::String btnCombineLabel;
    Rml::String btnStartLabel;
    Rml::String btnFinishLabel;
    Rml::String selectPrompt;
    Rml::String btnMatchLabel;
    bool canMatch = false;

    std::vector<RummySlotUiRow> slots;
};
} // namespace mu::ui::window
