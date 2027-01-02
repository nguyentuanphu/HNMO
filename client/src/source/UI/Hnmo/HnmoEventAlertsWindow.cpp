#include "stdafx.h"
#include "UI/Hnmo/HnmoEventAlertsWindow.h"

#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "UI/Hnmo/HnmoWindowCommon.h"
#include "json.hpp"

#include <algorithm>
#include <cctype>
#include <ctime>
#include <initializer_list>

namespace mu::ui::hnmo
{
namespace
{
using nlohmann::json;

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

std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    return out;
}

bool ContainsAny(std::string_view haystack, std::initializer_list<const char*> needles)
{
    for (const char* needle : needles)
    {
        if (haystack.find(needle) != std::string_view::npos)
            return true;
    }
    return false;
}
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

bool CHnmoEventAlertsWindow::CategoryAllowedInRealm(std::string_view categoryKey, std::string_view realmKey) noexcept
{
    if (realmKey == "arena")
        return categoryKey == "arena";
    if (realmKey == "classic")
        return categoryKey == "blood_castle" || categoryKey == "devil_square" ||
               categoryKey == "world_boss" || categoryKey == "invasion";
    // s6.3, s9, and any unknown full season support all categories.
    return categoryKey == "blood_castle" || categoryKey == "devil_square" ||
           categoryKey == "chaos_castle" || categoryKey == "world_boss" ||
           categoryKey == "invasion" || categoryKey == "arena";
}

std::string CHnmoEventAlertsWindow::CategoryOfEvent(const UI::QoL::TimetableEventEntry& ev)
{
    const std::string cat = ToLowerAscii(ev.category);
    if (cat == "blood_castle" || cat == "devil_square" || cat == "chaos_castle" ||
        cat == "world_boss" || cat == "invasion" || cat == "arena")
    {
        return cat;
    }

    const std::string id = ToLowerAscii(ev.eventId);
    if (ContainsAny(id, {"blood_castle", "bloodcastle"}))
        return "blood_castle";
    if (ContainsAny(id, {"devil_square", "devilsquare"}))
        return "devil_square";
    if (ContainsAny(id, {"chaos_castle", "chaoscastle"}))
        return "chaos_castle";
    if (ContainsAny(id, {"arena", "battle_royale", "guild_war", "duel"}))
        return "arena";
    if (ContainsAny(id, {"invasion", "golden", "white_wizard", "red_dragon", "skeleton_king"}))
        return "invasion";
    if (ContainsAny(id, {"boss", "kundun", "selupan", "medusa", "erohim", "balgass", "nightmare"}))
        return "world_boss";
    return {};
}

std::string CHnmoEventAlertsWindow::ActiveRealmKey() const
{
    if (!m_RealmKeyOverride.empty())
        return m_RealmKeyOverride;
    const auto& s9State = GameLogic::SeasonNine::SeasonNineClientState::Instance();
    switch (GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm())
    {
    case GameLogic::SeasonNine::RealmKey::Classic: return "classic";
    case GameLogic::SeasonNine::RealmKey::SeasonNine: return "s9";
    case GameLogic::SeasonNine::RealmKey::Arena: return "arena";
    case GameLogic::SeasonNine::RealmKey::SeasonSix:
    default: return s9State.IsClassicRealm() ? "classic" : (s9State.IsSeasonNineRealm() ? "s9" : "s6.3");
    }
}

std::int64_t CHnmoEventAlertsWindow::CurrentServerNow(const UI::QoL::EventsTimetableWindow& eventsWin) const
{
    if (m_HasNowOverride)
        return m_NowOverride;
    return eventsWin.GetServerAdjustedNowSeconds(static_cast<std::int64_t>(std::time(nullptr)));
}

std::filesystem::path CHnmoEventAlertsWindow::PrefsFilePath() const
{
    if (!m_PrefsPathOverride.empty())
        return m_PrefsPathOverride;
    const auto configDir = GameConfig::GetInstance().GetConfigPath().parent_path();
    return configDir.empty() ? std::filesystem::path("event-alerts.json") : (configDir / "event-alerts.json");
}

std::filesystem::path CHnmoEventAlertsWindow::RemindersFilePath() const
{
    if (!m_RemindersPathOverride.empty())
        return m_RemindersPathOverride;
    const auto configDir = GameConfig::GetInstance().GetConfigPath().parent_path();
    return configDir.empty() ? std::filesystem::path("event-reminders.json") : (configDir / "event-reminders.json");
}

UI::QoL::EventsTimetableWindow& CHnmoEventAlertsWindow::EventsWindow()
{
    return m_EventsOverride != nullptr ? *m_EventsOverride : UI::QoL::GlobalEventsTimetableWindow();
}

void CHnmoEventAlertsWindow::SetRealmKeyOverride(std::string realmKey)
{
    m_RealmKeyOverride = std::move(realmKey);
    RebuildCategories();
}

void CHnmoEventAlertsWindow::SetPathsOverride(
    const std::filesystem::path& prefsPath,
    const std::filesystem::path& remindersPath)
{
    m_PrefsPathOverride = prefsPath;
    m_RemindersPathOverride = remindersPath;
    m_PrefsLoaded = false;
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
    c.Bind("host_off", &model.hostOff);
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
    m.hostOff = m_HostOff;
    if (m_HostOff)
    {
        m.introText = Tx(
            "Event alerts are currently turned off by the host.",
            "Thông báo sự kiện hiện đang tắt trên server.");
        m.statusText.clear();
    }
    else
    {
        const std::string lead = std::to_string(m_LeadTimeMinutes);
        const std::string introEn =
            "Receive in-game notifications " + lead + " min before chosen events or boss spawns (Sydney schedule).";
        const std::string introVi =
            "Nhận thông báo trong game trước " + lead + " phút khi sự kiện hoặc Boss sắp mở (theo giờ Sydney).";
        m.introText = Tx(introEn.c_str(), introVi.c_str());
    }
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
    m_View.MarkDirty("status_text");
    m_View.MarkDirty("host_off");
}

void CHnmoEventAlertsWindow::RebuildCategories()
{
    auto& m = m_View.GetModel();
    m.categories.clear();
    const std::string realmKey = ActiveRealmKey();
    for (const auto& def : kCategories)
    {
        if (!CategoryAllowedInRealm(def.key, realmKey))
            continue;
        if (!m_ServerCategories.empty() &&
            std::find(m_ServerCategories.begin(), m_ServerCategories.end(), def.key) == m_ServerCategories.end())
        {
            continue;
        }
        const bool on = IsCategoryEnabled(def.key);
        EventAlertCategoryItem item;
        item.key = def.key;
        item.label = Tx(def.en, def.vi);
        item.enabled = on;
        item.stateLabel = on ? Tx("On", "Bật") : Tx("Off", "Tắt");
        m.categories.push_back(std::move(item));
    }
    m_View.MarkDirty("categories");
}

bool CHnmoEventAlertsWindow::IsCategoryEnabled(std::string_view key) const
{
    for (const auto& [k, v] : m_Selection)
    {
        if (k == key)
            return v;
    }
    return false;
}

bool CHnmoEventAlertsWindow::ApplyServerConfigJson(std::string_view jsonText)
{
    const json doc = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_object())
        return false;

