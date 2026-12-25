#pragma once

#include <doctest.h>

#include <cstdint>
#include <fstream>
#include <iterator>
#include <string>
#include <vector>

namespace UI::Tests
{
// An answer the server's own writer made (server-answers/<name>.json, kept by the server's tests: DesktopAnswerFiles.cs).
inline std::string Answer(const std::string& name)
{
    std::ifstream file(std::string(MU_SERVER_ANSWERS_DIR) + "/" + name + ".json", std::ios::binary);
    REQUIRE(file.good());
    return {std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>()};
}

// C2, length, F5, sub code, then the JSON.
inline std::vector<std::uint8_t> AnswerPacket(std::uint8_t subCode, const std::string& json)
{
    const std::size_t total = 5 + json.size();
    std::vector<std::uint8_t> packet{0xC2, static_cast<std::uint8_t>(total >> 8), static_cast<std::uint8_t>(total),
                                     0xF5, subCode};
    packet.insert(packet.end(), json.begin(), json.end());
    return packet;
}
} // namespace UI::Tests
