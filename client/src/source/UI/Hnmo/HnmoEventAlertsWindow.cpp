#include "stdafx.h"
#include "UI/Hnmo/HnmoEventAlertsWindow.h"

#include "UI/Hnmo/HnmoWindowCommon.h"

namespace mu::ui::hnmo
{
namespace
{
struct CategoryDef
{
    const char* key;
    const char* en;
    const char* vi;
};

constexpr CategoryDef kCategories[] = {
    {"blood_castle", "Blood Castle", "Huyết Lâu"},
    {"devil_square", "Devil Square", "Quảng Trường Quỷ"},
    {"chaos_castle", "Chaos Castle", "Hỗn Nguyên Lâu"},
    {"world_boss", "World Bosses", "Boss Thế Giới"},
    {"invasion", "Map Invasions", "Sự Kiện Xâm Lăng"},
    {"arena", "Arena battles (battle royale, guild war)", "Trận Đấu trường (sinh tồn, bang chiến)"},
};
} // namespace

CHnmoEventAlertsWindow& CHnmoEventAlertsWindow::Instance()
{
    static CHnmoEventAlertsWindow instance;
    return instance;
}

CHnmoEventAlertsWindow::CHnmoEventAlertsWindow()
{
    for (const auto& def : kCategories)
        m_Selection.emplace_back(def.key, true);
    RefreshLabels();
    RebuildCategories();
}

void CHnmoEventAlertsWindow::BindModel(Rml::DataModelConstructor& c, EventAlertsRmlModel& model)
{
    if (auto s = c.RegisterStruct<EventAlertCategoryItem>())
    {
        s.RegisterMember("key", &EventAlertCategoryItem::key);
        s.RegisterMember("label", &EventAlertCategoryItem::label);
        s.RegisterMember("state_label", &EventAlertCategoryItem::stateLabel);
        s.RegisterMember("enabled", &EventAlertCategoryItem::enabled);
    }
    c.RegisterArray<std::vector<EventAlertCategoryItem>>();

    c.Bind("title", &model.title);
    c.Bind("intro_text", &model.introText);
    c.Bind("enable_label", &model.enableLabel);
    c.Bind("unsubscribe_label", &model.unsubscribeLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("categories", &model.categories);

    c.BindEventCallback("ea_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
    c.BindEventCallback("ea_enable", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { EnableAlerts(); });
    c.BindEventCallback("ea_unsubscribe", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Unsubscribe(); });
    c.BindEventCallback("ea_toggle",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                ToggleCategory(args[0].Get<Rml::String>());
        });
}

void CHnmoEventAlertsWindow::RefreshLabels()
{
    auto& m = m_View.GetModel();
    m.title = Tx("Event Alerts", "Thông Báo Sự Kiện");
    const std::string lead = std::to_string(m_LeadTimeMinutes);
    const std::string introEn =
        "Receive in-game notifications " + lead + " min before chosen events or boss spawns (Sydney schedule).";
    const std::string introVi =
        "Nhận thông báo trong game trước " + lead + " phút khi sự kiện hoặc Boss sắp mở (theo giờ Sydney).";
    m.introText = Tx(introEn.c_str(), introVi.c_str());
    m.enableLabel = Tx("Enable Alerts", "Bật Thông Báo");
    m.unsubscribeLabel = Tx("Unsubscribe", "Hủy Đăng Ký");
    m.closeLabel = Tx("Close", "Đóng");
    m.leadTimeMinutes = m_LeadTimeMinutes;
    m.subscribed = m_Subscribed;
    m_View.MarkDirty("title");
    m_View.MarkDirty("intro_text");
    m_View.MarkDirty("enable_label");
    m_View.MarkDirty("unsubscribe_label");
    m_View.MarkDirty("close_label");
}

void CHnmoEventAlertsWindow::RebuildCategories()
{
    auto& m = m_View.GetModel();
    m.categories.clear();
    for (const auto& def : kCategories)
    {
        bool on = true;
        for (const auto& [k, v] : m_Selection)
        {
            if (k == def.key)
            {
                on = v;
                break;
            }
        }
        EventAlertCategoryItem item;
        item.key = def.key;
        item.label = Tx(def.en, def.vi);
        item.enabled = on;
        item.stateLabel = on ? Tx("On", "Bật") : Tx("Off", "Tắt");
        m.categories.push_back(std::move(item));
    }
    m_View.MarkDirty("categories");
}

void CHnmoEventAlertsWindow::Open()
{
    m_View.Ensure();
    RefreshLabels();
    RebuildCategories();
    m_Open = true;
    m_View.Show();
}

void CHnmoEventAlertsWindow::Close()
{
    m_Open = false;
    m_View.Hide();
}

void CHnmoEventAlertsWindow::Toggle()
{
    if (m_Open)
        Close();
    else
        Open();
}

void CHnmoEventAlertsWindow::ToggleCategory(const std::string& key)
{
    for (auto& [k, v] : m_Selection)
    {
        if (k == key)
        {
            v = !v;
            break;
        }
    }
    RebuildCategories();
}

void CHnmoEventAlertsWindow::EnableAlerts()
{
    m_Subscribed = true;
    auto& m = m_View.GetModel();
    m.subscribed = true;
    m.statusText = Tx("Subscribed to selected event alerts!", "Đã đăng ký nhận thông báo sự kiện thành công!");
    m_View.MarkDirty("status_text");
}

void CHnmoEventAlertsWindow::Unsubscribe()
{
    m_Subscribed = false;
    auto& m = m_View.GetModel();
    m.subscribed = false;
    m.statusText = Tx("Event alerts disabled on this device.", "Đã tắt thông báo sự kiện trên thiết bị này.");
    m_View.MarkDirty("status_text");
}

void CHnmoEventAlertsWindow::SetLeadTimeMinutes(int minutes)
{
    m_LeadTimeMinutes = minutes > 0 ? minutes : 5;
    RefreshLabels();
}
} // namespace mu::ui::hnmo
