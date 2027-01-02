// <copyright file="EventsTimetableWindow.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "UI/QoL/EventsTimetableWindow.h"

#include "UI/QoL/EquipmentInspectWindow.h"
#include "json.hpp"

#include <algorithm>
#include <cctype>
#include <cstdio>
#include <fstream>
#include <sstream>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <shellapi.h>
#endif

namespace UI::QoL
{
namespace
{
using nlohmann::json;

std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
    {
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    }
    return out;
}

std::int64_t DaysFromCivil(int y, unsigned m, unsigned d) noexcept
{
    y -= m <= 2;
    const std::int64_t era = (y >= 0 ? y : y - 399) / 400;
    const unsigned yoe = static_cast<unsigned>(y - era * 400);
    const unsigned doy = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + d - 1;
    const unsigned doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    return era * 146097 + static_cast<std::int64_t>(doe) - 719468;
}

std::string MakeDedupeKey(
    std::string_view realmKey,
    std::string_view eventId,
    std::int64_t occurrenceUnixSeconds,
    int offsetMinutes)
{
    return std::string(realmKey) + "|" + std::string(eventId) + "|" +
           std::to_string(occurrenceUnixSeconds) + "|" + std::to_string(offsetMinutes);
}

#ifdef _WIN32
std::wstring Utf8ToWideWin(std::string_view utf8)
{
    if (utf8.empty())
    {
        return {};
    }
    const int needed = MultiByteToWideChar(
        CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), nullptr, 0);
    if (needed <= 0)
    {
        return {};
    }
    std::wstring out(static_cast<std::size_t>(needed), L'\0');
    MultiByteToWideChar(
        CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), out.data(), needed);
    return out;
}
#endif
} // namespace

std::optional<std::int64_t> EventsTimetableWindow::ParseIsoUtcUnixSeconds(std::string_view isoUtc)
{
    if (isoUtc.size() != 20 || isoUtc[4] != '-' || isoUtc[7] != '-' ||
        isoUtc[10] != 'T' || isoUtc[13] != ':' || isoUtc[16] != ':' || isoUtc[19] != 'Z')
    {
        return std::nullopt;
    }
    auto parseDigits = [&](std::size_t pos, std::size_t len, int& out) -> bool {
        int val = 0;
        for (std::size_t i = 0; i < len; ++i)
        {
            const unsigned char c = static_cast<unsigned char>(isoUtc[pos + i]);
            if (c < '0' || c > '9')
            {
                return false;
            }
            val = val * 10 + (c - '0');
        }
        out = val;
        return true;
    };

    int year = 0, mon = 0, day = 0, hour = 0, min = 0, sec = 0;
    if (!parseDigits(0, 4, year) || !parseDigits(5, 2, mon) || !parseDigits(8, 2, day) ||
        !parseDigits(11, 2, hour) || !parseDigits(14, 2, min) || !parseDigits(17, 2, sec))
    {
        return std::nullopt;
    }
    if (mon < 1 || mon > 12 || day < 1 || day > 31 || hour > 23 || min > 59 || sec > 59)
    {
        return std::nullopt;
    }

    const std::int64_t days = DaysFromCivil(year, static_cast<unsigned>(mon), static_cast<unsigned>(day));
    return days * 86400 + static_cast<std::int64_t>(hour) * 3600 +
           static_cast<std::int64_t>(min) * 60 + static_cast<std::int64_t>(sec);
}

bool EventsTimetableWindow::IsClassicAllowedEvent(std::string_view eventId, int mapId) noexcept
{
    if (mapId < 0 || mapId > 16)
    {
        return false;
    }
    const std::string lower = ToLowerAscii(eventId);
    if (lower == "illusion_temple" || lower == "kanturu" || lower == "crywolf" ||
        lower == "castle_siege" || lower == "selupan" || lower == "medusa")
    {
        return false;
    }
    return true;
}

