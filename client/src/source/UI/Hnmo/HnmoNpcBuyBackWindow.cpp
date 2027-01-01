#include "stdafx.h"
#include "UI/Hnmo/HnmoNpcBuyBackWindow.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

#include <algorithm>
#include <cstdio>

namespace mu::ui::hnmo
{
CHnmoNpcBuyBackWindow& CHnmoNpcBuyBackWindow::Instance()
{
    static CHnmoNpcBuyBackWindow s_instance;
    return s_instance;
}

void CHnmoNpcBuyBackWindow::OnShopOpened()
{
    m_ShopOpen = true;
    SendRequest("{\"action\":\"list\"}");
}

void CHnmoNpcBuyBackWindow::OnShopClosed()
{
    m_ShopOpen = false;
    Close();
}

void CHnmoNpcBuyBackWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    SendRequest("{\"action\":\"list\"}");
}

void CHnmoNpcBuyBackWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoNpcBuyBackWindow::SendRequest(const std::string& jsonPayload)
{
    if (SocketClient == nullptr)
        return;
    const std::size_t totalLen = 5 + jsonPayload.size();
    if (totalLen > 0xFFFFu)
        return;
    std::vector<BYTE> packet(totalLen);
    packet[0] = 0xC2;
    packet[1] = static_cast<BYTE>((totalLen >> 8) & 0xFFu);
    packet[2] = static_cast<BYTE>(totalLen & 0xFFu);
    packet[3] = 0xF5;
    packet[4] = 0x7B;
    std::copy(jsonPayload.begin(), jsonPayload.end(), packet.begin() + 5);
    SocketClient->Send(packet.data(), static_cast<int32_t>(packet.size()));
}

void CHnmoNpcBuyBackWindow::BindModel(Rml::DataModelConstructor& c, NpcBuyBackRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<NpcBuyBackRowItem>();
    rowStruct.RegisterMember("entry_id", &NpcBuyBackRowItem::entryId);
    rowStruct.RegisterMember("title", &NpcBuyBackRowItem::title);
    rowStruct.RegisterMember("summary", &NpcBuyBackRowItem::summary);
    c.RegisterArray<std::vector<NpcBuyBackRowItem>>();

    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("note_label", &model.noteLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("buy_label", &model.buyLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("bb_buy", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.empty())
            return;
        const std::string id = args[0].Get<Rml::String>();
        if (id.empty())
            return;
        nlohmann::json req;
        req["action"] = "buyback";
        req["entryId"] = id;
        SendRequest(req.dump());
    });
    c.BindEventCallback("bb_refresh", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        SendRequest("{\"action\":\"list\"}");
    });
    c.BindEventCallback("bb_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        Close();
    });
}

void CHnmoNpcBuyBackWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &NpcBuyBackRmlModel::title, "title", Tx("NPC Buy-Back", "Mua lại NPC"));
    SyncField(b, &NpcBuyBackRmlModel::noteLabel, "note_label", Tx("The list is emptied when you leave the game.", "Danh sách sẽ được xóa khi bạn rời khỏi game."));
    SyncField(b, &NpcBuyBackRmlModel::emptyLabel, "empty_label", Tx("No recently sold items.", "Chưa có vật phẩm vừa bán."));
    SyncField(b, &NpcBuyBackRmlModel::buyLabel, "buy_label", Tx("Buy Back", "Mua lại"));
    SyncField(b, &NpcBuyBackRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Làm mới"));
    SyncField(b, &NpcBuyBackRmlModel::closeLabel, "close_label", Tx("Close", "Đóng"));
}

bool CHnmoNpcBuyBackWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;

    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();

    const bool enabled = JsonBool(j, "enabled");
    const std::string status = JsonStr(j, "status");
    const std::string notice = JsonBoth(j, "message");

    std::vector<NpcBuyBackRowItem> rows;
    if (enabled && j.contains("entries") && j["entries"].is_array())
    {
        for (const auto& entry : j["entries"])
        {
            const std::string id = JsonStr(entry, "entryId");
            std::string name = JsonStr(entry, "itemName", "Item");
            const int level = JsonInt(entry, "level");
            if (level > 0)
                name += " +" + std::to_string(level);
            if (JsonBool(entry, "isExcellent"))
                name += " [Exc]";
            if (JsonBool(entry, "isAncient"))
                name += " [Anc]";
            if (JsonBool(entry, "hasSkill"))
                name += " [Skill]";

            const auto cost = JsonLong(entry, "buyBackZenCost");
            const int expires = (std::max)(0, JsonInt(entry, "expiresInSeconds"));
            char timeBuf[32]{};
            std::snprintf(timeBuf, sizeof(timeBuf), "%dm%02ds", expires / 60, expires % 60);
            const std::string summary = Grouped(cost) + " Zen - " + std::string(timeBuf);
            rows.push_back({id, name, summary});
        }
    }

    SyncField(b, &NpcBuyBackRmlModel::statusText, "status_text", status != "List" ? notice : std::string{});
    SyncField(b, &NpcBuyBackRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &NpcBuyBackRmlModel::rows, "rows", std::move(rows));

    if (m_ShopOpen && enabled && !m_View.GetModel().rows.empty() && !m_Open)
    {
        m_Open = true;
        UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    }
    return true;
}
} // namespace mu::ui::hnmo
