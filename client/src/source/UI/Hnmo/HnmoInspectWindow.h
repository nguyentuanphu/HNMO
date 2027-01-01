// <copyright file="HnmoInspectWindow.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include "UI/Inventory/ItemCameraTarget.h"
#include "UI/QoL/EquipmentInspectWindow.h"
#include "UI/RmlBridge/RmlThemedView.h"

#include <RmlUi/Core/DataModelHandle.h>
#include <RmlUi/Core/Types.h>

#include <array>
#include <memory>

namespace mu::ui::hnmo
{
struct EquipmentInspectRmlModel
{
    bool hasCharacter = false;
    bool hasStatus = false;
    bool showSlots = false;
    Rml::String title;
    Rml::String headerText;
    Rml::String statusText;
    Rml::String privacyLabel;
    Rml::String closeLabel;
    std::array<Rml::String, UI::QoL::kInspectSlotCount> slotLabels;
    std::array<Rml::String, UI::QoL::kInspectSlotCount> slotItems;
};

/// Framed RmlUi window for Equipment Inspect (`equipment_inspect_window.rml`) across all 4 seasons.
/// Uses the shared `hnmo_window` game-art frame and renders live 3D game item pictures via `ItemCameraTarget`.
class CHnmoInspectWindow
{
public:
    static CHnmoInspectWindow& Instance();

    /// Synchronizes visibility, bound text, and 3D item targets with `GlobalEquipmentInspectWindow()`.
    void Sync();
    void Close();
    bool IsOpen() const noexcept { return m_Open; }

private:
    struct CachedSlotItem
    {
        bool filled = false;
        int itemType = -1;
        int itemLevel = 0;
    };

    CHnmoInspectWindow();
    void BindModel(Rml::DataModelConstructor& c, EquipmentInspectRmlModel& model);
    void RenderSlot(std::size_t slotIndex, const Rml::Vector2f& offset, const Rml::Vector2f& size);

    bool m_Open = false;
    std::array<CachedSlotItem, UI::QoL::kInspectSlotCount> m_SlotItems{};
    std::array<std::unique_ptr<UI::Items::ItemCameraTarget>, UI::QoL::kInspectSlotCount> m_SlotTargets{};
    UI::RmlBridge::ThemedView<EquipmentInspectRmlModel> m_View{
        "equipment_inspect_window",
        [this](Rml::DataModelConstructor& c, EquipmentInspectRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/equipment_inspect_window.rml"}}};
};
} // namespace mu::ui::hnmo