void EventsTimetableWindow::SetFeatureEnabled(bool enabled)
{
    m_featureEnabled = enabled;
    if (!m_featureEnabled)
    {
        m_windowOpen = false;
        m_remindersLoaded = false;
        m_events.clear();
        m_reminders.clear();
        m_firedOccurrenceKeys.clear();
        m_scheduleRevision = 0;
        m_cachedEtag.clear();
    }
}

bool EventsTimetableWindow::HandleToggleHotkeyF8()
{
    if (!m_featureEnabled)
    {
        m_windowOpen = false;
        return false;
    }
    m_windowOpen = !m_windowOpen;
    return true;
}

bool EventsTimetableWindow::ShouldFetchTimetable(
    std::string_view realmKey,
    std::int64_t latestRevision,
    std::string_view serverEtag) const
{
    if (!m_featureEnabled)
    {
        return false;
    }
    if (m_realmKey != realmKey || m_scheduleRevision == 0)
    {
        return true;
    }
    if (latestRevision > m_scheduleRevision)
    {
        return true;
    }
    if (!serverEtag.empty() && serverEtag != m_cachedEtag)
    {
        return true;
    }
    return false;
}

bool EventsTimetableWindow::RequestTimetableRefresh(
    std::string_view realmKey,
    std::string_view seasonCode,
    std::int64_t clientNowUnixSeconds,
    std::int64_t latestRevision,
    std::string_view serverEtag)
{
    if (!m_featureEnabled || !m_fetcher)
    {
        return false;
    }
    if (!ShouldFetchTimetable(realmKey, latestRevision, serverEtag))
    {
        return false;
    }
    const std::string body = m_fetcher(realmKey, m_cachedEtag);
    if (body.empty())
    {
        return false;
    }
    return LoadTimetableJson(body, clientNowUnixSeconds, seasonCode, serverEtag);
}

bool EventsTimetableWindow::LoadTimetableJson(
    std::string_view jsonText,
    std::int64_t clientNowUnixSeconds,
    std::string_view seasonCode,
    std::string_view etag)
{
    if (!m_featureEnabled)
    {
        return false;
    }

    const json doc = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_object() ||
        !doc.contains("schemaVersion") || doc["schemaVersion"].get<int>() != 1 ||
        !doc.contains("realmKey") || !doc["realmKey"].is_string() ||
        !doc.contains("scheduleRevision") || !doc["scheduleRevision"].is_number_integer() ||
        !doc.contains("serverNowUtc") || !doc["serverNowUtc"].is_string() ||
        !doc.contains("events") || !doc["events"].is_array())
    {
        return false;
    }

    const auto serverNowSec = ParseIsoUtcUnixSeconds(doc["serverNowUtc"].get<std::string>());
    if (!serverNowSec.has_value())
    {
        return false;
    }

    const bool isClassic = EquipmentInspectWindow::IsClassicSeasonCode(seasonCode);
    std::vector<TimetableEventEntry> nextEvents;

    for (const auto& ev : doc["events"])
    {
        if (!ev.is_object() ||
            !ev.contains("eventId") || !ev["eventId"].is_string() ||
            !ev.contains("nextStartUtc") || !ev["nextStartUtc"].is_string() ||
            !ev.contains("mapId") || !ev["mapId"].is_number_integer() ||
            !ev.contains("title") || !ev["title"].is_object())
        {
            return false;
        }

        TimetableEventEntry entry;
        entry.eventId = ev["eventId"].get<std::string>();
        entry.mapId = ev["mapId"].get<int>();
        if (!EquipmentInspectWindow::IsSafeDisplayText(entry.eventId))
        {
            return false;
        }
        if (ev.contains("category") && ev["category"].is_string())
            entry.category = ev["category"].get<std::string>();

        const auto& title = ev["title"];
        if (title.contains("en") && title["en"].is_string())
            entry.titleEn = title["en"].get<std::string>();
        if (title.contains("vi") && title["vi"].is_string())
            entry.titleVi = title["vi"].get<std::string>();
        if (!EquipmentInspectWindow::IsSafeDisplayText(entry.titleEn) ||
            !EquipmentInspectWindow::IsSafeDisplayText(entry.titleVi))
        {
            return false;
        }

        const auto startSec = ParseIsoUtcUnixSeconds(ev["nextStartUtc"].get<std::string>());
        if (!startSec.has_value())
        {
            return false;
        }
        entry.nextStartUnixSeconds = *startSec;

        if (ev.contains("durationSeconds") && ev["durationSeconds"].is_number_integer())
            entry.durationSeconds = std::max(0, ev["durationSeconds"].get<int>());
        if (ev.contains("entryLevelMin") && ev["entryLevelMin"].is_number_integer())
            entry.entryLevelMin = ev["entryLevelMin"].get<int>();
        if (ev.contains("entryLevelMax") && ev["entryLevelMax"].is_number_integer())
            entry.entryLevelMax = ev["entryLevelMax"].get<int>();

        if (ev.contains("status") && ev["status"].is_string())
        {
            const std::string st = ev["status"].get<std::string>();
            if (st == "open_now")
                entry.status = EventLiveStatus::OpenNow;
            else if (st == "starting_soon")
                entry.status = EventLiveStatus::StartingSoon;
            else
                entry.status = EventLiveStatus::Upcoming;
        }

        if (isClassic && !IsClassicAllowedEvent(entry.eventId, entry.mapId))
        {
            continue;
        }

        nextEvents.push_back(std::move(entry));
    }

    m_realmKey = doc["realmKey"].get<std::string>();
    m_scheduleRevision = doc["scheduleRevision"].get<std::int64_t>();
    m_clockOffsetSeconds = *serverNowSec - clientNowUnixSeconds;
    m_cachedEtag = std::string(etag);
    m_events = std::move(nextEvents);

    // Advance recurring reminders to the next scheduled start from the fresh timetable.
    for (auto& r : m_reminders)
    {
        if (!r.recurring || (!r.firedOnce && r.occurrenceUnixSeconds >= *serverNowSec))
        {
            continue;
        }
        for (const auto& ev : m_events)
        {
            if (ev.eventId == r.eventId && ev.nextStartUnixSeconds > r.occurrenceUnixSeconds)
            {
                r.occurrenceUnixSeconds = ev.nextStartUnixSeconds;
                r.firedOnce = false;
                break;
            }
        }
    }
    return true;
}

