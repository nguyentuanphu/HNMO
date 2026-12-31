#pragma once

#include "UI/RmlBridge/RmlThemedView.h"

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace mu::ui::hnmo
{
struct NpcBuyBackRowItem
{
    Rml::String entryId;
    Rml::String title;
    Rml::String summary;
    bool operator==(const NpcBuyBackRowItem&) const = default;
};

struct NpcBuyBackRmlModel
{
    bool isEmpty = true;
    Rml::String title;
    Rml::String noteLabel;
    Rml::String statusText;
    Rml::String emptyLabel;
    Rml::String buyLabel;
    Rml::String refreshLabel;
    Rml::String closeLabel;
    std::vector<NpcBuyBackRowItem> rows;
};

class CHnmoNpcBuyBackWindow
{
public:
    static CHnmoNpcBuyBackWindow& Instance();

    void OnShopOpened();
    void OnShopClosed();
    void Open();
    void Close();
    bool HandlePacket(const std::uint8_t* data, std::size_t size);
    bool IsOpen() const { return m_Open; }

private:
    CHnmoNpcBuyBackWindow() = default;
    void BindModel(Rml::DataModelConstructor& c, NpcBuyBackRmlModel& model);
    void RefreshLabels();
    void SendRequest(const std::string& jsonPayload);

    bool m_Open = false;
    bool m_ShopOpen = false;
    UI::RmlBridge::ThemedView<NpcBuyBackRmlModel> m_View{
        "npc_buyback_window",
        [this](Rml::DataModelConstructor& c, NpcBuyBackRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/npc_buyback_window.rml"}}};
};
} // namespace mu::ui::hnmo
