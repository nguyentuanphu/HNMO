#pragma once

#include <cstdint>
#include <limits>

namespace Render
{
struct DeviceFailureOutcome
{
    bool deviceLost = false;
    bool newlyLost = false;
    bool shouldLog = false;
    std::uint32_t consecutiveFailures = 0u;
};

// Tracks consecutive hard GPU submission/acquisition failures across frames so a
// lost device latches cleanly, rate-limits failure logs, and recovers only
// across an explicit Reset()/re-init.
class SdlGpuDeviceHealth final
{
public:
    static constexpr std::uint32_t kDefaultLostThreshold = 3u;

    explicit constexpr SdlGpuDeviceHealth(std::uint32_t threshold = kDefaultLostThreshold) noexcept
        : m_threshold(threshold == 0u ? 1u : threshold)
    {
    }

    constexpr void Reset() noexcept
    {
        m_consecutiveFailures = 0u;
        m_deviceLost = false;
    }

    constexpr void RecordSuccess() noexcept
    {
        // A healthy frame clears a transient failure streak, while an already-lost
        // device remains latched until Shutdown()/Init() explicitly resets state.
        if (!m_deviceLost)
        {
            m_consecutiveFailures = 0u;
        }
    }

    [[nodiscard]] constexpr DeviceFailureOutcome RecordFailure() noexcept
    {
        const bool wasLost = m_deviceLost;
        if (m_consecutiveFailures < (std::numeric_limits<std::uint32_t>::max)())
        {
            ++m_consecutiveFailures;
        }
        if (m_consecutiveFailures >= m_threshold)
        {
            m_deviceLost = true;
        }
        const bool newlyLost = !wasLost && m_deviceLost;
        const bool shouldLog =
            newlyLost ||
            (!wasLost && (m_consecutiveFailures <= 3u || (m_consecutiveFailures & (m_consecutiveFailures - 1u)) == 0u));
        return DeviceFailureOutcome{m_deviceLost, newlyLost, shouldLog, m_consecutiveFailures};
    }

    [[nodiscard]] constexpr bool IsDeviceLost() const noexcept
    {
        return m_deviceLost;
    }

    [[nodiscard]] constexpr std::uint32_t ConsecutiveFailures() const noexcept
    {
        return m_consecutiveFailures;
    }

    [[nodiscard]] constexpr std::uint32_t Threshold() const noexcept
    {
        return m_threshold;
    }

private:
    std::uint32_t m_threshold = kDefaultLostThreshold;
    std::uint32_t m_consecutiveFailures = 0u;
    bool m_deviceLost = false;
};
} // namespace Render