bool EventsTimetableWindow::AddOrUpdateReminder(
    std::string_view realmKey,
    std::string_view eventId,
    std::int64_t occurrenceUnixSeconds,
    int offsetMinutes,
    bool recurring,
    bool fromAlertCategory)
{
    if (!m_featureEnabled || realmKey.empty() || eventId.empty() || occurrenceUnixSeconds <= 0)
    {
        return false;
    }
    if (offsetMinutes < 0 || offsetMinutes > kMaxReminderOffsetMinutes)
    {
        return false;
    }

    for (auto& existing : m_reminders)
    {
        if (existing.realmKey == realmKey &&
            existing.eventId == eventId &&
            existing.occurrenceUnixSeconds == occurrenceUnixSeconds &&
            existing.offsetMinutes == offsetMinutes &&
            existing.fromAlertCategory == fromAlertCategory)
        {
            existing.recurring = recurring;
            return true;
        }
    }

    if (m_reminders.size() >= kMaxSavedReminders)
    {
        return false;
    }

    m_reminders.push_back({
        std::string(realmKey),
        std::string(eventId),
        occurrenceUnixSeconds,
        offsetMinutes,
        recurring,
        false,
        fromAlertCategory,
    });
    return true;
}

bool EventsTimetableWindow::ClearReminder(
    std::string_view realmKey,
    std::string_view eventId,
    std::int64_t occurrenceUnixSeconds,
    int offsetMinutes)
{
    const auto oldSize = m_reminders.size();
    m_reminders.erase(
        std::remove_if(m_reminders.begin(), m_reminders.end(),
                       [&](const SavedEventReminder& r) {
                           return r.realmKey == realmKey &&
                                  r.eventId == eventId &&
                                  r.occurrenceUnixSeconds == occurrenceUnixSeconds &&
                                  r.offsetMinutes == offsetMinutes;
                       }),
        m_reminders.end());
    return m_reminders.size() != oldSize;
}

