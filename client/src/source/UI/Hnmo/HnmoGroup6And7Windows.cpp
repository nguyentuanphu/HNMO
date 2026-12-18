#include "stdafx.h"
#include "UI/Hnmo/HnmoGroup6And7Windows.h"

#include "Data/GameConfig/GameConfig.h"
#include "Network/Server/WSclient.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"

namespace mu::ui::hnmo
{
CHnmoSeasonPlanWindow& CHnmoSeasonPlanWindow::Instance()
{
    static CHnmoSeasonPlanWindow s_instance;
    return s_instance;
}

void CHnmoSeasonPlanWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoSeasonPlanRequest();
}

void CHnmoSeasonPlanWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoSeasonPlanWindow::BindModel(Rml::DataModelConstructor& c, SeasonPlanRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<SeasonPlanRowItem>();
    rowStruct.RegisterMember("title", &SeasonPlanRowItem::title);
    rowStruct.RegisterMember("summary", &SeasonPlanRowItem::summary);
    c.RegisterArray<std::vector<SeasonPlanRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("sp_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoSeasonPlanRequest();
    });
    c.BindEventCallback("sp_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoSeasonPlanWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &SeasonPlanRmlModel::title, "title", Tx("Season Plan", "Lo trinh mua giai"));
    SyncField(b, &SeasonPlanRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Dang tai..."));
    SyncField(b, &SeasonPlanRmlModel::emptyLabel, "empty_label", Tx("No season milestones.", "Chua co moc mua giai."));
    SyncField(b, &SeasonPlanRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Lam moi"));
    SyncField(b, &SeasonPlanRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
}

bool CHnmoSeasonPlanWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();
    std::vector<SeasonPlanRowItem> rows;
    if (j.contains("milestones") && j["milestones"].is_array())
    {
        for (const auto& m : j["milestones"])
            rows.push_back({JsonStr(m, vi ? "titleVi" : "titleEn", JsonStr(m, "titleEn")), JsonStr(m, "summary")});
    }
    SyncField(b, &SeasonPlanRmlModel::loading, "loading", false);
    SyncField(b, &SeasonPlanRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &SeasonPlanRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoMountChainWindow& CHnmoMountChainWindow::Instance()
{
    static CHnmoMountChainWindow s_instance;
    return s_instance;
}

void CHnmoMountChainWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoMountChainCommand(0, u"");
}

void CHnmoMountChainWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoMountChainWindow::BindModel(Rml::DataModelConstructor& c, MountChainRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<MountChainRowItem>();
    rowStruct.RegisterMember("name", &MountChainRowItem::name);
    rowStruct.RegisterMember("state", &MountChainRowItem::state);
    c.RegisterArray<std::vector<MountChainRowItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("claim_label", &model.claimLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);

    c.BindEventCallback("mc_claim", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoMountChainCommand(1, u"");
    });
    c.BindEventCallback("mc_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoMountChainWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &MountChainRmlModel::title, "title", Tx("Mount Chain", "Chuoi thu cuoi"));
    SyncField(b, &MountChainRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Dang tai..."));
    SyncField(b, &MountChainRmlModel::claimLabel, "claim_label", Tx("Claim", "Nhan"));
    SyncField(b, &MountChainRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
}

bool CHnmoMountChainWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    std::vector<MountChainRowItem> rows;
    if (j.contains("mounts") && j["mounts"].is_array())
    {
        for (const auto& m : j["mounts"])
            rows.push_back({JsonStr(m, "name"), JsonBool(m, "owned", false) ? Tx("Owned", "Da so huu") : Tx("Locked", "Chua mo")});
    }
    SyncField(b, &MountChainRmlModel::loading, "loading", false);
    SyncField(b, &MountChainRmlModel::statusText, "status_text", JsonStr(j, "statusText"));
    SyncField(b, &MountChainRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoVipWindow& CHnmoVipWindow::Instance()
{
    static CHnmoVipWindow s_instance;
    return s_instance;
}

void CHnmoVipWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    if (SocketClient != nullptr)
        SocketClient->ToGameServer()->SendHnmoVipRequest(0, u"");
}

void CHnmoVipWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoVipWindow::Toggle()
{
    if (m_Open)
    {
        Close();
    }
    else
    {
        Open();
    }
}

void CHnmoVipWindow::BindModel(Rml::DataModelConstructor& c, VipRmlModel& model)
{
    auto tierStruct = c.RegisterStruct<VipTierItem>();
    tierStruct.RegisterMember("name", &VipTierItem::name);
    tierStruct.RegisterMember("perks", &VipTierItem::perks);
    c.RegisterArray<std::vector<VipTierItem>>();

    c.Bind("loading", &model.loading);
    c.Bind("title", &model.title);
    c.Bind("loading_label", &model.loadingLabel);
    c.Bind("status_text", &model.statusText);
    c.Bind("refresh_label", &model.refreshLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("tiers", &model.tiers);

    c.BindEventCallback("vp_refresh", [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
            SocketClient->ToGameServer()->SendHnmoVipRequest(0, u"");
    });
    c.BindEventCallback("vp_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoVipWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &VipRmlModel::title, "title", Tx("VIP Status", "Trang thai VIP"));
    SyncField(b, &VipRmlModel::loadingLabel, "loading_label", Tx("Loading...", "Dang tai..."));
    SyncField(b, &VipRmlModel::refreshLabel, "refresh_label", Tx("Refresh", "Lam moi"));
    SyncField(b, &VipRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
}

bool CHnmoVipWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();
    std::vector<VipTierItem> tiers;
    if (j.contains("tiers") && j["tiers"].is_array())
    {
        for (const auto& t : j["tiers"])
            tiers.push_back({JsonStr(t, vi ? "nameVi" : "nameEn", JsonStr(t, "nameEn")), JsonStr(t, "perksText")});
    }
    SyncField(b, &VipRmlModel::loading, "loading", false);
    SyncField(b, &VipRmlModel::statusText, "status_text", JsonStr(j, "statusText"));
    SyncField(b, &VipRmlModel::tiers, "tiers", std::move(tiers));
    return true;
}

CHnmoBugReportWindow& CHnmoBugReportWindow::Instance()
{
    static CHnmoBugReportWindow s_instance;
    return s_instance;
}

void CHnmoBugReportWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoBugReportWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoBugReportWindow::BindModel(Rml::DataModelConstructor& c, BugReportRmlModel& model)
{
    c.Bind("title", &model.title);
    c.Bind("prompt_text", &model.promptText);
    c.Bind("report_input", &model.reportInput);
    c.Bind("status_text", &model.statusText);
    c.Bind("submit_label", &model.submitLabel);
    c.Bind("close_label", &model.closeLabel);

    c.BindEventCallback("br_submit", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        if (SocketClient != nullptr)
        {
            const std::u16string msg = Utf8ToU16(m_View.Binder().GetModel().reportInput);
            SocketClient->ToGameServer()->SendHnmoBugReportCommand(1, msg.c_str());
        }
    });
    c.BindEventCallback("br_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoBugReportWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &BugReportRmlModel::title, "title", Tx("Bug Report", "Bao loi"));
    SyncField(b, &BugReportRmlModel::promptText, "prompt_text", Tx("Describe the issue you encountered:", "Mo ta loi ban gap phai:"));
    SyncField(b, &BugReportRmlModel::submitLabel, "submit_label", Tx("Send", "Gui"));
    SyncField(b, &BugReportRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
}

bool CHnmoBugReportWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    SyncField(b, &BugReportRmlModel::statusText, "status_text", JsonStr(j, "message"));
    return true;
}

CHnmoNewsWindow& CHnmoNewsWindow::Instance()
{
    static CHnmoNewsWindow s_instance;
    return s_instance;
}

void CHnmoNewsWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    RefreshLabels();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoNewsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoNewsWindow::BindModel(Rml::DataModelConstructor& c, NewsRmlModel& model)
{
    auto rowStruct = c.RegisterStruct<NewsRowItem>();
    rowStruct.RegisterMember("title", &NewsRowItem::title);
    rowStruct.RegisterMember("body", &NewsRowItem::body);
    c.RegisterArray<std::vector<NewsRowItem>>();

    c.Bind("is_empty", &model.isEmpty);
    c.Bind("title", &model.title);
    c.Bind("empty_label", &model.emptyLabel);
    c.Bind("close_label", &model.closeLabel);
    c.Bind("rows", &model.rows);
    c.BindEventCallback("nw_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoNewsWindow::RefreshLabels()
{
    auto& b = m_View.Binder();
    SyncField(b, &NewsRmlModel::title, "title", Tx("News & Notices", "Tin tuc & Thong bao"));
    SyncField(b, &NewsRmlModel::emptyLabel, "empty_label", Tx("No announcements.", "Chua co thong bao."));
    SyncField(b, &NewsRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
}

bool CHnmoNewsWindow::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    nlohmann::json j;
    if (!ParseF5JsonPacket(data, size, j))
        return false;
    m_View.Ensure();
    RefreshLabels();
    auto& b = m_View.Binder();
    const bool vi = IsVietnamese();
    std::vector<NewsRowItem> rows;
    if (j.contains("items") && j["items"].is_array())
    {
        for (const auto& item : j["items"])
            rows.push_back({JsonStr(item, vi ? "titleVi" : "titleEn", JsonStr(item, "titleEn")),
                            JsonStr(item, vi ? "bodyVi" : "bodyEn", JsonStr(item, "bodyEn"))});
    }
    SyncField(b, &NewsRmlModel::isEmpty, "is_empty", rows.empty());
    SyncField(b, &NewsRmlModel::rows, "rows", std::move(rows));
    return true;
}

CHnmoSettingsWindow& CHnmoSettingsWindow::Instance()
{
    static CHnmoSettingsWindow s_instance;
    return s_instance;
}

void CHnmoSettingsWindow::Open()
{
    m_Open = true;
    m_View.Ensure();
    SyncContent();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
}

void CHnmoSettingsWindow::Close()
{
    m_Open = false;
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CHnmoSettingsWindow::BindModel(Rml::DataModelConstructor& c, SettingsRmlModel& model)
{
    c.Bind("title", &model.title);
    c.Bind("sound_text", &model.soundText);
    c.Bind("music_text", &model.musicText);
    c.Bind("toggle_label", &model.toggleLabel);
    c.Bind("close_label", &model.closeLabel);

    c.BindEventCallback("st_toggle_sound", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        auto& cfg = GameConfig::GetInstance();
        cfg.SetSoundVolume(cfg.GetSoundVolume() > 0 ? 0 : 10);
        SyncContent();
    });
    c.BindEventCallback("st_toggle_music", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        auto& cfg = GameConfig::GetInstance();
        cfg.SetMusicVolume(cfg.GetMusicVolume() > 0 ? 0 : 10);
        SyncContent();
    });
    c.BindEventCallback("st_close", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { Close(); });
}

void CHnmoSettingsWindow::SyncContent()
{
    auto& b = m_View.Binder();
    const auto& cfg = GameConfig::GetInstance();
    SyncField(b, &SettingsRmlModel::title, "title", Tx("Settings", "Cai dat"));
    SyncField(b, &SettingsRmlModel::soundText, "sound_text",
              cfg.GetSoundVolume() > 0 ? Tx("Sound Effects: ON", "Am thanh: BAT") : Tx("Sound Effects: OFF", "Am thanh: TAT"));
    SyncField(b, &SettingsRmlModel::musicText, "music_text",
              cfg.GetMusicVolume() > 0 ? Tx("Background Music: ON", "Nhac nen: BAT") : Tx("Background Music: OFF", "Nhac nen: TAT"));
    SyncField(b, &SettingsRmlModel::toggleLabel, "toggle_label", Tx("Toggle", "Bat/Tat"));
    SyncField(b, &SettingsRmlModel::closeLabel, "close_label", Tx("Close", "Dong"));
}
} // namespace mu::ui::hnmo
