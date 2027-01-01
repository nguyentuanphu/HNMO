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

    [[nodiscard]] PingDisplaySnapshot GetSnapshot() const;
    [[nodiscard]] std::string FormatHudText(std::string_view locale) const;

    [[nodiscard]] static NetworkQualityTier ClassifyTier(std::optional<int> rttMs, bool connected) noexcept;

private:
    void PushSample(std::optional<int> sample);

    std::size_t m_windowSize;
    std::vector<std::optional<int>> m_samples;
    bool m_connected = false;
    std::int64_t m_lastServerPingMs = 0;
};

[[nodiscard]] PingDisplayTracker& GlobalPingDisplayTracker();
} // namespace UI::Hud