void EventsTimetableWindow::ClearAllReminders()
{
    m_reminders.clear();
    m_firedOccurrenceKeys.clear();
}

bool EventsTimetableWindow::SaveRemindersToFile(
    const std::filesystem::path& filePath,
    std::int64_t nowServerUnixSeconds) const
{
    json arr = json::array();
    std::size_t written = 0;
    for (const auto& r : m_reminders)
    {
        if (!r.recurring && (r.firedOnce || r.occurrenceUnixSeconds < nowServerUnixSeconds))
        {
            continue;
        }
        if (written >= kMaxSavedReminders)
        {
            break;
        }
        arr.push_back({
            {"realmKey", r.realmKey},
            {"eventId", r.eventId},
            {"occurrenceUnixSeconds", r.occurrenceUnixSeconds},
            {"offsetMinutes", r.offsetMinutes},
            {"recurring", r.recurring},
            {"firedOnce", r.firedOnce},
            {"fromAlertCategory", r.fromAlertCategory},
        });
        ++written;
    }

    json doc{{"schemaVersion", 1}, {"reminders", std::move(arr)}};
    return SaveTextFileAtomic(filePath, doc.dump(2));
}

bool EventsTimetableWindow::LoadRemindersFromFile(
    const std::filesystem::path& filePath,
    std::int64_t nowServerUnixSeconds)
{
    std::ifstream in(filePath, std::ios::binary);
    if (!in)
    {
        return false;
    }
    std::ostringstream ss;
    ss << in.rdbuf();
    const std::string text = ss.str();

    const json doc = json::parse(text.begin(), text.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_object() ||
        !doc.contains("schemaVersion") || !doc["schemaVersion"].is_number_integer() ||
        doc["schemaVersion"].get<int>() != 1 ||
        !doc.contains("reminders") || !doc["reminders"].is_array())
    {
        return false;
    }

    std::vector<SavedEventReminder> loaded;
    for (const auto& item : doc["reminders"])
    {
        if (!item.is_object() ||
            !item.contains("realmKey") || !item["realmKey"].is_string() ||
            !item.contains("eventId") || !item["eventId"].is_string() ||
            !item.contains("occurrenceUnixSeconds") || !item["occurrenceUnixSeconds"].is_number_integer() ||
            !item.contains("offsetMinutes") || !item["offsetMinutes"].is_number_integer())
        {
            return false;
        }

        SavedEventReminder r;
        r.realmKey = item["realmKey"].get<std::string>();
        r.eventId = item["eventId"].get<std::string>();
        r.occurrenceUnixSeconds = item["occurrenceUnixSeconds"].get<std::int64_t>();
        r.offsetMinutes = item["offsetMinutes"].get<int>();
        if (item.contains("recurring") && item["recurring"].is_boolean())
            r.recurring = item["recurring"].get<bool>();
        if (item.contains("firedOnce") && item["firedOnce"].is_boolean())
            r.firedOnce = item["firedOnce"].get<bool>();
        if (item.contains("fromAlertCategory") && item["fromAlertCategory"].is_boolean())
            r.fromAlertCategory = item["fromAlertCategory"].get<bool>();

        if (r.offsetMinutes < 0 || r.offsetMinutes > kMaxReminderOffsetMinutes ||
            !EquipmentInspectWindow::IsSafeDisplayText(r.realmKey) ||
            !EquipmentInspectWindow::IsSafeDisplayText(r.eventId))
        {
            return false;
        }

        // Auto-prune expired one-shot reminders on reload.
        if (!r.recurring && (r.firedOnce || r.occurrenceUnixSeconds < nowServerUnixSeconds))
        {
            continue;
        }
        if (loaded.size() >= kMaxSavedReminders)
        {
            break;
        }
        loaded.push_back(std::move(r));
    }

    m_reminders = std::move(loaded);
    m_remindersLoaded = true;
    return true;
}