    const bool off = doc.contains("off") && doc["off"].is_boolean() ? doc["off"].get<bool>() : false;
    m_HostOff = off;

    if (doc.contains("leadTimeMinutes") && doc["leadTimeMinutes"].is_number_integer())
    {
        const int minutes = doc["leadTimeMinutes"].get<int>();
        if (minutes > 0 && minutes <= UI::QoL::kMaxReminderOffsetMinutes)
            m_LeadTimeMinutes = minutes;
    }

    if (doc.contains("categories") && doc["categories"].is_array())
    {
        std::vector<std::string> nextCats;
        for (const auto& item : doc["categories"])
        {
            if (item.is_string())
                nextCats.push_back(item.get<std::string>());
        }
        m_ServerCategories = std::move(nextCats);
    }

    if (m_HostOff)
    {
        ClearManagedReminders(EventsWindow());
    }

    RefreshLabels();
    RebuildCategories();
    return true;
}

void CHnmoEventAlertsWindow::RefreshServerConfigIfAvailable()
{
    if (!m_ConfigFetcher)
        return;
    const std::string body = m_ConfigFetcher();
    if (!body.empty())
        ApplyServerConfigJson(body);
}

bool CHnmoEventAlertsWindow::SavePrefsToFile(const std::filesystem::path& filePath) const
{
    json cats = json::object();
    for (const auto& [k, v] : m_Selection)
        cats[k] = v;

    json doc{
        {"schemaVersion", 1},
        {"subscribed", m_Subscribed},
        {"leadTimeMinutes", m_LeadTimeMinutes},
        {"categories", std::move(cats)},
    };
    return UI::QoL::EventsTimetableWindow::SaveTextFileAtomic(filePath, doc.dump(2));
}

