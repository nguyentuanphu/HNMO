#include "stdafx.h"
#include "UI/Hnmo/HnmoDropGuideWindow.h"

#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

namespace mu::ui::hnmo
{
namespace
{
constexpr std::uint8_t kRequestSubCode = 0x89;
constexpr std::uint8_t kResponseSubCode = 0x8A;
} // namespace

CHnmoDropGuideWindow& CHnmoDropGuideWindow::Instance()
{
    static CHnmoDropGuideWindow s_instance;
    return s_instance;
}

void CHnmoDropGuideWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoDropGuideWindow::OpenForItem(int group, int number)
{
    Open();
    SendQuery(group, number, {});
}

void CHnmoDropGuideWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoDropGuideWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoDropGuideWindow::ResetSession()
{
    Close();
    auto& m = m_View.GetModel();
    m.results.clear();
    m.rows.clear();
    m.itemTitle.clear();
    m.query.clear();
    m.hasResults = false;
    m.isEmpty = true;
    m.loading = false;
    m_Enabled = false;
    DirtyAll();
}

void CHnmoDropGuideWindow::ProbeEnabled()
{
    SendQuery(-1, -1, {});
}

void CHnmoDropGuideWindow::SendQuery(int group, int number, const std::string& q)
{
    if (SocketClient == nullptr)
        return;

    nlohmann::json req;
    if (group >= 0 && number >= 0)
    {
        req["group"] = group;
        req["number"] = number;
    }
    if (!q.empty())
    {
        req["q"] = q;
    }

    const std::string payload = req.dump();
    const std::size_t totalLen = 5 + payload.size();
    if (totalLen > 0xFFFFu)
        return;

    std::vector<BYTE> packet(totalLen);
    packet[0] = 0xC2;
    packet[1] = static_cast<BYTE>((totalLen >> 8) & 0xFFu);
    packet[2] = static_cast<BYTE>(totalLen & 0xFFu);
    packet[3] = 0xF5;
    packet[4] = kRequestSubCode;
    std::copy(payload.begin(), payload.end(), packet.begin() + 5);
    SocketClient->Send(packet.data(), static_cast<int32_t>(packet.size()));

    auto& m = m_View.GetModel();
    m.loading = true;
    DirtyAll();
}

bool CHnmoDropGuideWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size < 6 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != kResponseSubCode)
        return false;

    nlohmann::json root;
    if (!ParseF5JsonPacket(data, size, root))
        return true;

    m_View.Ensure();
    auto& m = m_View.GetModel();
    m.loading = false;
    m.results.clear();
    m.rows.clear();

    if (root.contains("enabled") && root["enabled"].is_boolean())
    {
        m_Enabled = root["enabled"].get<bool>();
        if (!m_Enabled)
        {
            m.hasResults = false;
            m.itemTitle.clear();
            m.isEmpty = true;
            m.emptyLabel = Tx("Drop guide is turned off by the server host.", "Nơi rơi đồ hiện đang được chủ server tắt.");
            DirtyAll();
            return true;
        }
    }

    m.emptyLabel = Tx("Search an item to see where it drops.", "Tìm tên vật phẩm để xem nơi rơi.");

    if (root.contains("results") && root["results"].is_array())
    {
        for (const auto& entry : root["results"])
        {
            m.results.push_back({
                JsonInt(entry, "group"),
                JsonInt(entry, "number"),
                JsonBoth(entry, "name"),
            });
        }
    }
    m.hasResults = !m.results.empty();

    if (root.contains("item") && root["item"].is_object())
    {
        m.itemTitle = JsonBoth(root["item"], "name");
    }
    else
    {
        m.itemTitle.clear();
    }

    if (root.contains("sources") && root["sources"].is_array())
    {
        for (const auto& src : root["sources"])
        {
            const std::string monster = JsonBoth(src, "monster");
            const int level = JsonInt(src, "level");
            std::string sub = monster;
            if (level > 0)
                sub += " (Lv " + std::to_string(level) + ")";
            const bool monsterPool = JsonBool(src, "monsterPool");
            m.rows.push_back({
                JsonBoth(src, "map"),
                sub,
                monsterPool ? Tx("Monster drop", "Rơi từ quái") : Tx("Map pool", "Rơi theo bản đồ"),
            });
        }
    }

    if (root.contains("worldPools") && root["worldPools"].is_array())
    {
        for (const auto& pool : root["worldPools"])
        {
            const int minL = JsonInt(pool, "minLevel");
            const int maxL = JsonInt(pool, "maxLevel");
            const std::string range = maxL > 0 ? ("Lv " + std::to_string(minL) + "-" + std::to_string(maxL))
                                               : ("Lv " + std::to_string(minL) + "+");
            m.rows.push_back({
                Tx("All active maps", "Toàn bản đồ"),
                JsonBoth(pool, "name"),
                range,
            });
        }
    }

    if (root.contains("foundInBoxes") && root["foundInBoxes"].is_array())
    {
        for (const auto& box : root["foundInBoxes"])
        {
            const int lvl = JsonInt(box, "level");
            std::string name = JsonBoth(box, "name");
            if (lvl > 0)
                name += " +" + std::to_string(lvl);
            m.rows.push_back({
                Tx("Box / event", "Hộp / sự kiện"),
                name,
                Tx("Open box", "Mở hộp"),
            });
        }
    }

    m.isEmpty = m.rows.empty();
    if (m.isEmpty && !m.itemTitle.empty())
    {
        m.emptyLabel = Tx("No active drop sources found.", "Không tìm thấy nguồn rơi đang hoạt động.");
    }
    DirtyAll();
    return true;
}

