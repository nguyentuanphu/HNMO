// The Season 9 character screen is drawn from the game's own pictures: none of its windows falls back to the
// flat, code-drawn look of the theme the Season 9 theme builds on (themes/s9/theme.ini's Base).
#include "stdafx.h"
#include <doctest.h>

#include "RmlLayoutFixture.h"
#include "Character/CharSelMainWin.h"
#include "UI/RmlBridge/ThemeInheritance.h"
#include "UI/Scaling/UITransform.h"

#include <algorithm>
#include <array>
#include <cctype>
#include <filesystem>
#include <regex>
#include <set>
#include <sstream>
#include <string>
#include <vector>

namespace
{
constexpr int ScreenWidth = 1280;
constexpr int ScreenHeight = 720;

// The windows the character screen shows: its bar, the create dialog, the name plates, the message box (delete a
// character), the server's message and the Esc menu.
constexpr std::array CharacterScreenDocuments = {"char_sel_main", "char_make",  "char_info_balloon",
                                                 "msg_win",       "server_msg", "sys_menu"};

const std::filesystem::path& RmlRoot()
{
    static const std::filesystem::path root = MU_RMLUI_DIR;
    return root;
}

std::string Lower(std::string text)
{
    std::transform(text.begin(), text.end(), text.begin(), [](unsigned char c) { return (char)std::tolower(c); });
    return text;
}

// Season 9's own files, lowercase and relative to its Data: those kept apart and those equal to Season 6.3's.
const std::set<std::string>& SeasonNineFiles()
{
    static const std::set<std::string> files = []
    {
        const std::filesystem::path bin = RmlRoot().parent_path().parent_path().parent_path();
        std::set<std::string> found;
        std::istringstream same(UI::Tests::ReadFile(bin / "Data_S9.same-as-Data.txt"));
        for (std::string line; std::getline(same, line);)
            if (!line.empty() && line.front() != '#')
                found.insert(Lower(line));
        for (const auto& entry : std::filesystem::recursive_directory_iterator(bin / "Data_S9"))
            if (entry.is_regular_file())
                found.insert(Lower(entry.path().lexically_relative(bin / "Data_S9").generic_string()));
        return found;
    }();
    return files;
}

// What the game itself fills flat on this screen, without a picture in its data: the dimmed scene behind a window,
// the backings of the create dialog's stats and description, and the blocked account's strip and message.
bool IsFlatInTheGame(const Rml::Element& element)
{
    return element.GetId() == "backdrop" || element.IsClassSet("stat-bg") || element.IsClassSet("desc-bg") ||
           element.IsClassSet("info-bar") || element.IsClassSet("line");
}

std::string PropertyText(Rml::Element& element, const char* name)
{
    const Rml::Property* property = element.GetProperty(name);
    return property == nullptr ? std::string() : property->ToString();
}

void CheckNothingSelfDrawn(Rml::Element& element)
{
    if (!element.IsVisible(true))
        return;
    CAPTURE(element.GetAddress());
    CHECK(PropertyText(element, "decorator").find("gradient") == std::string::npos);
    const std::string shadow = PropertyText(element, "box-shadow");
    CHECK_MESSAGE((shadow.empty() || shadow == "none"), shadow);
    const auto& style = element.GetComputedValues();
    CHECK(style.border_top_width() + style.border_right_width() + style.border_bottom_width() +
              style.border_left_width() ==
          doctest::Approx(0.f));
    if (!IsFlatInTheGame(element))
        CHECK(static_cast<int>(style.background_color().alpha) == 0);
    for (int child = 0; child < element.GetNumChildren(); ++child)
        CheckNothingSelfDrawn(*element.GetChild(child));
}

bool HasPicture(Rml::Element& element)
{
    const std::string decorator = PropertyText(element, "decorator");
    return decorator.find("image(") != std::string::npos || decorator.find("tiled-horizontal(") != std::string::npos;
}

void CheckPictures(Rml::ElementDocument& document, const std::vector<const char*>& selectors)
{
    for (const char* selector : selectors)
    {
        CAPTURE(std::string(selector));
        Rml::ElementList elements;
        document.QuerySelectorAll(elements, selector);
        CHECK_FALSE(elements.empty());
        for (Rml::Element* element : elements)
        {
            CHECK(element->IsVisible(true));
            CHECK(HasPicture(*element));
        }
    }
}

Rml::ElementDocument* LoadSeasonNine(UI::Tests::RmlLayoutFixture& fixture, const std::string& name)
{
    return fixture.LoadMarkup(UI::Tests::AssetMarkup("s9", name));
}
} // namespace

