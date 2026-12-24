#include "GameShop/BalanceRefresh.h"

namespace GameShop
{
bool BalanceRefresh::Press(Clock::time_point now)
{
    if (IsLocked(now))
        return false;
    m_lockedUntil = now + kLock;
    return true;
}

void BalanceRefresh::ExpectAnswer(Clock::time_point now)
{
    m_answerUntil = now + kAnswerWait;
}

bool BalanceRefresh::TakeAnswer(Clock::time_point now)
{
    const bool answersPress = now < m_answerUntil;
    Forget();
    return answersPress;
}

void BalanceRefresh::Forget()
{
    m_answerUntil = {};
}
} // namespace GameShop