bool CHnmoEventAlertsWindow::LoadPrefsFromFile(const std::filesystem::path& filePath)
{
    const std::string text = UI::QoL::EventsTimetableWindow::LoadTextFile(filePath);
    if (text.empty())
        return false;

    const json doc = json::parse(text.begin(), text.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_object() ||
        !doc.contains("schemaVersion") || !doc["schemaVersion"].is_number_integer() ||
        doc["schemaVersion"].get<int>() != 1)
    {
        return false;
    }

    if (doc.contains("subscribed") && doc["subscribed"].is_boolean())
        m_Subscribed = doc["subscribed"].get<bool>();
    if (doc.contains("leadTimeMinutes") && doc["leadTimeMinutes"].is_number_integer())
    {
        const int minutes = doc["leadTimeMinutes"].get<int>();
        if (minutes > 0 && minutes <= UI::QoL::kMaxReminderOffsetMinutes)
            m_LeadTimeMinutes = minutes;
    }
    if (doc.contains("categories") && doc["categories"].is_object())
    {
        for (auto& [k, v] : m_Selection)
        {
            if (doc["categories"].contains(k) && doc["categories"][k].is_boolean())
                v = doc["categories"][k].get<bool>();
        }
    }

    RefreshLabels();
    RebuildCategories();
    return true;
}

void CHnmoEventAlertsWindow::EnsurePrefsLoaded()
{
    if (m_PrefsLoaded)
        return;
    m_PrefsLoaded = true;
    LoadPrefsFromFile(PrefsFilePath());
}

void CHnmoEventAlertsWindow::ClearManagedReminders(UI::QoL::EventsTimetableWindow& eventsWin)
{
    for (const auto& k : m_ManagedReminders)
        eventsWin.ClearReminder(k.realmKey, k.eventId, k.occurrenceUnixSeconds, k.offsetMinutes);
    m_ManagedReminders.clear();

    // After a restart, m_ManagedReminders is empty: also clear alert-category reminders owned by this realm
    // while leaving the player's own reminders (fromAlertCategory == false) completely untouched.
    const std::string realmKey = ActiveRealmKey();
    std::vector<ManagedReminderKey> toClear;
    for (const auto& r : eventsWin.Reminders())
    {
        if (!r.fromAlertCategory || r.realmKey != realmKey)
            continue;
        toClear.push_back({r.realmKey, r.eventId, r.occurrenceUnixSeconds, r.offsetMinutes});
    }
    for (const auto& k : toClear)
        eventsWin.ClearReminder(k.realmKey, k.eventId, k.occurrenceUnixSeconds, k.offsetMinutes);
}

