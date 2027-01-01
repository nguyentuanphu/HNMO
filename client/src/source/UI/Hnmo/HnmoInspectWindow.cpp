// <copyright file="HnmoInspectWindow.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "stdafx.h"
#include "UI/Hnmo/HnmoInspectWindow.h"

#include "Audio/DSPlaySound.h"
#include "Core/Text/Utf8.h"
#include "Data/GameConfig/GameConfig.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInventory.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/Event.h>

#include <cstdio>
#include <string>

namespace mu::ui::hnmo
{
namespace
{
using ::SyncField;

std::string_view ActiveRealmCode()
{
    const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
    switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
    {
    case GameLogic::SeasonNine::RealmKey::Classic:
        return "classic";
    case GameLogic::SeasonNine::RealmKey::SeasonNine:
        return "s9";
    case GameLogic::SeasonNine::RealmKey::Arena:
        return "arena";
    case GameLogic::SeasonNine::RealmKey::SeasonSix:
    default:
        return s9State.IsClassicRealm()
            ? "classic"
            : (s9State.IsSeasonNineRealm() ? "s9" : "s6.3");
    }
}
} // namespace

CHnmoInspectWindow::CHnmoInspectWindow()
{
    for (std::size_t i = 0; i < UI::QoL::kInspectSlotCount; ++i)
    {
        m_SlotTargets[i] = std::make_unique<UI::Items::ItemCameraTarget>(
            [this, i](const Rml::Vector2f& offset, const Rml::Vector2f& size) { RenderSlot(i, offset, size); });
    }
}

CHnmoInspectWindow& CHnmoInspectWindow::Instance()
{
    static CHnmoInspectWindow s_instance;
    return s_instance;
}

void CHnmoInspectWindow::BindModel(Rml::DataModelConstructor& c, EquipmentInspectRmlModel& model)
{
    c.Bind("has_character", &model.hasCharacter);
    c.Bind("has_status", &model.hasStatus);
    c.Bind("show_slots", &model.showSlots);
    c.Bind("title", &model.title);
    c.Bind("header_text", &model.headerText);
    c.Bind("status_text", &model.statusText);
    c.Bind("privacy_label", &model.privacyLabel);
    c.Bind("close_label", &model.closeLabel);

    c.Bind("s0_label", &model.slotLabels[0]);
    c.Bind("s1_label", &model.slotLabels[1]);
    c.Bind("s2_label", &model.slotLabels[2]);
    c.Bind("s3_label", &model.slotLabels[3]);
    c.Bind("s4_label", &model.slotLabels[4]);
    c.Bind("s5_label", &model.slotLabels[5]);
    c.Bind("s6_label", &model.slotLabels[6]);
    c.Bind("s7_label", &model.slotLabels[7]);
    c.Bind("s8_label", &model.slotLabels[8]);
    c.Bind("s9_label", &model.slotLabels[9]);
    c.Bind("s10_label", &model.slotLabels[10]);
    c.Bind("s11_label", &model.slotLabels[11]);

    c.Bind("s0_item", &model.slotItems[0]);
    c.Bind("s1_item", &model.slotItems[1]);
    c.Bind("s2_item", &model.slotItems[2]);
    c.Bind("s3_item", &model.slotItems[3]);
    c.Bind("s4_item", &model.slotItems[4]);
    c.Bind("s5_item", &model.slotItems[5]);
    c.Bind("s6_item", &model.slotItems[6]);
    c.Bind("s7_item", &model.slotItems[7]);
    c.Bind("s8_item", &model.slotItems[8]);
    c.Bind("s9_item", &model.slotItems[9]);
    c.Bind("s10_item", &model.slotItems[10]);
    c.Bind("s11_item", &model.slotItems[11]);

    c.BindEventCallback("ei_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        Close();
    });
    c.BindEventCallback("ei_toggle_privacy", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        auto& inspectWin = UI::QoL::GlobalEquipmentInspectWindow();
        const std::string heroName = (Hero != nullptr) ? Core::Text::ToUtf8(Hero->ID) : std::string{};
        inspectWin.RequestSetPrivacy(ActiveRealmCode(), heroName, !inspectWin.HideMyEquipment(), false);
        PlayBuffer(SOUND_CLICK01);
    });
}

void CHnmoInspectWindow::RenderSlot(std::size_t slotIndex, const Rml::Vector2f& offset, const Rml::Vector2f& size)
{
    if (slotIndex >= m_SlotItems.size() || !m_SlotItems[slotIndex].filled)
    {
        return;
    }
    const auto& cached = m_SlotItems[slotIndex];
    RenderItem3D(offset.x, offset.y, size.x, size.y, cached.itemType, cached.itemLevel, 0, 0, false);
}

void CHnmoInspectWindow::Close()
{
    m_Open = false;
    UI::QoL::GlobalEquipmentInspectWindow().CloseModal(false);
    for (auto& target : m_SlotTargets)
    {
        if (target != nullptr)
        {
            target->Disable();
        }
    }
    if (Rml::ElementDocument* doc = m_View.Document(); doc != nullptr)
    {
        UI::RmlBridge::SyncDocumentVisibility(doc, false);
    }
}

