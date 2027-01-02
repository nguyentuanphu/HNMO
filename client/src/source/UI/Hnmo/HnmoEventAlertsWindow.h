#pragma once

#include "UI/QoL/EventsTimetableWindow.h"
#include "UI/RmlBridge/RmlThemedView.h"

#include <atomic>
#include <cstdint>
#include <filesystem>
#include <functional>
#include <mutex>
#include <optional>
#include <string>
#include <string_view>
#include <thread>
#include <utility>
#include <vector>

namespace mu::ui::hnmo
{
struct EventAlertCategoryItem
{
    Rml::String key;
    Rml::String label;
    Rml::String stateLabel;
    bool enabled = true;
    bool operator==(const EventAlertCategoryItem&) const = default;
};

struct EventAlertsRmlModel
{
    Rml::String title;
    Rml::String introText;
    Rml::String enableLabel;
    Rml::String unsubscribeLabel;
    Rml::String closeLabel;
    Rml::String statusText;
    bool hostOff = false;
    bool subscribed = false;
    int leadTimeMinutes = 5;
    std::vector<EventAlertCategoryItem> categories;
};

class CHnmoEventAlertsWindow
{
public:
    using ConfigFetchFn = std::function<std::string()>;

    static CHnmoEventAlertsWindow& Instance();
    CHnmoEventAlertsWindow();
    ~CHnmoEventAlertsWindow();

    void Open();
    void Close();
    void Toggle();
    bool IsOpen() const { return m_Open; }
    bool IsHostOff() const { return m_HostOff; }
    bool IsSubscribed() const { return m_Subscribed; }
    bool RemindAtStart() const { return m_RemindAtStart; }
    int LeadTimeMinutes() const { return m_LeadTimeMinutes; }

    void ToggleCategory(const std::string& key);
    bool IsCategoryEnabled(std::string_view key) const;
    void EnableAlerts();
    void Unsubscribe();
    void SetLeadTimeMinutes(int minutes);

    /// Applies GET /api/website/event-alerts JSON (`off`, `leadTimeMinutes`, `remindAtStart`, `categories`).
    bool ApplyServerConfigJson(std::string_view jsonText);
    void SetConfigFetcher(ConfigFetchFn fetcher) { m_ConfigFetcher = std::move(fetcher); }
    void SetRealmKeyOverride(std::string realmKey);
    void SetPathsOverride(const std::filesystem::path& prefsPath, const std::filesystem::path& remindersPath);
    void SetEventsWindowOverride(UI::QoL::EventsTimetableWindow* eventsWin) { m_EventsOverride = eventsWin; }
    void SetNowOverride(std::int64_t serverNowUnixSeconds) { m_HasNowOverride = true; m_NowOverride = serverNowUnixSeconds; }

    /// Persists/loads category subscription choice beside `event-reminders.json` (`event-alerts.json`).
    bool SavePrefsToFile(const std::filesystem::path& filePath) const;
    bool LoadPrefsFromFile(const std::filesystem::path& filePath);

    /// World-entry lifecycle: loads prefs + saved reminders once per session, starts background config fetch.
    void EnsureWorldSessionInitialized(UI::QoL::EventsTimetableWindow& eventsWin, std::int64_t nowServer);
    void OnTimetableLoaded(UI::QoL::EventsTimetableWindow& eventsWin, std::string_view realmKey, std::int64_t nowServer);
    void StartBackgroundConfigFetch();
    void TickBackgroundConfig();
    void ResetSession();

    /// Syncs enabled categories to `EventsTimetableWindow` reminders without duplicates (loads existing reminders first).
    int SyncReminders(UI::QoL::EventsTimetableWindow& eventsWin, std::string_view realmKey, std::int64_t nowServer,
                      bool* outSaveOk = nullptr);

    /// Season filter (`s6.3`, `s9`, `arena`, `classic`).
    [[nodiscard]] static bool CategoryAllowedInRealm(std::string_view categoryKey, std::string_view realmKey) noexcept;
    [[nodiscard]] static std::string CategoryOfEvent(const UI::QoL::TimetableEventEntry& ev);

    const EventAlertsRmlModel& ModelForTesting() const { return m_View.GetModel(); }

private:
    struct ManagedReminderKey
    {
        std::string realmKey;
        std::string eventId;
        std::int64_t occurrenceUnixSeconds = 0;
        int offsetMinutes = 0;
    };

    void BindModel(Rml::DataModelConstructor& c, EventAlertsRmlModel& model);
    void RefreshLabels();
    void RebuildCategories();
    void EnsurePrefsLoaded();
    void EnsureRemindersLoaded(UI::QoL::EventsTimetableWindow& eventsWin, std::int64_t nowServer);
    void ClearManagedReminders(UI::QoL::EventsTimetableWindow& eventsWin);
    std::string ActiveRealmKey() const;
    std::int64_t CurrentServerNow(const UI::QoL::EventsTimetableWindow& eventsWin) const;
    std::filesystem::path PrefsFilePath() const;
    std::filesystem::path RemindersFilePath() const;
    UI::QoL::EventsTimetableWindow& EventsWindow();

    bool m_Open = false;
    bool m_HostOff = false;
    bool m_Subscribed = false;
    bool m_RemindAtStart = false;
    bool m_PrefsLoaded = false;
    bool m_WorldSessionInit = false;
    bool m_ConfigFetchStarted = false;
    int m_LeadTimeMinutes = 5;
    std::string m_SessionRealmKey;
    std::vector<std::string> m_ServerCategories;
    std::vector<std::pair<std::string, bool>> m_Selection;
    std::vector<ManagedReminderKey> m_ManagedReminders;

    std::mutex m_FetchMutex;
    std::optional<std::string> m_PendingConfigJson;
    bool m_PendingFetchFailed = false;
    std::atomic<bool> m_CancelFetch{false};
    std::thread m_FetchThread;

    ConfigFetchFn m_ConfigFetcher;
    std::string m_RealmKeyOverride;
    std::filesystem::path m_PrefsPathOverride;
    std::filesystem::path m_RemindersPathOverride;
    UI::QoL::EventsTimetableWindow* m_EventsOverride = nullptr;
    bool m_HasNowOverride = false;
    std::int64_t m_NowOverride = 0;

    UI::RmlBridge::ThemedView<EventAlertsRmlModel> m_View{
        "event_alerts_window",
        [this](Rml::DataModelConstructor& c, EventAlertsRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/event_alerts_window.rml"}}};
};
} // namespace mu::ui::hnmo
