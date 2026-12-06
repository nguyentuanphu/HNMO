#pragma once

// When each skill a character cast will be ready again, as the server counts it. CharacterAttribute->SkillDelay
// holds the cool times by skill-list slot only, so they stayed when the slots changed: after a relog the sweep of
// the last character's skills ran on whatever the new list put in those slots, and after a reconnect it ran on
// although the server (whose cool times live with the connection) had started them over (i174).
//
// The memory keeps them by character and skill number, in real time (the server's clock runs while the client is at
// character select). A full skill list rebuilds the slots' cool times from it; a new game-server connection clears it.
#include <algorithm>
#include <chrono>
#include <map>
#include <string>
#include <string_view>
#include <utility>

namespace GameLogic::Skills
{
class SkillCooldownMemory
{
public:
    using Clock = std::chrono::steady_clock;

    // The character's skill was cast with a cool time of `delayMs` at `now`.
    void Record(std::wstring_view character, int skill, int delayMs, Clock::time_point now)
    {
        if (character.empty() || delayMs <= 0)
            return;
        m_readyAt[{std::wstring(character), skill}] = now + std::chrono::milliseconds(delayMs);
    }

    // The milliseconds the character's skill still cools down at `now`; 0 when it is ready or was never cast.
    [[nodiscard]] int RemainingMs(std::wstring_view character, int skill, Clock::time_point now) const
    {
        const auto it = m_readyAt.find({std::wstring(character), skill});
        if (it == m_readyAt.end() || it->second <= now)
            return 0;
        const auto left = std::chrono::ceil<std::chrono::milliseconds>(it->second - now).count();
        return static_cast<int>(std::min<long long>(left, 0x7fffffff));
    }

    // A new game-server connection: the server's cool times start over.
    void Clear() { m_readyAt.clear(); }

    [[nodiscard]] bool Empty() const { return m_readyAt.empty(); }

private:
    std::map<std::pair<std::wstring, int>, Clock::time_point> m_readyAt;
};

// The client's one memory (the hero's casts).
inline SkillCooldownMemory& CooldownMemory()
{
    static SkillCooldownMemory memory;
    return memory;
}

// The slots' cool times for a character's skill list, from the memory: slot i gets the time left for skills[i].
template <class Skills, class Delays>
void RestoreSlotCooldowns(const SkillCooldownMemory& memory, std::wstring_view character, const Skills& skills,
                          Delays& delays, int slotCount, SkillCooldownMemory::Clock::time_point now)
{
    for (int slot = 0; slot < slotCount; ++slot)
        delays[slot] = memory.RemainingMs(character, static_cast<int>(skills[slot]), now);
}
} // namespace GameLogic::Skills
