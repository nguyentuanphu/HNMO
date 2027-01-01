// <copyright file="PingDisplay.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "UI/HUD/PingDisplay.h"

#include <algorithm>
#include <cmath>
#include <cstdio>

namespace UI::Hud
{
namespace
{
int Percentile(const std::vector<int>& sorted, double p)
{
    if (sorted.empty())
        return 0;
    if (sorted.size() == 1)
        return sorted[0];
    const std::size_t rawIdx = static_cast<std::size_t>(std::ceil((p / 100.0) * static_cast<double>(sorted.size())));
    const std::size_t idx = rawIdx == 0 ? 0 : std::min(sorted.size() - 1, rawIdx - 1);
    return sorted[idx];
}

const char* TierLabelEn(NetworkQualityTier tier) noexcept
{
    switch (tier)
    {
    case NetworkQualityTier::Good: return "Good";
    case NetworkQualityTier::Fair: return "Fair";
    case NetworkQualityTier::Poor:
    default: return "Poor";
    }
}

const char* TierLabelVi(NetworkQualityTier tier) noexcept
{
    switch (tier)
    {
    case NetworkQualityTier::Good: return "Tốt";
    case NetworkQualityTier::Fair: return "Trung bình";
    case NetworkQualityTier::Poor:
    default: return "Kém";
    }
}

bool IsViLocale(std::string_view locale) noexcept
{
    return locale.size() >= 2 &&
           (locale[0] == 'v' || locale[0] == 'V') &&
           (locale[1] == 'i' || locale[1] == 'I');
}
} // namespace

PingDisplayTracker::PingDisplayTracker(std::size_t windowSize)
    : m_windowSize(std::max<std::size_t>(1, windowSize))
{
}

void PingDisplayTracker::SetConnected(bool connected) noexcept
{
    m_connected = connected;
}

void PingDisplayTracker::RecordPingMs(double rttMs)
{
    if (!std::isfinite(rttMs) || rttMs < 0.0)
        return;
    m_connected = true;
    PushSample(static_cast<int>(std::llround(rttMs)));
}

void PingDisplayTracker::RecordLoss()
{
    PushSample(std::nullopt);
}

void PingDisplayTracker::RecordServerPingArrival(std::int64_t nowMs) noexcept
{
    m_connected = true;
    m_lastServerPingMs = nowMs;
}

void PingDisplayTracker::Reset() noexcept
{
    m_samples.clear();
    m_connected = false;
    m_lastServerPingMs = 0;
    m_lastEchoSentMs = 0;
    m_inFlightEchoSentMs = 0;
}

bool PingDisplayTracker::BuildPingEchoPacket(std::int64_t nowMs, std::uint8_t outPacket[kPingEchoPacketSize]) noexcept
{
    if (outPacket == nullptr || nowMs < 0)
        return false;
    outPacket[0] = 0xC2;
    outPacket[1] = 0x00;
    outPacket[2] = static_cast<std::uint8_t>(kPingEchoPacketSize);
    outPacket[3] = kPingEchoGroup;
    outPacket[4] = kPingEchoSubCode;
    const std::uint64_t ts = static_cast<std::uint64_t>(nowMs);
    for (int i = 0; i < 8; ++i)
    {
        outPacket[5 + i] = static_cast<std::uint8_t>((ts >> (i * 8)) & 0xFFu);
    }
    return true;
}

bool PingDisplayTracker::ShouldSendEcho(std::int64_t nowMs) noexcept
{
    if (m_inFlightEchoSentMs > 0)
        return false;
    if (m_lastEchoSentMs > 0 && (nowMs - m_lastEchoSentMs) < kPingEchoIntervalMs)
        return false;
    m_lastEchoSentMs = nowMs;
    m_inFlightEchoSentMs = nowMs;
    return true;
}

bool PingDisplayTracker::CheckEchoTimeout(std::int64_t nowMs)
{
    if (m_inFlightEchoSentMs <= 0)
        return false;
    if ((nowMs - m_inFlightEchoSentMs) < kPingEchoTimeoutMs)
        return false;
    m_inFlightEchoSentMs = 0;
    RecordLoss();
    return true;
}

bool PingDisplayTracker::HandlePingEchoPacket(const std::uint8_t* data, std::size_t size, std::int64_t nowMs)
{
    if (data == nullptr || size < kPingEchoPacketSize ||
        data[0] != 0xC2 || data[3] != kPingEchoGroup || data[4] != kPingEchoSubCode)
    {
        return false;
    }
    std::uint64_t sentTs = 0;
    for (int i = 0; i < 8; ++i)
    {
        sentTs |= static_cast<std::uint64_t>(data[5 + i]) << (i * 8);
    }
    if (sentTs == 0 || static_cast<std::int64_t>(sentTs) > nowMs)
        return false;
    const std::int64_t rttMs = nowMs - static_cast<std::int64_t>(sentTs);
    if (rttMs > 60000)
        return false;
    m_inFlightEchoSentMs = 0;
    RecordPingMs(static_cast<double>(rttMs));
    return true;
}

NetworkQualityTier PingDisplayTracker::ClassifyTier(std::optional<int> rttMs, bool connected) noexcept
{
    if (!connected || !rttMs.has_value() || *rttMs < 0)
        return NetworkQualityTier::Poor;
    if (*rttMs < kGoodRttMaxExclusiveMs)
        return NetworkQualityTier::Good;
    if (*rttMs <= kFairRttMaxInclusiveMs)
        return NetworkQualityTier::Fair;
    return NetworkQualityTier::Poor;
}

PingDisplaySnapshot PingDisplayTracker::GetSnapshot() const
{
    std::vector<int> rtts;
    rtts.reserve(m_samples.size());
    for (const auto& s : m_samples)
    {
        if (s.has_value())
            rtts.push_back(*s);
    }
    std::sort(rtts.begin(), rtts.end());

    const std::size_t lost = m_samples.size() - rtts.size();
    const int lossPct = m_samples.empty()
        ? 0
        : static_cast<int>(std::llround((static_cast<double>(lost) / static_cast<double>(m_samples.size())) * 100.0));

    PingDisplaySnapshot snap;
    snap.connected = m_connected;
    snap.sampleCount = m_samples.size();
    snap.packetLossPercent = lossPct;
    if (!rtts.empty())
    {
        snap.medianRttMs = Percentile(rtts, 50.0);
        snap.p95RttMs = Percentile(rtts, 95.0);
    }
    snap.tier = ClassifyTier(snap.medianRttMs, m_connected);

    if (!m_connected)
    {
        snap.textEn = "Disconnected";
        snap.textVi = "Mất kết nối";
        snap.tooltipEn = "Disconnected";
        snap.tooltipVi = "Mất kết nối";
        return snap;
    }

    if (!snap.medianRttMs.has_value())
    {
        snap.textEn = "Ping --";
        snap.textVi = "Ping --";
        snap.tooltipEn = "Ping --";
        snap.tooltipVi = "Ping --";
        return snap;
    }

    char medBuf[24]{};
    char p95Buf[24]{};
    std::snprintf(medBuf, sizeof(medBuf), "%dms", *snap.medianRttMs);
    std::snprintf(p95Buf, sizeof(p95Buf), "%dms", *snap.p95RttMs);

    char enBuf[128]{};
    char viBuf[128]{};
    std::snprintf(enBuf, sizeof(enBuf), "%s · Ping %s", TierLabelEn(snap.tier), medBuf);
    std::snprintf(viBuf, sizeof(viBuf), "%s · Ping %s", TierLabelVi(snap.tier), medBuf);
    snap.textEn = enBuf;
    snap.textVi = viBuf;

    std::snprintf(enBuf, sizeof(enBuf), "%s · Ping %s (P95 %s, loss %d%%)",
                  TierLabelEn(snap.tier), medBuf, p95Buf, snap.packetLossPercent);
    std::snprintf(viBuf, sizeof(viBuf), "%s · Ping %s (P95 %s, mất gói %d%%)",
                  TierLabelVi(snap.tier), medBuf, p95Buf, snap.packetLossPercent);
    snap.tooltipEn = enBuf;
    snap.tooltipVi = viBuf;
    return snap;
}

std::string PingDisplayTracker::FormatHudText(std::string_view locale) const
{
    const auto snap = GetSnapshot();
    return IsViLocale(locale) ? snap.textVi : snap.textEn;
}

void PingDisplayTracker::PushSample(std::optional<int> sample)
{
    m_samples.push_back(sample);
    if (m_samples.size() > m_windowSize)
    {
        m_samples.erase(m_samples.begin(), m_samples.begin() + static_cast<std::ptrdiff_t>(m_samples.size() - m_windowSize));
    }
}

PingDisplayTracker& GlobalPingDisplayTracker()
{
    static PingDisplayTracker instance;
    return instance;
}
} // namespace UI::Hud