std::vector<DueReminderNotification> EventsTimetableWindow::PollDueReminders(
    std::int64_t nowServerUnixSeconds,
    std::string_view locale,
    bool audioMuted,
    bool windowMinimizedOrUnfocused,
    const SoundChimeCallback& chimeCb,
    const TrayToastCallback& trayCb)
{
    std::vector<DueReminderNotification> fired;
    if (!m_featureEnabled)
    {
        return fired;
    }

    const bool vi = ToLowerAscii(locale) == "vi";
    for (auto& r : m_reminders)
    {
        if (r.firedOnce)
        {
            continue;
        }
        const std::int64_t triggerAt = r.occurrenceUnixSeconds - static_cast<std::int64_t>(r.offsetMinutes) * 60;
        if (nowServerUnixSeconds < triggerAt)
        {
            continue;
        }
        if (nowServerUnixSeconds > r.occurrenceUnixSeconds + 300)
        {
            // Missed window well past start; mark one-shot complete without stale popup.
            if (!r.recurring)
            {
                r.firedOnce = true;
            }
            continue;
        }

        const std::string key = MakeDedupeKey(r.realmKey, r.eventId, r.occurrenceUnixSeconds, r.offsetMinutes);
        if (m_firedOccurrenceKeys.contains(key))
        {
            r.firedOnce = true;
            continue;
        }

        std::string titleEn = r.eventId;
        std::string titleVi = r.eventId;
        for (const auto& ev : m_events)
        {
            if (ev.eventId == r.eventId)
            {
                if (!ev.titleEn.empty())
                    titleEn = ev.titleEn;
                if (!ev.titleVi.empty())
                    titleVi = ev.titleVi;
                break;
            }
        }

        DueReminderNotification note;
        note.realmKey = r.realmKey;
        note.eventId = r.eventId;
        note.occurrenceUnixSeconds = r.occurrenceUnixSeconds;
        note.offsetMinutes = r.offsetMinutes;
        if (r.offsetMinutes > 0)
        {
            note.toastTextEn = titleEn + " starts in " + std::to_string(r.offsetMinutes) + "m";
            note.toastTextVi = titleVi + " bắt đầu sau " + std::to_string(r.offsetMinutes) + " phút";
        }
        else
        {
            note.toastTextEn = titleEn + " is opening now";
            note.toastTextVi = titleVi + " đang mở ngay bây giờ";
        }

        note.playChime = !audioMuted;
        if (note.playChime && chimeCb)
        {
            chimeCb(r.eventId, r.offsetMinutes);
        }

        note.showTrayToast = false;
        if (windowMinimizedOrUnfocused)
        {
            const std::string titleText = vi ? "Lịch Sự Kiện HNMO" : "HNMO Events";
            const std::string bodyText = vi ? note.toastTextVi : note.toastTextEn;
            if (trayCb)
            {
                note.showTrayToast = trayCb(titleText, bodyText);
            }
        }

        m_firedOccurrenceKeys.insert(key);
        r.firedOnce = true;
        fired.push_back(std::move(note));
    }

    return fired;
}

