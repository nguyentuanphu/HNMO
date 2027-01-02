// <copyright file="EventsTimetableWindow.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstdint>
#include <filesystem>
#include <functional>
#include <optional>
#include <set>
#include <string>
#include <string_view>
#include <vector>

namespace UI::QoL
{
inline constexpr std::size_t kMaxSavedReminders = 50;
inline constexpr int kMaxReminderOffsetMinutes = 180;
inline constexpr std::int64_t kStartingSoonThresholdSeconds = 1800; // 30m

enum class EventLiveStatus : std::uint8_t
{
    OpenNow,
    StartingSoon,
    Upcoming,
};

struct TimetableEventEntry
{
    std::string eventId;
    std::string category;
    std::string titleEn;
    std::string titleVi;
    int mapId = 0;
    EventLiveStatus status = EventLiveStatus::Upcoming;
    std::int64_t nextStartUnixSeconds = 0;
    int durationSeconds = 900;
    int entryLevelMin = 1;
    int entryLevelMax = 400;
};

struct SavedEventReminder
{
    std::string realmKey;
    std::string eventId;
    std::int64_t occurrenceUnixSeconds = 0;
    int offsetMinutes = 5; // 5, 10, 15, 30, or custom [0..180]
    bool recurring = false;
    bool firedOnce = false;
    bool fromAlertCategory = false;
};

struct DueReminderNotification
{
    std::string realmKey;
    std::string eventId;
    std::int64_t occurrenceUnixSeconds = 0;
    int offsetMinutes = 5;
    std::string toastTextEn;
    std::string toastTextVi;
    bool playChime = false;
    bool showTrayToast = false;
};

struct TimetableRowView
{
    std::string eventId;
    std::string title;
    int mapId = 0;
    EventLiveStatus status = EventLiveStatus::Upcoming;
    std::int64_t countdownSeconds = 0;
    bool hasReminder = false;
    int reminderOffsetMinutes = 0;
};

struct EventsTimetableViewModel
{
    bool open = false;
    bool hudButtonVisible = false;
    bool mobileLayout = false;
    int widthPx = 520;
    std::string realmKey;
    std::int64_t scheduleRevision = 0;
    std::string titleText;
    std::vector<TimetableRowView> rows;
};

/**
 * Fail-closed Desktop Client controller for the Live In-Game Events Table & Click-to-Remind (`events_table_reminders`).
 * Default OFF (`F8` inert & HUD hidden); clock-skew adjusted; atomic `event-reminders.json` (<= 50 entries);
 * exactly-once notifications with audio-mute & Windows minimized tray/toast parity.
 */
class EventsTimetableWindow
{
public:
    using SoundChimeCallback = std::function<void(std::string_view eventId, int offsetMinutes)>;
    using TrayToastCallback = std::function<bool(std::string_view title, std::string_view message)>;

    /// Master Hub switch (`events_table_reminders`). Turning OFF hides button/F8 and cancels pending timers.
    void SetFeatureEnabled(bool enabled);
    [[nodiscard]] bool IsFeatureEnabled() const noexcept { return m_featureEnabled; }
    [[nodiscard]] bool ShouldShowHudButton() const noexcept { return m_featureEnabled; }

    /// F8 hotkey toggle; returns false without altering state when disabled (`DEFAULT OFF`).
    bool HandleToggleHotkeyF8();
    void CloseWindow() noexcept { m_windowOpen = false; }
    [[nodiscard]] bool IsOpen() const noexcept { return m_featureEnabled && m_windowOpen; }

    /// Returns true only when ETag changed or Hot-Reload revision bumped (zero tight polling).
    [[nodiscard]] bool ShouldFetchTimetable(
        std::string_view realmKey,
        std::int64_t latestRevision,
        std::string_view serverEtag) const;

    /// Injectable HTTP fetcher returning raw GET /portal/events/timetable JSON body (empty on error / 304).
    using TimetableFetchFn = std::function<std::string(std::string_view realmKey, std::string_view ifNoneMatchEtag)>;
    void SetTimetableFetcher(TimetableFetchFn fetcher) { m_fetcher = std::move(fetcher); }

