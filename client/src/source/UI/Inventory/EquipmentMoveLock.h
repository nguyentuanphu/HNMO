#pragma once

#include <chrono>
#include <cstdint>

namespace mu::ui::inventory
{
    class EquipmentMoveLock
    {
    public:
        static constexpr std::uint64_t kDefaultTimeoutMs = 10000;

        static EquipmentMoveLock& Instance()
        {
            static EquipmentMoveLock instance;
            return instance;
        }

        static std::uint64_t NowMs() noexcept
        {
            const auto now = std::chrono::steady_clock::now().time_since_epoch();
            return static_cast<std::uint64_t>(
                std::chrono::duration_cast<std::chrono::milliseconds>(now).count());
        }

        void Acquire(std::uint64_t nowMs) noexcept
        {
            m_locked = true;
            m_acquiredAtMs = nowMs;
        }

        void Release() noexcept
        {
            m_locked = false;
            m_acquiredAtMs = 0;
        }

        bool IsLocked(bool externalFlag, std::uint64_t nowMs,
                      std::uint64_t timeoutMs = kDefaultTimeoutMs) const noexcept
        {
            if (!externalFlag)
                return false;
            if (!m_locked)
                return true;
            return (nowMs >= m_acquiredAtMs) && ((nowMs - m_acquiredAtMs) < timeoutMs);
        }

    private:
        bool m_locked = false;
        std::uint64_t m_acquiredAtMs = 0;
    };
} // namespace mu::ui::inventory
