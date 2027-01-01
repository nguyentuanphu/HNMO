// <copyright file="PingDisplay.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstddef>
#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace UI::Hud
{
enum class NetworkQualityTier : std::uint8_t
{
    Good,
    Fair,
    Poor,
};

inline constexpr std::size_t kPingWindowSize = 20;
inline constexpr int kGoodRttMaxExclusiveMs = 80;
inline constexpr int kFairRttMaxInclusiveMs = 180;
inline constexpr std::uint8_t kPingEchoGroup = 0xF5;
inline constexpr std::uint8_t kPingEchoSubCode = 0x86;
inline constexpr std::size_t kPingEchoPacketSize = 13;
inline constexpr std::int64_t kPingEchoIntervalMs = 5000;
inline constexpr std::int64_t kPingEchoTimeoutMs = 10000;

struct PingDisplaySnapshot
{
    bool connected = false;
    std::size_t sampleCount = 0;
    std::optional<int> medianRttMs;
    std::optional<int> p95RttMs;
    int packetLossPercent = 0;
    NetworkQualityTier tier = NetworkQualityTier::Poor;
    std::string textEn;
    std::string textVi;
    std::string tooltipEn;
    std::string tooltipVi;
};

/// Rolling RTT / packet-loss indicator matching the web client's `networkQualityIndicator.ts`
/// wording and thresholds (`Good` < 80ms, `Fair` <= 180ms, `Poor` > 180ms).
class PingDisplayTracker
{
public:
    explicit PingDisplayTracker(std::size_t windowSize = kPingWindowSize);

    void SetConnected(bool connected) noexcept;
    void RecordPingMs(double rttMs);
    void RecordLoss();
    void RecordServerPingArrival(std::int64_t nowMs) noexcept;
    void Reset() noexcept;

    /// Builds a 13-byte C2 00 0D F5 86 <uint64 LE nowMs> echo request.
    [[nodiscard]] static bool BuildPingEchoPacket(std::int64_t nowMs, std::uint8_t outPacket[kPingEchoPacketSize]) noexcept;
    /// Returns true when enough time has elapsed since the last probe and updates last-sent time.
    [[nodiscard]] bool ShouldSendEcho(std::int64_t nowMs) noexcept;
    /// Records a lost sample when an in-flight echo receives no reply within kPingEchoTimeoutMs.
    bool CheckEchoTimeout(std::int64_t nowMs);
    /// Parses a 13-byte F5 86 echo reply and records exact RTT. Returns true if valid.
    bool HandlePingEchoPacket(const std::uint8_t* data, std::size_t size, std::int64_t nowMs);

    [[nodiscard]] PingDisplaySnapshot GetSnapshot() const;
    [[nodiscard]] std::string FormatHudText(std::string_view locale) const;

    [[nodiscard]] static NetworkQualityTier ClassifyTier(std::optional<int> rttMs, bool connected) noexcept;

private:
    void PushSample(std::optional<int> sample);

    std::size_t m_windowSize;
    std::vector<std::optional<int>> m_samples;
    bool m_connected = false;
    std::int64_t m_lastServerPingMs = 0;
    std::int64_t m_lastEchoSentMs = 0;
    std::int64_t m_inFlightEchoSentMs = 0;
};

[[nodiscard]] PingDisplayTracker& GlobalPingDisplayTracker();
} // namespace UI::Hud