    /// Fetches and loads GET /portal/events/timetable when enabled and ETag/revision changed.
    bool RequestTimetableRefresh(
        std::string_view realmKey,
        std::string_view seasonCode,
        std::int64_t clientNowUnixSeconds,
        std::int64_t latestRevision,
        std::string_view serverEtag = "");

    /// Parses GET /portal/events/timetable JSON, stores server clock offset, and filters Classic 0.97d events.
    bool LoadTimetableJson(
        std::string_view jsonText,
        std::int64_t clientNowUnixSeconds,
        std::string_view seasonCode,
        std::string_view etag = "");

    [[nodiscard]] std::int64_t ClockOffsetSeconds() const noexcept { return m_clockOffsetSeconds; }
    [[nodiscard]] std::int64_t GetServerAdjustedNowSeconds(std::int64_t clientNowUnixSeconds) const noexcept
    {
        return clientNowUnixSeconds + m_clockOffsetSeconds;
    }

    [[nodiscard]] std::int64_t ScheduleRevision() const noexcept { return m_scheduleRevision; }
    [[nodiscard]] const std::vector<TimetableEventEntry>& ActiveEvents() const noexcept { return m_events; }

    /// Adds/replaces a reminder (`5m`/`10m`/`15m`/`30m` or custom [0..180]); enforces <= 50 cap and dedup key.
    bool AddOrUpdateReminder(
        std::string_view realmKey,
        std::string_view eventId,
        std::int64_t occurrenceUnixSeconds,
        int offsetMinutes,
        bool recurring,
        bool fromAlertCategory = false);

    bool ClearReminder(
        std::string_view realmKey,
        std::string_view eventId,
        std::int64_t occurrenceUnixSeconds,
        int offsetMinutes);
    void ClearAllReminders();

    [[nodiscard]] const std::vector<SavedEventReminder>& Reminders() const noexcept { return m_reminders; }

    /// Atomic persistence beside config.ini (`event-reminders.json`, <= 50 entries, prunes expired one-shots).
    bool SaveRemindersToFile(const std::filesystem::path& filePath, std::int64_t nowServerUnixSeconds) const;
    bool LoadRemindersFromFile(const std::filesystem::path& filePath, std::int64_t nowServerUnixSeconds);
    [[nodiscard]] bool AreRemindersLoaded() const noexcept { return m_remindersLoaded; }
    void MarkRemindersLoaded() noexcept { m_remindersLoaded = true; }

    /// Evaluates due reminders exactly once per occurrence key and dispatches toast, chime (!muted), & minimized tray.
    std::vector<DueReminderNotification> PollDueReminders(
        std::int64_t nowServerUnixSeconds,
        std::string_view locale,
        bool audioMuted,
        bool windowMinimizedOrUnfocused,
        const SoundChimeCallback& chimeCb = {},
        const TrayToastCallback& trayCb = {});

    [[nodiscard]] EventsTimetableViewModel BuildViewModel(
        std::string_view locale,
        std::int64_t clientNowUnixSeconds,
        int viewportWidth) const;

    /// Best-effort Win32 tray balloon/toast (returns false cleanly if hwnd is null or shell declines).
    static bool TryShowWindowsTrayNotification(
        void* nativeWindowHandle,
        std::string_view titleUtf8,
        std::string_view bodyUtf8);

    /// Atomic persistence for event-alert category preferences beside event-reminders.json.
    static bool SaveTextFileAtomic(const std::filesystem::path& filePath, std::string_view text);
    static std::string LoadTextFile(const std::filesystem::path& filePath);

    [[nodiscard]] static bool IsClassicAllowedEvent(std::string_view eventId, int mapId) noexcept;
    [[nodiscard]] static std::optional<std::int64_t> ParseIsoUtcUnixSeconds(std::string_view isoUtc);

private:
    bool m_featureEnabled = false;
    bool m_windowOpen = false;
    bool m_remindersLoaded = false;
    std::string m_realmKey;
    std::string m_cachedEtag;
    std::int64_t m_scheduleRevision = 0;
    std::int64_t m_clockOffsetSeconds = 0;
    std::vector<TimetableEventEntry> m_events;
    std::vector<SavedEventReminder> m_reminders;
    std::set<std::string> m_firedOccurrenceKeys;
    TimetableFetchFn m_fetcher;
};

[[nodiscard]] EventsTimetableWindow& GlobalEventsTimetableWindow();
} // namespace UI::QoL