EventsTimetableViewModel EventsTimetableWindow::BuildViewModel(
    std::string_view locale,
    std::int64_t clientNowUnixSeconds,
    int viewportWidth) const
{
    EventsTimetableViewModel vm;
    vm.hudButtonVisible = m_featureEnabled;
    if (!IsOpen())
    {
        return vm;
    }

    const bool vi = ToLowerAscii(locale) == "vi";
    const std::int64_t nowServer = GetServerAdjustedNowSeconds(clientNowUnixSeconds);
    vm.open = true;
    vm.mobileLayout = viewportWidth > 0 && viewportWidth <= 480;
    vm.widthPx = vm.mobileLayout ? std::max(320, viewportWidth - 24) : 520;
    vm.realmKey = m_realmKey;
    vm.scheduleRevision = m_scheduleRevision;
    vm.titleText = vi ? "Bảng Sự Kiện (F8)" : "Events Schedule (F8)";

    for (const auto& ev : m_events)
    {
        TimetableRowView row;
        row.eventId = ev.eventId;
        row.title = (vi && !ev.titleVi.empty()) ? ev.titleVi : ev.titleEn;
        row.mapId = ev.mapId;
        row.countdownSeconds = std::max<std::int64_t>(0, ev.nextStartUnixSeconds - nowServer);
        if (row.countdownSeconds == 0)
            row.status = EventLiveStatus::OpenNow;
        else if (row.countdownSeconds <= kStartingSoonThresholdSeconds)
            row.status = EventLiveStatus::StartingSoon;
        else
            row.status = EventLiveStatus::Upcoming;

        for (const auto& r : m_reminders)
        {
            if (r.eventId == ev.eventId && !r.firedOnce)
            {
                row.hasReminder = true;
                row.reminderOffsetMinutes = r.offsetMinutes;
                break;
            }
        }
        vm.rows.push_back(std::move(row));
    }

    return vm;
}

bool EventsTimetableWindow::TryShowWindowsTrayNotification(
    void* nativeWindowHandle,
    std::string_view titleUtf8,
    std::string_view bodyUtf8)
{
#ifdef _WIN32
    HWND hwnd = static_cast<HWND>(nativeWindowHandle);
    if (hwnd == nullptr || !IsWindow(hwnd))
    {
        return false;
    }
    const std::wstring wTitle = Utf8ToWideWin(titleUtf8);
    const std::wstring wBody = Utf8ToWideWin(bodyUtf8);

    NOTIFYICONDATAW nid{};
    nid.cbSize = sizeof(nid);
    nid.hWnd = hwnd;
    nid.uID = 0x484E;
    nid.uFlags = NIF_INFO | NIF_TIP;
    nid.dwInfoFlags = NIIF_INFO | NIIF_NOSOUND;
    wcsncpy_s(nid.szTip, L"HNMO", _TRUNCATE);
    wcsncpy_s(nid.szInfoTitle, wTitle.c_str(), _TRUNCATE);
    wcsncpy_s(nid.szInfo, wBody.c_str(), _TRUNCATE);

    if (Shell_NotifyIconW(NIM_ADD, &nid) == FALSE)
    {
        return false;
    }
    Shell_NotifyIconW(NIM_MODIFY, &nid);
    return true;
#else
    (void)nativeWindowHandle;
    (void)titleUtf8;
    (void)bodyUtf8;
    return false;
#endif
}

bool EventsTimetableWindow::SaveTextFileAtomic(
    const std::filesystem::path& filePath,
    std::string_view text)
{
    std::error_code ec;
    if (filePath.has_parent_path())
    {
        std::filesystem::create_directories(filePath.parent_path(), ec);
    }

    std::filesystem::path tmpPath = filePath;
    tmpPath += ".tmp";
    {
        std::ofstream out(tmpPath, std::ios::binary | std::ios::trunc);
        if (!out)
        {
            return false;
        }
        out.write(text.data(), static_cast<std::streamsize>(text.size()));
        out.flush();
        out.close();
        if (out.fail())
        {
            std::filesystem::remove(tmpPath, ec);
            return false;
        }
    }

#ifdef _WIN32
    if (MoveFileExW(tmpPath.c_str(), filePath.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH) != FALSE)
    {
        return true;
    }
    std::filesystem::remove(tmpPath, ec);
    return false;
#else
    std::filesystem::rename(tmpPath, filePath, ec);
    if (ec)
    {
        std::filesystem::remove(tmpPath, ec);
        return false;
    }
    return true;
#endif
}

std::string EventsTimetableWindow::LoadTextFile(const std::filesystem::path& filePath)
{
    std::ifstream in(filePath, std::ios::binary);
    if (!in)
    {
        return {};
    }
    std::ostringstream ss;
    ss << in.rdbuf();
    return ss.str();
}

EventsTimetableWindow& GlobalEventsTimetableWindow()
{
    static EventsTimetableWindow instance;
    return instance;
}
} // namespace UI::QoL
