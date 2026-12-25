// A player who plays in Vietnamese reads in Vietnamese why the game can't start.

#include "doctest.h"

#include "App/StartupErrorText.h"

#include <fstream>
#include <iterator>

TEST_CASE("a failed start is explained in the player's language")
{
    const std::string detail = "Data files failed verification (missing signature).";
    for (const auto text : {&App::DataCheckFailedText, &App::ClientFolderFailedText})
    {
        CHECK(text("en", detail) == detail);
        const std::string vietnamese = text("vi", detail);
        CHECK(vietnamese.find("Sửa lỗi tệp game") != std::string::npos);
        CHECK(vietnamese.find(detail) != std::string::npos);
    }
}

TEST_CASE("the start shows no message box with an English text alone")
{
    std::ifstream file(MU_WINMAIN_SOURCE, std::ios::binary);
    const std::string source((std::istreambuf_iterator<char>(file)), {});
    REQUIRE_FALSE(source.empty());
    int boxes = 0;
    for (std::size_t at = 0; (at = source.find("SDL_ShowSimpleMessageBox(", at)) != std::string::npos; ++at)
    {
        ++boxes;
        CHECK(source.substr(at, source.find(';', at) - at).find("StartupLocale()") != std::string::npos);
    }
    CHECK(boxes > 0);
}
