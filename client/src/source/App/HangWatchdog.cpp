// <copyright file="HangWatchdog.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "App/HangWatchdog.h"

#include <algorithm>
#include <cctype>
#include <chrono>
#include <ctime>
#include <fstream>
#include <regex>

namespace App
{
namespace
{
std::string FormatUtcIsoNow()
{
    const auto now = std::chrono::system_clock::now();
    const std::time_t tt = std::chrono::system_clock::to_time_t(now);
    std::tm utc{};
#ifdef _WIN32
    gmtime_s(&utc, &tt);
#else
    gmtime_r(&tt, &utc);
#endif
    char buf[32]{};
    std::snprintf(buf, sizeof(buf), "%04d-%02d-%02dT%02d:%02d:%02dZ",
                  utc.tm_year + 1900, utc.tm_mon + 1, utc.tm_mday,
                  utc.tm_hour, utc.tm_min, utc.tm_sec);
    return buf;
}
} // namespace

std::string SanitizeHangReportLine(std::string_view line)
{
    std::string clean;
    clean.reserve(std::min<std::size_t>(line.size(), 240));
    for (unsigned char ch : line)
    {
        if (clean.size() >= 240)
            break;
        if (ch == '\r' || ch == '\n' || ch == '\t')
            clean.push_back(' ');
        else if (ch >= 0x20 && ch != 0x7F)
            clean.push_back(static_cast<char>(ch));
    }

    // Mask key=value or key:value pairs for passwords, tokens, secrets, emails, accounts, and character names.
    static const std::regex kSensitivePair(
        R"(\b(password|passwd|pass|pwd|token|secret|auth|bearer|apikey|api_key|email|account|user|username|character|char|hero|name)\s*[:=]\s*([^\s,;\"']+))",
        std::regex::icase);
    clean = std::regex_replace(clean, kSensitivePair, "$1=[redacted]");

    // Mask bare email addresses.
    static const std::regex kEmail(R"([A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,})");
    clean = std::regex_replace(clean, kEmail, "[redacted-email]");
    return clean;
}

bool WriteHangReport(
    const std::filesystem::path& reportPath,
    std::string_view phase,
    std::int64_t stalledMs,
    const std::deque<std::string>& breadcrumbs) noexcept
{
    try
    {
        if (reportPath.has_parent_path())
        {
            std::error_code ec;
            std::filesystem::create_directories(reportPath.parent_path(), ec);
        }

        std::ofstream out(reportPath, std::ios::out | std::ios::trunc | std::ios::binary);
        if (!out.is_open())
            return false;

        out << "HNMO Local Hang Report\n";
        out << "TimeUtc=" << FormatUtcIsoNow() << "\n";
        out << "Phase=" << SanitizeHangReportLine(phase) << "\n";
        out << "StalledSeconds=" << (stalledMs / 1000) << "\n";
        out << "OfferLowerGraphics=1\n";
        out << "LastLines:\n";
        for (const auto& line : breadcrumbs)
        {
            out << "  " << SanitizeHangReportLine(line) << "\n";
        }
        out.flush();
        return out.good();
    }
    catch (...)
    {
        return false;
    }
}

bool ConsumePendingHangReport(const std::filesystem::path& reportPath) noexcept
{
    try
    {
        std::error_code ec;
        if (!std::filesystem::exists(reportPath, ec) || ec)
            return false;

        std::filesystem::path rotated = reportPath;
        rotated += ".last";
        std::filesystem::remove(rotated, ec);
        ec.clear();
        std::filesystem::rename(reportPath, rotated, ec);
        if (ec)
        {
            // Fall back to removing the trigger file so startup never loops on the prompt.
            ec.clear();
            std::filesystem::remove(reportPath, ec);
        }
        return true;
    }
    catch (...)
    {
        return false;
    }
}

HangWatchdog::~HangWatchdog()
{
    Stop();
}

std::int64_t HangWatchdog::SteadyNowMs() noexcept
{
    return std::chrono::duration_cast<std::chrono::milliseconds>(
               std::chrono::steady_clock::now().time_since_epoch())
        .count();
}

void HangWatchdog::Start(std::filesystem::path reportPath, std::int64_t thresholdMs, bool startPaused)
{
    Stop();
    {
        std::lock_guard<std::mutex> lock(m_mutex);
        m_reportPath = std::move(reportPath);
        m_thresholdMs = std::max<std::int64_t>(1000, thresholdMs);
        m_reportedThisStall.store(false);
        m_waitingForFirstFrame.store(startPaused);
        m_lastHeartbeatMs.store(SteadyNowMs());
        m_running.store(true);
    }
    m_thread = std::thread([this]() { WatchLoop(); });
}

void HangWatchdog::Stop() noexcept
{
    if (!m_running.exchange(false))
        return;
    m_cv.notify_all();
    if (m_thread.joinable())
    {
        m_thread.join();
    }
}

void HangWatchdog::MarkFirstFrame(std::int64_t nowMs) noexcept
{
    if (m_waitingForFirstFrame.exchange(false))
    {
        const std::int64_t ts = nowMs >= 0 ? nowMs : SteadyNowMs();
        m_lastHeartbeatMs.store(ts);
        m_reportedThisStall.store(false);
    }
}

void HangWatchdog::RecordHeartbeat(std::string_view phase, std::int64_t nowMs) noexcept
{
    const std::int64_t ts = nowMs >= 0 ? nowMs : SteadyNowMs();
    m_lastHeartbeatMs.store(ts);
    m_reportedThisStall.store(false);
    try
    {
        std::lock_guard<std::mutex> lock(m_mutex);
        m_activePhase.assign(phase.data(), phase.size());
    }
    catch (...)
    {
    }
}

void HangWatchdog::SetPaused(bool paused, std::int64_t nowMs) noexcept
{
    m_paused.store(paused);
    if (!paused)
    {
        const std::int64_t ts = nowMs >= 0 ? nowMs : SteadyNowMs();
        m_lastHeartbeatMs.store(ts);
        m_reportedThisStall.store(false);
    }
}

void HangWatchdog::RecordBreadcrumb(std::string_view line)
{
    std::string clean = SanitizeHangReportLine(line);
    std::lock_guard<std::mutex> lock(m_mutex);
    m_breadcrumbs.push_back(std::move(clean));
    while (m_breadcrumbs.size() > kMaxHangBreadcrumbs)
    {
        m_breadcrumbs.pop_front();
    }
}

bool HangWatchdog::CheckOnce(std::int64_t nowMs, std::int64_t prevWatchTickMs)
{
    constexpr std::int64_t kSleepJumpThresholdMs = 3000;
    if (m_waitingForFirstFrame.load() || m_paused.load())
    {
        m_lastHeartbeatMs.store(nowMs);
        return false;
    }
    if (prevWatchTickMs > 0 && (nowMs - prevWatchTickMs) > kSleepJumpThresholdMs)
    {
        // System sleep/wake or debugger pause: reset heartbeat instead of reporting a false hang.
        m_lastHeartbeatMs.store(nowMs);
        m_reportedThisStall.store(false);
        return false;
    }
    const std::int64_t last = m_lastHeartbeatMs.load();
    if (last <= 0)
        return false;
    const std::int64_t stalledMs = nowMs - last;
    if (stalledMs < m_thresholdMs)
        return false;
    if (m_reportedThisStall.exchange(true))
        return false;

    std::filesystem::path reportPath;
    std::string phase;
    std::deque<std::string> copy;
    {
        std::lock_guard<std::mutex> lock(m_mutex);
        reportPath = m_reportPath;
        phase = m_activePhase;
        copy = m_breadcrumbs;
    }
    return WriteHangReport(reportPath, phase, stalledMs, copy);
}

void HangWatchdog::WatchLoop()
{
    std::int64_t prevTick = SteadyNowMs();
    std::unique_lock<std::mutex> lock(m_mutex);
    while (m_running.load())
    {
        m_cv.wait_for(lock, std::chrono::seconds(1), [this]() { return !m_running.load(); });
        if (!m_running.load())
            break;
        const std::int64_t now = SteadyNowMs();
        lock.unlock();
        CheckOnce(now, prevTick);
        prevTick = now;
        lock.lock();
    }
}

HangWatchdog& GlobalHangWatchdog()
{
    static HangWatchdog instance;
    return instance;
}
} // namespace App