int CHnmoEventAlertsWindow::SyncReminders(
    UI::QoL::EventsTimetableWindow& eventsWin,
    std::string_view realmKey,
    std::int64_t nowServer)
{
    ClearManagedReminders(eventsWin);
    int scheduled = 0;

    if (m_Subscribed && !m_HostOff)
    {
        for (const auto& ev : eventsWin.ActiveEvents())
        {
            if (ev.nextStartUnixSeconds <= nowServer - 300)
                continue;
            const std::string cat = CategoryOfEvent(ev);
            if (cat.empty() || !CategoryAllowedInRealm(cat, realmKey) || !IsCategoryEnabled(cat))
                continue;
            if (!m_ServerCategories.empty() &&
                std::find(m_ServerCategories.begin(), m_ServerCategories.end(), cat) == m_ServerCategories.end())
            {
                continue;
            }
            if (eventsWin.AddOrUpdateReminder(realmKey, ev.eventId, ev.nextStartUnixSeconds, m_LeadTimeMinutes, true, true))
            {
                m_ManagedReminders.push_back({std::string(realmKey), ev.eventId, ev.nextStartUnixSeconds, m_LeadTimeMinutes});
                ++scheduled;
            }
        }
    }

    eventsWin.SaveRemindersToFile(RemindersFilePath(), nowServer);
    return scheduled;
}

void CHnmoEventAlertsWindow::Open()
{
    EnsurePrefsLoaded();
    RefreshServerConfigIfAvailable();
    auto& eventsWin = EventsWindow();
    const std::string realmKey = ActiveRealmKey();
    const std::int64_t nowServer = CurrentServerNow(eventsWin);
    if (m_Subscribed && !m_HostOff)
        SyncReminders(eventsWin, realmKey, nowServer);

    m_View.Ensure();
    RefreshLabels();
    RebuildCategories();
    m_Open = true;
    if (auto* doc = m_View.Document())
        doc->Show();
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
    if (m_HostOff)
        return;
    for (auto& [k, v] : m_Selection)
    {
        if (k == key)
        {
            v = !v;
            break;
        }
    }
    RebuildCategories();
    SavePrefsToFile(PrefsFilePath());
    if (m_Subscribed)
    {
        auto& eventsWin = EventsWindow();
        SyncReminders(eventsWin, ActiveRealmKey(), CurrentServerNow(eventsWin));
    }
}

void CHnmoEventAlertsWindow::EnableAlerts()
{
    if (m_HostOff)
    {
        RefreshLabels();
        return;
    }

    m_Subscribed = true;
    auto& eventsWin = EventsWindow();
    const std::int64_t nowServer = CurrentServerNow(eventsWin);
    const int scheduled = SyncReminders(eventsWin, ActiveRealmKey(), nowServer);
    SavePrefsToFile(PrefsFilePath());

    auto& m = m_View.GetModel();
    m.subscribed = true;
    if (scheduled > 0)
    {
        const std::string count = std::to_string(scheduled);
        const std::string en = "Alerts enabled (" + count + " upcoming reminders scheduled).";
        const std::string vi = "Đã bật thông báo (đã hẹn " + count + " sự kiện sắp mở).";
        m.statusText = Tx(en.c_str(), vi.c_str());
    }
    else
    {
        m.statusText = Tx(
            "Alert preferences saved; reminders will be scheduled when events load.",
            "Đã lưu tùy chọn; thông báo sẽ tự hẹn khi lịch sự kiện tải xong.");
    }
    m_View.MarkDirty("status_text");
}

void CHnmoEventAlertsWindow::Unsubscribe()
{
    m_Subscribed = false;
    auto& eventsWin = EventsWindow();
    ClearManagedReminders(eventsWin);
    eventsWin.SaveRemindersToFile(RemindersFilePath(), CurrentServerNow(eventsWin));
    SavePrefsToFile(PrefsFilePath());

    auto& m = m_View.GetModel();
    m.subscribed = false;
    m.statusText = Tx("Event alerts disabled on this device.", "Đã tắt thông báo sự kiện trên thiết bị này.");
    m_View.MarkDirty("status_text");
}

void CHnmoEventAlertsWindow::SetLeadTimeMinutes(int minutes)
{
    m_LeadTimeMinutes = (minutes > 0 && minutes <= UI::QoL::kMaxReminderOffsetMinutes) ? minutes : 5;
    RefreshLabels();
    if (m_Subscribed && !m_HostOff)
    {
        auto& eventsWin = EventsWindow();
        SyncReminders(eventsWin, ActiveRealmKey(), CurrentServerNow(eventsWin));
    }
}
} // namespace mu::ui::hnmo
