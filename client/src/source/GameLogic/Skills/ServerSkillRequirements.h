#pragma once

// What the skills ask of the character, as the server checks it (C2 F5 7A). The client's own skill file also asks for a
// level which the server doesn't know, and doesn't follow what a host changes; it counts as long as no server told more.
#include <cstddef>
#include <cstdint>
#include <unordered_map>

namespace GameLogic::Skills
{
struct SkillRequirement
{
    int level = 0;
    int strength = 0;
    int agility = 0;
    int energy = 0;
    int leadership = 0;
};

class ServerSkillRequirements
{
public:
    /// Forgets the values: another character enters the world, maybe on a server which sends none.
    void Reset() { m_skills.clear(); }

    /// Reads the server's message. False when it isn't one, the values stay as they were then.
    bool HandlePacket(const std::uint8_t* data, std::size_t size)
    {
        if (data == nullptr || size < HeaderSize || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x7A)
            return false;

        m_skills.clear();
        for (std::size_t at = HeaderSize; at + EntrySize <= size; at += EntrySize)
        {
            const std::uint8_t* entry = data + at;
            m_skills[ReadShort(entry)] = {ReadShort(entry + 2), ReadInt(entry + 4), ReadInt(entry + 8), ReadInt(entry + 12),
                                          ReadInt(entry + 16)};
        }
        return true;
    }

    /// What the skill asks, or nullptr when the server told nothing about it.
    const SkillRequirement* Find(int skill) const
    {
        const auto found = m_skills.find(skill);
        return found == m_skills.end() ? nullptr : &found->second;
    }

private:
    static constexpr std::size_t HeaderSize = 5;
    static constexpr std::size_t EntrySize = 20;

    static int ReadShort(const std::uint8_t* at) { return at[0] | (at[1] << 8); }
    static int ReadInt(const std::uint8_t* at)
    {
        return static_cast<int>(at[0] | (at[1] << 8) | (at[2] << 16) | (static_cast<std::uint32_t>(at[3]) << 24));
    }

    std::unordered_map<int, SkillRequirement> m_skills;
};

inline ServerSkillRequirements& ServerRequirements()
{
    static ServerSkillRequirements requirements;
    return requirements;
}
}
