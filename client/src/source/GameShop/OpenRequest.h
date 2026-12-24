#pragma once

#include <chrono>

namespace GameShop
{
// The player asked for the cash shop. The server may refuse without a word (an arena battle): after kAnswerWait it can
// be asked again.
class OpenRequest
{
public:
    using Clock = std::chrono::steady_clock;

    static constexpr std::chrono::seconds kAnswerWait{5};

    void Ask(Clock::time_point now) { m_answerUntil = now + kAnswerWait; }
    void Answered() { m_answerUntil = {}; }

    [[nodiscard]] bool IsWaiting(Clock::time_point now) const { return now < m_answerUntil; }

private:
    Clock::time_point m_answerUntil{};
};
} // namespace GameShop
