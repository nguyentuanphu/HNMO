#pragma once

#include <chrono>

namespace GameShop
{
// The refresh button: locked for a moment after a press, and "balance updated" only for an answer to that press.
class BalanceRefresh
{
public:
    using Clock = std::chrono::steady_clock;

    static constexpr std::chrono::seconds kLock{2};
    static constexpr std::chrono::seconds kAnswerWait{5};

    // False while locked: nothing may be asked then.
    bool Press(Clock::time_point now);
    // The balance was asked for: an answer within kAnswerWait is the press's.
    void ExpectAnswer(Clock::time_point now);
    // The balance came. True once per press, when it answers one.
    bool TakeAnswer(Clock::time_point now);
    // The shop closed: a later answer is nobody's.
    void Forget();

    [[nodiscard]] bool IsLocked(Clock::time_point now) const { return now < m_lockedUntil; }

private:
    Clock::time_point m_lockedUntil{};
    Clock::time_point m_answerUntil{};
};
} // namespace GameShop
