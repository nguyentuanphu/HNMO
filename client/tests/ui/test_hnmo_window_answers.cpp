// The HNMO windows against the answers the server's own writers make (server-answers/*.json): a window which reads
// another name than the server writes would stay empty.

#include "App/stdafx.h"

#include <doctest.h>

#include "Data/GameConfig/GameConfig.h"
#include "ServerAnswer.h"
#include "UI/Hnmo/HnmoGroup3Windows.h"
#include "UI/Hnmo/HnmoWindowCommon.h"

namespace
{
using UI::Tests::Answer;
using UI::Tests::AnswerPacket;

struct Language
{
    std::wstring before = GameConfig::GetInstance().GetLanguageSelection();
    explicit Language(const wchar_t* language) { GameConfig::GetInstance().SetLanguageSelection(language); }
    ~Language() { GameConfig::GetInstance().SetLanguageSelection(before); }
};

template <typename Window>
bool Show(Window& window, std::uint8_t subCode, const std::string& name)
{
    const auto packet = AnswerPacket(subCode, Answer(name));
    return window.HandlePacket(packet.data(), packet.size());
}
} // namespace

TEST_CASE("numbers and times of the HNMO windows [ui][hnmo]")
{
    using namespace mu::ui::hnmo;
    Language english(L"Eng");
    CHECK(Grouped(0) == "0");
    CHECK(Grouped(999) == "999");
    CHECK(Grouped(1234567) == "1,234,567");
    CHECK(Grouped(-1234) == "-1,234");
    CHECK(TimeLeft(-5) == "0m");
    CHECK(TimeLeft(1) == "1m");
    CHECK(TimeLeft(185 * 60000) == "3h 5m");
    CHECK(TimeLeft(51LL * 3600000) == "2d 3h");
    CHECK(LocalTimeOf(0).empty());
    CHECK(LocalTimeOf(1794821700000).size() == 16);
}

TEST_CASE("the timetable shows the server's events, the open one first [ui][hnmo]")
{
    auto& window = mu::ui::hnmo::CHnmoTimetableWindow::Instance();
    const auto& model = window.ModelForTesting();
    {
        Language english(L"Eng");
        REQUIRE(Show(window, 0x33, "timetable"));
        CHECK_FALSE(model.loading);
        CHECK_FALSE(model.isEmpty);
        REQUIRE(model.rows.size() == 3);
        CHECK(model.rows[0].name == "Golden Invasion");
        CHECK(model.rows[0].active);
        CHECK(model.rows[0].status == "Open, 15m left");
        CHECK(model.rows[0].maps == "Map: Lorencia");
        CHECK(model.rows[0].drops == "Drops: Boxes of Kundun");
        CHECK(model.rows[1].name == "Blood Castle");
        CHECK_FALSE(model.rows[1].active);
        CHECK(model.rows[1].status == "In 25m");
        CHECK(model.rows[1].time.find("Next: ") == 0);
    }
    Language vietnamese(L"Vietnamese");
    REQUIRE(Show(window, 0x33, "timetable"));
    CHECK(model.rows[0].name == "Quai Vang");

    REQUIRE(Show(window, 0x33, "timetable-off"));
    CHECK(model.isEmpty);
    CHECK(model.emptyLabel.find("t\xE1\xBA\xAFt") != std::string::npos); // switched off
}