void CHnmoDropGuideWindow::DirtyAll()
{
    m_View.MarkDirty("is_empty");
    m_View.MarkDirty("has_results");
    m_View.MarkDirty("title");
    m_View.MarkDirty("query");
    m_View.MarkDirty("search_label");
    m_View.MarkDirty("item_title");
    m_View.MarkDirty("empty_label");
    m_View.MarkDirty("close_label");
    m_View.MarkDirty("results");
    m_View.MarkDirty("rows");
}

void CHnmoDropGuideWindow::RefreshLabels()
{
    auto& m = m_View.GetModel();
    m.title = Tx("Drop guide", "Nơi rơi đồ");
    m.searchLabel = Tx("Search", "Tìm");
    m.emptyLabel = Tx("Search an item to see where it drops.", "Tìm tên vật phẩm để xem nơi rơi.");
    m.closeLabel = Tx("Close", "Đóng");
    DirtyAll();
}

void CHnmoDropGuideWindow::BindModel(Rml::DataModelConstructor& c, DropGuideRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<DropGuideRowItem>();
    rowStruct.RegisterMember("title", &DropGuideRowItem::title);
    rowStruct.RegisterMember("sub", &DropGuideRowItem::sub);
    rowStruct.RegisterMember("badge", &DropGuideRowItem::badge);
    c.RegisterArray<std::vector<DropGuideRowItem>>();

    auto resStruct = c.RegisterStruct<DropGuideResultItem>();
    resStruct.RegisterMember("group", &DropGuideResultItem::group);
    resStruct.RegisterMember("number", &DropGuideResultItem::number);
    resStruct.RegisterMember("name", &DropGuideResultItem::name);
    c.RegisterArray<std::vector<DropGuideResultItem>>();

    c.Bind("is_empty", &model.isEmpty);
    c.Bind("has_results", &model.hasResults);
    c.Bind("title", &model.title);
    c.Bind("query", &model.query);
    c.Bind("search_label", &model.searchLabel);
    c.Bind("item_title", &model.itemTitle);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("results", &model.results);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("dg_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
    c.BindEventCallback("dg_search", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        SendQuery(-1, -1, m_View.GetModel().query);
    });
    c.BindEventCallback("dg_pick", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args) {
        if (args.size() < 2)
            return;
        SendQuery(args[0].Get<int>(), args[1].Get<int>(), {});
    });
}
} // namespace mu::ui::hnmo
