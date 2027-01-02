#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace mu::ui::hnmo
{
struct TeleportDestItem
{
    Rml::String id;
    Rml::String name;
    Rml::String reqs;
    Rml::String reason;
    Rml::String warpLabel;
    bool eligible = false;
    bool hasReason = false;
    bool operator==(const TeleportDestItem&) const = default;
};

struct TeleportNpcRmlModel
{
    bool enabled = true;
    bool hasEvent = false;
    bool eventOk = false;
    bool isEmpty = false;
    Rml::String title;
    Rml::String summary;
    Rml::String eventText;
    Rml::String emptyLabel;
    Rml::String disabledLabel;
    Rml::String closeLabel;
    std::vector<TeleportDestItem> destinations;
};

// In-game Teleport NPC dialog (C1 F5 4A / C2 F5 4B), 1:1 with web teleportNpcWindow.ts.
// Opened automatically on C2 F5 4B (open: true) when talking to the configured Teleport NPC.
class CHnmoTeleportNpcWindow
{
public:
    static CHnmoTeleportNpcWindow& Instance();
    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    void ResetSession();

    bool HandlePacket(const std::uint8_t* data, std::size_t size);

private:
    CHnmoTeleportNpcWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, TeleportNpcRmlModel& model);
    void RefreshLabels();
    void DirtyAll();
    void SendCommand(std::uint8_t action, const std::string& destinationId);

    UI::RmlBridge::ThemedView<TeleportNpcRmlModel> m_View{
        "teleport_npc_window",
        [this](Rml::DataModelConstructor& c, TeleportNpcRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/teleport_npc_window.rml"}}};
    bool m_Open = false;
};
} // namespace mu::ui::hnmo
