#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct RummySlotUiRow
{
    int index = 0;
    bool selected = false;
    bool occupied = false;
    Rml::String label;
    Rml::String art; // classes of the card's picture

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
    Rml::String btnThrowLabel;
    Rml::String rummySummary;
    Rml::String statusText;
    bool eventEnabled = true;
    bool gameActive = false;
    bool inFlight = false;
    bool canMatch = false;
    bool canThrow = false;

    std::vector<RummySlotUiRow> slots;
};
} // namespace mu::ui::window
