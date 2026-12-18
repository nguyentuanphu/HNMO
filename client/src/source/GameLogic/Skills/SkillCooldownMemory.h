#pragma once

// When each skill a character cast will be ready again, as the server counts it. CharacterAttribute->SkillDelay
// holds the cool times by skill-list slot only, so they stayed when the slots changed: after a relog the sweep of
// the last character's skills ran on whatever the new list put in those slots (i174), and keeping them only by
// character name let another Realm or account collide (i176).
//
// The memory keeps them by Realm, account, character, and canonical cooldown group in real time, and accepts
// authoritative remaining times sent by the server on world entry (C2 F5 62).
#include <algorithm>
#include <chrono>
#include <cstdint>
#include <cstdlib>
#include <map>
#include <string>
#include <string_view>
#include <tuple>
#include <vector>

namespace GameLogic::Skills
{
/// Resolves master/strengthener skills that share their base skill's delay to that canonical base skill.
constexpr int CanonicalCooldownSkill(int skill) noexcept
{
    switch (skill)
    {
    case 346: return 344; // Blood Storm Strengthener -> Blood Storm
    case 429: return 426; // Party Healing Strengthener -> Party Healing
    case 433: return 430; // Bless Strengthener -> Bless
    case 434: return 427; // Poison Arrow Strengthener -> Poison Arrow
    case 459: return 221; // Weakness Strengthener -> Weakness
    case 460: return 222; // Innovation Strengthener -> Innovation
    case 463: return 461; // Blind Strengthener -> Blind
    case 469:
    case 470:
    case 472: return 218; // Berserker Strengthener/Proficiency/Mastery -> Berserker
    case 497: return 495; // Earth Prison Strengthener -> Earth Prison
    case 512:
    case 516: return 62;  // Earthshake Strengthener/Mastery -> Earthshake
    case 519: return 65;  // Electric Spark Strengthener -> Electric Spike
    case 524: return 521; // Iron Defense Strengthener -> Iron Defense
    case 560:
    case 561: return 264; // Dragon Roar Strengthener/Mastery -> Dragon Roar
    case 564:
    case 566: return 265; // Dragon Slasher Strengthener/Mastery -> Dragon Slasher
    case 567: return 565; // Blood Howling Strengthener -> Blood Howling
    default: return skill;
    }
}

/// Server-synced cooldown entry: (skill, remainingMs, totalMs).
struct ServerCooldownEntry
{
    int skill = 0;
    int remainingMs = 0;
    int totalMs = 0;
};

/// Parses a `C2 <lenH> <lenL> F5 62 {"c":[[skill,remMs,totMs],...]}` packet payload into `out`.
inline bool ParseServerCooldownSnapshotPacket(const std::uint8_t* data, int size, std::vector<ServerCooldownEntry>& out)
{
    out.clear();
    if (data == nullptr || size < 6 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x62)
        return false;

    int end = 5;
    while (end < size && data[end] != 0)
        ++end;

    const std::string_view json(reinterpret_cast<const char*>(data + 5), static_cast<std::size_t>(end - 5));
    const auto keyPos = json.find("\"c\"");
    if (keyPos == std::string_view::npos)
        return false;

    const auto outerStart = json.find('[', keyPos);
    if (outerStart == std::string_view::npos)
        return false;

    std::size_t pos = outerStart + 1;
    while (pos < json.size())
    {
        while (pos < json.size() && (json[pos] == ' ' || json[pos] == ',' || json[pos] == '\t' || json[pos] == '\r' || json[pos] == '\n'))
            ++pos;
        if (pos >= json.size() || json[pos] == ']')
            return true;
        if (json[pos] != '[')
            return false;
        ++pos;

        int nums[3]{0, 0, 0};
        for (int i = 0; i < 3; ++i)
        {
            while (pos < json.size() && (json[pos] == ' ' || json[pos] == ','))
                ++pos;
            if (pos >= json.size())
                return false;
            bool neg = false;
            if (json[pos] == '-')
            {
                neg = true;
                ++pos;
            }
            if (pos >= json.size() || json[pos] < '0' || json[pos] > '9')
                return false;
            long long val = 0;
            while (pos < json.size() && json[pos] >= '0' && json[pos] <= '9')
            {
                val = (val * 10) + (json[pos] - '0');
                if (val > 0x7fffffffLL)
                    val = 0x7fffffffLL;
                ++pos;
            }
            nums[i] = static_cast<int>(neg ? -val : val);
        }

        while (pos < json.size() && json[pos] != ']')
            ++pos;
        if (pos >= json.size())
            return false;
        ++pos;

        if (nums[0] > 0 && nums[1] > 0)
            out.push_back(ServerCooldownEntry{nums[0], nums[1], std::max(nums[1], nums[2])});
    }
    return false;
}

class SkillCooldownMemory
{
public:
    using Clock = std::chrono::steady_clock;

