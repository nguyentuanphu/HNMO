#pragma once

// The values of the character window as the server fights with them (C1 F5 79). The window calculated them on its own
// before, and missed set options, sockets, effects and master skills. It still does with a server which doesn't answer.
#include <algorithm>
#include <cstddef>
#include <cstdint>

namespace GameLogic::Character
{
struct CharacterValues
{
    int minimumPhysicalDamage = 0;
    int maximumPhysicalDamage = 0;
    int minimumWizardryDamage = 0;
    int maximumWizardryDamage = 0;
    int minimumCurseDamage = 0;
    int maximumCurseDamage = 0;
    int attackRate = 0;
    int attackRatePvp = 0;
    int defense = 0;
    int defenseRate = 0;
    int defenseRatePvp = 0;
    std::int64_t monsterKills = -1;
};

class ServerCharacterValues
{
public:
    /// Forgets the values: the window was closed, or another character plays.
    void Reset() { m_received = false; }

    /// Reads the server's answer. False when it isn't one, the values stay as they were then.
    bool HandlePacket(const std::uint8_t* data, std::size_t size)
    {
        if (data == nullptr || size < PacketSize || data[0] != 0xC1 || data[2] != 0xF5 || data[3] != 0x79)
            return false;

        int* const values[] = {
            &m_values.minimumPhysicalDamage,
            &m_values.maximumPhysicalDamage,
            &m_values.minimumWizardryDamage,
            &m_values.maximumWizardryDamage,
            &m_values.minimumCurseDamage,
            &m_values.maximumCurseDamage,
            &m_values.attackRate,
            &m_values.attackRatePvp,
            &m_values.defense,
            &m_values.defenseRate,
            &m_values.defenseRatePvp,
        };
        static_assert(sizeof(values) / sizeof(values[0]) == ValueCount);
        for (std::size_t i = 0; i < ValueCount; ++i)
            *values[i] = ReadValue(data + HeaderSize + i * 4);
        m_values.monsterKills = size >= PacketSize + 8 ? ReadInt64(data + PacketSize) : -1;
        m_received = true;
        return true;
    }

    /// The values, or nullptr as long as the server sent none.
    const CharacterValues* Current() const { return m_received ? &m_values : nullptr; }

private:
    static constexpr std::size_t HeaderSize = 4;
    static constexpr std::size_t ValueCount = 11;
    static constexpr std::size_t PacketSize = HeaderSize + ValueCount * 4;

    static int ReadValue(const std::uint8_t* at)
    {
        const std::uint32_t value = at[0] | (at[1] << 8) | (at[2] << 16) | (static_cast<std::uint32_t>(at[3]) << 24);
        return static_cast<int>(std::min<std::uint32_t>(value, 2'000'000'000u));
    }

    static std::int64_t ReadInt64(const std::uint8_t* at)
    {
        std::uint64_t value = 0;
        for (int i = 0; i < 8; ++i)
            value |= static_cast<std::uint64_t>(at[i]) << (i * 8);
        return static_cast<std::int64_t>(value);
    }

    CharacterValues m_values;
    bool m_received = false;
};

/// The rate without the tenth of a complete armor set, which the window shows apart. The server's value holds both.
constexpr int RateWithoutSetBonus(int rate)
{
    return static_cast<int>((static_cast<long long>(rate) * 10 + 5) / 11);
}

/// The Imp raises the finished hit on the server; the window shows it in the damage, like the original.
constexpr int WithImp(int damage, bool hasImp)
{
    return hasImp ? damage + static_cast<int>(static_cast<long long>(damage) * 3 / 10) : damage;
}

inline ServerCharacterValues& ServerValues()
{
    static ServerCharacterValues values;
    return values;
}
}
