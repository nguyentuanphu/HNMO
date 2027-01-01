// <copyright file="HangWatchdog.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <atomic>
#include <condition_variable>
#include <cstdint>
#include <deque>
#include <filesystem>
#include <mutex>
#include <string>
#include <string_view>
#include <thread>

namespace App
{
inline constexpr std::int64_t kDefaultHangThresholdMs = 10000;
inline constexpr std::size_t kMaxHangBreadcrumbs = 16;

/// Scrubs passwords, tokens, emails, account names, and character names before writing a hang report.
[[nodiscard]] std::string SanitizeHangReportLine(std::string_view line);

/// Writes a single redacted local hang report to `reportPath` and returns true on success.
bool WriteHangReport(
    const std::filesystem::path& reportPath,
    std::string_view phase,
    std::int64_t stalledMs,
    const std::deque<std::string>& breadcrumbs) noexcept;

/// Checks whether a hang report from the previous run exists; if so, rotates it to
/// `<reportPath>.last` (so the prompt appears only once) and returns true.
[[nodiscard]] bool ConsumePendingHangReport(const std::filesystem::path& reportPath) noexcept;

/// Lightweight background watchdog that detects main-loop stalls (>= thresholdMs),
/// writes one redacted local report with the last breadcrumb lines, and flags the next
/// startup to offer lower graphics (`OfficeCompatMode`).
class HangWatchdog
{
public:
    HangWatchdog() = default;
    ~HangWatchdog();

    HangWatchdog(const HangWatchdog&) = delete;
    HangWatchdog& operator=(const HangWatchdog&) = delete;

    void Start(std::filesystem::path reportPath,
               std::int64_t thresholdMs = kDefaultHangThresholdMs,
               bool startPaused = false);
    void Stop() noexcept;

    void MarkFirstFrame(std::int64_t nowMs = -1) noexcept;
    void RecordHeartbeat(std::string_view phase, std::int64_t nowMs = -1) noexcept;
    void RecordBreadcrumb(std::string_view line);
    void SetPaused(bool paused, std::int64_t nowMs = -1) noexcept;
    [[nodiscard]] bool IsPaused() const noexcept { return m_paused.load(); }
    [[nodiscard]] bool IsWaitingForFirstFrame() const noexcept { return m_waitingForFirstFrame.load(); }

    /// Evaluates whether the heartbeat is stale; writes the report once per stall episode.
    /// When `clockJumpMs` exceeds kSleepJumpThresholdMs, treats it as sleep/wake and resets heartbeat.
    bool CheckOnce(std::int64_t nowMs, std::int64_t prevWatchTickMs = -1);

    [[nodiscard]] bool IsRunning() const noexcept { return m_running.load(); }
    [[nodiscard]] bool DidReportCurrentStall() const noexcept { return m_reportedThisStall.load(); }

private:
    static std::int64_t SteadyNowMs() noexcept;
    void WatchLoop();

    std::filesystem::path m_reportPath;
    std::int64_t m_thresholdMs = kDefaultHangThresholdMs;
    std::atomic<bool> m_running{false};
    std::atomic<bool> m_waitingForFirstFrame{false};
    std::atomic<bool> m_paused{false};
    std::atomic<bool> m_reportedThisStall{false};
    std::atomic<std::int64_t> m_lastHeartbeatMs{0};

    mutable std::mutex m_mutex;
    std::condition_variable m_cv;
    std::string m_activePhase{"startup"};
    std::deque<std::string> m_breadcrumbs;
    std::thread m_thread;
};

[[nodiscard]] HangWatchdog& GlobalHangWatchdog();
} // namespace App
