#include <doctest/doctest.h>

#include <filesystem>
#include <fstream>
#include <sstream>
#include <string>

namespace
{
std::string ReadFile(const std::filesystem::path& path)
{
    std::ifstream in(path, std::ios::binary);
    REQUIRE(in.good());
    std::ostringstream oss;
    oss << in.rdbuf();
    return oss.str();
}
} // namespace

TEST_CASE("VI layout wrap guard ensures contract scroll spacing and NPC dialogue wrapping")
{
    const std::filesystem::path rmlRoot = std::filesystem::path(HNMO_TEST_RMLUI_DIR);

    const std::string hnmoCss = ReadFile(rmlRoot / "themes" / "legacy" / "hnmo_window.rcss");
    CHECK(hnmoCss.find("margin-bottom: 6dp;") != std::string::npos);
    CHECK(hnmoCss.find("min-width: 0; white-space: normal;") != std::string::npos);

    for (const char* theme : {"legacy", "classic", "modern"})
    {
        const std::string npcCss = ReadFile(rmlRoot / "themes" / theme / "npc_dialogue.rcss");
        CHECK(npcCss.find("white-space: normal;") != std::string::npos);
    }
}