    void SetScope(std::wstring_view realm, std::wstring_view account)
    {
        m_currentRealm.assign(realm);
        m_currentAccount.assign(account);
    }

    [[nodiscard]] const std::wstring& CurrentRealm() const noexcept { return m_currentRealm; }
    [[nodiscard]] const std::wstring& CurrentAccount() const noexcept { return m_currentAccount; }

    // The character's skill was cast in the active (realm, account) with a cool time of `delayMs` at `now`.
    void Record(std::wstring_view character, int skill, int delayMs, Clock::time_point now)
    {
        Record(m_currentRealm, m_currentAccount, character, skill, delayMs, now);
    }

    // Explicit Realm/account overload: keeps cooldowns isolated per (realm, account, character, canonicalSkill).
    void Record(std::wstring_view realm, std::wstring_view account, std::wstring_view character, int skill, int delayMs, Clock::time_point now)
    {
        PruneExpired(now);
        if (character.empty() || delayMs <= 0)
            return;
        m_readyAt[{std::wstring(realm), std::wstring(account), std::wstring(character), CanonicalCooldownSkill(skill)}] =
            now + std::chrono::milliseconds(delayMs);
    }

    // Replaces all cooldowns for `(realm, account, character)` from an authoritative server snapshot (`C2 F5 62`).
    void ApplyServerSnapshot(std::wstring_view realm, std::wstring_view account, std::wstring_view character,
                             const std::vector<ServerCooldownEntry>& entries, Clock::time_point now)
    {
        PruneExpired(now);
        if (character.empty())
            return;

        for (auto it = m_readyAt.begin(); it != m_readyAt.end();)
        {
            if (std::get<0>(it->first) == realm && std::get<1>(it->first) == account && std::get<2>(it->first) == character)
                it = m_readyAt.erase(it);
            else
                ++it;
        }

        for (const auto& entry : entries)
        {
            if (entry.skill > 0 && entry.remainingMs > 0)
            {
                m_readyAt[{std::wstring(realm), std::wstring(account), std::wstring(character), CanonicalCooldownSkill(entry.skill)}] =
                    now + std::chrono::milliseconds(entry.remainingMs);
            }
        }
    }

    // The milliseconds the character's skill still cools down at `now` in the active (realm, account); 0 when ready.
    [[nodiscard]] int RemainingMs(std::wstring_view character, int skill, Clock::time_point now) const
    {
        return RemainingMs(m_currentRealm, m_currentAccount, character, skill, now);
    }

    [[nodiscard]] int RemainingMs(std::wstring_view realm, std::wstring_view account, std::wstring_view character, int skill, Clock::time_point now) const
    {
        const auto it = m_readyAt.find({std::wstring(realm), std::wstring(account), std::wstring(character), CanonicalCooldownSkill(skill)});
        if (it == m_readyAt.end() || it->second <= now)
            return 0;
        const auto left = std::chrono::ceil<std::chrono::milliseconds>(it->second - now).count();
        return static_cast<int>(std::min<long long>(left, 0x7fffffff));
    }

    void PruneExpired(Clock::time_point now)
    {
        for (auto it = m_readyAt.begin(); it != m_readyAt.end();)
        {
            if (it->second <= now)
                it = m_readyAt.erase(it);
            else
                ++it;
        }
    }

    void Clear() { m_readyAt.clear(); }

    [[nodiscard]] bool Empty() const { return m_readyAt.empty(); }

private:
    std::wstring m_currentRealm;
    std::wstring m_currentAccount;
    std::map<std::tuple<std::wstring, std::wstring, std::wstring, int>, Clock::time_point> m_readyAt;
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

template <class Skills, class Delays>
void RestoreSlotCooldowns(const SkillCooldownMemory& memory, std::wstring_view realm, std::wstring_view account,
                          std::wstring_view character, const Skills& skills, Delays& delays, int slotCount,
                          SkillCooldownMemory::Clock::time_point now)
{
    for (int slot = 0; slot < slotCount; ++slot)
        delays[slot] = memory.RemainingMs(realm, account, character, static_cast<int>(skills[slot]), now);
}
} // namespace GameLogic::Skills