TEST_CASE("the Season 9 character screen draws no frame, gradient or fill of its own [ui][styling][data]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({ScreenWidth, ScreenHeight}, 100);
    for (const char* name : CharacterScreenDocuments)
    {
        CAPTURE(std::string(name));
        Rml::ElementDocument* document = LoadSeasonNine(fixture, name);
        // The message box with its field and both buttons, as when a character is deleted.
        if (Rml::Element* panel = document->GetElementById("panel"); panel && std::string(name) == "msg_win")
            panel->SetClass("mode-input", true);
        fixture.Refresh();
        CheckNothingSelfDrawn(*document);
        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("the Season 9 character screen's parts each show their picture [ui][styling][data]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({ScreenWidth, ScreenHeight}, 100);
    const std::vector<std::pair<const char*, std::vector<const char*>>> parts = {
        {"char_sel_main", {"#btn_create", "#btn_menu", "#btn_connect", "#btn_delete", ".deco"}},
        {"char_make", {".job-btn", "#input_frame", "#input_label", "#btn_ok", "#btn_cancel"}},
        {"char_info_balloon", {".balloon-bg"}},
        {"msg_win", {"#panel", "#input_frame", "#btn_ok", "#btn_cancel"}},
        {"server_msg", {"#centre", "#top", "#bottom", "#left", "#right"}},
        {"sys_menu",
         {".panel-cap-top", ".panel-middle", ".panel-cap-bottom", "#btn_exit_game", "#btn_select_server",
          "#btn_option", "#btn_close"}},
    };
    for (const auto& [name, selectors] : parts)
    {
        CAPTURE(std::string(name));
        Rml::ElementDocument* document = LoadSeasonNine(fixture, name);
        if (std::string(name) == "msg_win")
            document->GetElementById("panel")->SetClass("mode-input", true);
        fixture.Refresh();
        CheckPictures(*document, selectors);
        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("every picture of the Season 9 character screen comes from the Season 9 client's data [ui][styling][data]")
{
    const UI::RmlBridge::ThemeInheritance theme(RmlRoot() / "themes" / "s9");
    const std::regex source(R"rcss(src:\s*"\.\./\.\./\.\./([^"]+)\.(tga|jpg)")rcss");
    for (const char* name : CharacterScreenDocuments)
    {
        CAPTURE(std::string(name));
        const auto sheet = theme.ResolveFile(std::string(name) + ".rcss");
        REQUIRE(sheet.has_value());
        const std::string text = UI::Tests::ReadFile(*sheet);
        int pictures = 0;
        for (auto it = std::sregex_iterator(text.begin(), text.end(), source); it != std::sregex_iterator(); ++it)
        {
            ++pictures;
            const std::string file =
                "interface/" + Lower((*it)[1].str()) + ((*it)[2].str() == "tga" ? ".ozt" : ".ozj");
            CAPTURE(file);
            CHECK(SeasonNineFiles().count(file) == 1);
        }
        CHECK(pictures > 0);
    }
}

TEST_CASE("the Season 9 character bar's buttons stand where their clicks are taken [ui][styling][data]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({ScreenWidth, ScreenHeight}, 100);
    Rml::ElementDocument* document = LoadSeasonNine(fixture, "char_sel_main");
    const auto layout = UI::CharacterSelection::CalculateFixedAnchorLayout(
        ScreenWidth, ScreenHeight, UI::Scaling::CompanionRatio(ScreenWidth, ScreenHeight));
    const std::pair<const char*, int> buttons[] = {
        {"btn_create", CSMW_BTN_CREATE}, {"btn_menu", CSMW_BTN_MENU},
        {"btn_connect", CSMW_BTN_CONNECT}, {"btn_delete", CSMW_BTN_DELETE}};
    for (const auto& [id, index] : buttons)
    {
        CAPTURE(std::string(id));
        Rml::Element* button = document->GetElementById(id);
        REQUIRE(button != nullptr);
        const Rml::Vector2f at = button->GetAbsoluteOffset(Rml::BoxArea::Border);
        const auto& rect = layout.buttons[index];
        CHECK(std::abs(at.x - static_cast<float>(rect.x)) <= 1.f);
        CHECK(std::abs(at.y - static_cast<float>(rect.y)) <= 1.f);
        CHECK(std::abs(button->GetClientWidth() - static_cast<float>(rect.width)) <= 1.f);
    }
}