void CHnmoInspectWindow::Sync()
{
    const auto& inspectWin = UI::QoL::GlobalEquipmentInspectWindow();
    if (!inspectWin.IsOpen())
    {
        if (m_Open)
        {
            m_Open = false;
            for (auto& target : m_SlotTargets)
            {
                if (target != nullptr)
                {
                    target->Disable();
                }
            }
            if (Rml::ElementDocument* doc = m_View.Document(); doc != nullptr)
            {
                UI::RmlBridge::SyncDocumentVisibility(doc, false);
            }
        }
        return;
    }

    m_Open = true;
    m_View.Ensure();
    Rml::ElementDocument* doc = m_View.Document();
    if (doc == nullptr)
    {
        return;
    }

    const bool vi = IsVietnamese();
    const std::string_view activeLocale = vi ? "vi" : "en";
    const auto vm = inspectWin.BuildViewModel(activeLocale, static_cast<int>(WindowWidth), static_cast<int>(WindowHeight));

    auto& b = m_View.Binder();
    SyncField(b, &EquipmentInspectRmlModel::title, "title", vm.titleText);
    SyncField(b, &EquipmentInspectRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));

    char privacyBuf[128]{};
    std::snprintf(
        privacyBuf, sizeof(privacyBuf), "%s: %s",
        vm.hideToggleLabel.c_str(),
        vm.hideMyEquipment ? (vi ? "BẬT" : "ON") : (vi ? "TẮT" : "OFF"));
    SyncField(b, &EquipmentInspectRmlModel::privacyLabel, "privacy_label", Rml::String(privacyBuf));

    const bool hasChar = vm.character.has_value() && !vm.hiddenByTarget;
    SyncField(b, &EquipmentInspectRmlModel::hasCharacter, "has_character", hasChar);
    if (hasChar)
    {
        char headerBuf[192]{};
        if (vm.character->guildName.has_value() && !vm.character->guildName->empty())
        {
            std::snprintf(
                headerBuf, sizeof(headerBuf), "%s (Lv.%d R.%d) - %s",
                vm.character->characterName.c_str(),
                vm.character->level,
                vm.character->resetCount,
                vm.character->guildName->c_str());
        }
        else
        {
            std::snprintf(
                headerBuf, sizeof(headerBuf), "%s (Lv.%d R.%d)",
                vm.character->characterName.c_str(),
                vm.character->level,
                vm.character->resetCount);
        }
        SyncField(b, &EquipmentInspectRmlModel::headerText, "header_text", Rml::String(headerBuf));
    }

    const bool hasStatus = vm.hiddenByTarget || !vm.statusMessage.empty();
    SyncField(b, &EquipmentInspectRmlModel::hasStatus, "has_status", hasStatus);
    SyncField(b, &EquipmentInspectRmlModel::statusText, "status_text", Rml::String(vm.statusMessage));

    const bool showSlots = !vm.hiddenByTarget;
    SyncField(b, &EquipmentInspectRmlModel::showSlots, "show_slots", showSlots);

    const auto& labels = UI::QoL::EquipmentInspectWindow::CanonicalSlotLabels();
    static constexpr std::array<const char*, UI::QoL::kInspectSlotCount> kLabelNames = {
        "s0_label", "s1_label", "s2_label", "s3_label", "s4_label", "s5_label",
        "s6_label", "s7_label", "s8_label", "s9_label", "s10_label", "s11_label"};
    static constexpr std::array<const char*, UI::QoL::kInspectSlotCount> kItemNames = {
        "s0_item", "s1_item", "s2_item", "s3_item", "s4_item", "s5_item",
        "s6_item", "s7_item", "s8_item", "s9_item", "s10_item", "s11_item"};

    auto& model = m_View.GetModel();
    bool anySlotDirty = false;
    for (std::size_t i = 0; i < UI::QoL::kInspectSlotCount; ++i)
    {
        const auto& meta = labels[i];
        const Rml::String nextLabel = vi ? meta.labelVi.data() : meta.labelEn.data();
        if (model.slotLabels[i] != nextLabel)
        {
            model.slotLabels[i] = nextLabel;
            b.MarkDirty(kLabelNames[i]);
            anySlotDirty = true;
        }

        CachedSlotItem cached{};
        Rml::String nextItem = vi ? "Trống" : "Empty";
        if (showSlots)
        {
            for (const auto& item : vm.slots)
            {
                if (item.slotIndex == meta.slotIndex)
                {
                    const std::string& itemName = (vi && !item.itemNameVi.empty()) ? item.itemNameVi : item.itemNameEn;
                    char buf[192]{};
                    if (item.upgradeLevel > 0)
                        std::snprintf(buf, sizeof(buf), "%s +%d", itemName.c_str(), item.upgradeLevel);
                    else
                        std::snprintf(buf, sizeof(buf), "%s", itemName.c_str());
                    nextItem = buf;
                    cached.filled = true;
                    cached.itemType = item.itemGroup * MAX_ITEM_INDEX + item.itemNumber;
                    cached.itemLevel = item.upgradeLevel << 3;
                    break;
                }
            }
        }
        m_SlotItems[i] = cached;

        if (model.slotItems[i] != nextItem)
        {
            model.slotItems[i] = nextItem;
            b.MarkDirty(kItemNames[i]);
            anySlotDirty = true;
        }
    }
    (void)anySlotDirty;

    UI::RmlBridge::SyncDocumentVisibility(doc, true);

    for (std::size_t i = 0; i < UI::QoL::kInspectSlotCount; ++i)
    {
        Rml::Element* icon = doc->GetElementById("inspect_icon_" + std::to_string(i));
        if (icon == nullptr || m_SlotTargets[i] == nullptr)
        {
            continue;
        }
        const bool filled = showSlots && m_SlotItems[i].filled;
        icon->SetClass("hidden", !filled);
        m_SlotTargets[i]->Sync(icon, filled);
    }
}
} // namespace mu::ui::hnmo
