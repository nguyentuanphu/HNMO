// HNMO's own windows (jewel bank, market, VIP, news, ...) and the Ultimate Auto Play bar are drawn from the game's own
// pictures in every theme. They all share one frame, the template hnmo_window.rml: RmlUi has no @import rule, and the
// windows that shared their look through one were shown without any frame.
#include "stdafx.h"
#include <doctest.h>

#include "RmlLayoutFixture.h"
#include "UI/RmlBridge/ThemeInheritance.h"

#include <array>
#include <filesystem>
#include <regex>
#include <set>
#include <string>

namespace
{
constexpr std::array Themes = {"legacy", "classic", "modern", "s9"};
constexpr std::array Windows = {
    "arena_window",       "bug_report_window", "escrow_window",        "gift_box_window",    "guide_window",
    "jewel_bank_window",  "leftovers_window",  "lucky_number_window",  "market_window",      "marriage_window",
    "mount_chain_window", "news_window",       "party_options_window", "season_plan_window", "settings_window",
    "timetable_window",   "vip_window",        "hnmo_missions",        "hnmo_gift_codes",    "hnmo_community",
    "hnmo_guild_levels",  "hnmo_onboarding",   "hnmo_top_races",       "hnmo_world_bosses", "ranking_window",
    "add_stats_window",   "topup_milestones_window", "equipment_inspect_window"};
constexpr const char* AutoplayBar = "ultimate_autoplay_window";

const std::filesystem::path& RmlRoot()
{
    static const std::filesystem::path root = MU_RMLUI_DIR;
    return root;
}

std::string PropertyText(Rml::Element& element, const char* name)
{
    const Rml::Property* property = element.GetProperty(name);
    return property == nullptr ? std::string() : property->ToString();
}

bool HasPicture(Rml::Element& element)
{
    const std::string decorator = PropertyText(element, "decorator");
    return decorator.find("image(") != std::string::npos || decorator.find("tiled-") != std::string::npos ||
           decorator.find("ninepatch(") != std::string::npos;
}

void CheckNothingSelfDrawn(Rml::Element& element)
{
    CAPTURE(element.GetAddress());
    CHECK(PropertyText(element, "decorator").find("gradient") == std::string::npos);
    const auto& style = element.GetComputedValues();
    CHECK(style.border_top_width() + style.border_right_width() + style.border_bottom_width() +
              style.border_left_width() ==
          doctest::Approx(0.f));
    CHECK(static_cast<int>(style.background_color().alpha) == 0);
    for (int child = 0; child < element.GetNumChildren(); ++child)
        CheckNothingSelfDrawn(*element.GetChild(child));
}

void CheckPictures(Rml::ElementDocument& document, const char* selector, bool required = true)
{
    CAPTURE(std::string(selector));
    Rml::ElementList elements;
    document.QuerySelectorAll(elements, selector);
    if (required)
        CHECK_FALSE(elements.empty());
    for (Rml::Element* element : elements)
        CHECK(HasPicture(*element));
}

// A window and the values of its model which are false: a window which asks before a payment never shows all of its
// parts at once.
struct WindowState
{
    const char* name;
    std::set<std::string> off;
};

std::vector<WindowState> WindowStates()
{
    std::vector<WindowState> states;
    for (const char* name : Windows)
        if (std::string(name) != "escrow_window" && std::string(name) != "market_window")
            states.push_back({name, {}});
    const auto add = [&states](const char* name, std::set<std::string> off) {
        off.insert({"loading", "is_off"});
        states.push_back({name, std::move(off)});
    };
    add("escrow_window", {"confirming", "is_create", "is_history"});
    add("escrow_window", {"confirming", "is_open_tab", "is_history"});
    add("escrow_window", {"confirming", "is_open_tab", "is_create"});
    add("market_window", {"confirming", "is_sell", "is_mine"});
    add("market_window", {"confirming", "is_browse", "is_mine"});
    add("market_window", {"confirming", "is_browse", "is_sell"});
    return states;
}

// The parts whose condition ("a && b == false") doesn't hold are taken out; the others keep their texts' names.
Rml::ElementDocument* LoadState(UI::Tests::RmlLayoutFixture& fixture, const char* theme, const WindowState& state)
{
    if (state.off.empty())
        return fixture.Load(theme, state.name);
    Rml::ElementDocument* document = fixture.LoadMarkup(UI::Tests::AssetMarkup(theme, state.name, true));
    Rml::ElementList parts;
    document->QuerySelectorAll(parts, "div");
    static const std::regex term(R"(([\w.]+)( == false)?)");
    for (Rml::Element* part : parts)
    {
        const std::string condition = part->GetAttribute<Rml::String>("data-if", "");
        for (auto it = std::sregex_iterator(condition.begin(), condition.end(), term); it != std::sregex_iterator(); ++it)
            if ((state.off.count((*it)[1].str()) != 0) != (*it)[2].matched && condition.find("!=") == std::string::npos)
                part->SetProperty("display", "none");
    }
    fixture.Refresh();
    return document;
}

// Its list, made longer than its box: the scrollbar's parts are the game's.
void CheckScrollbar(Rml::ElementDocument& document, UI::Tests::RmlLayoutFixture& fixture)
{
    Rml::ElementList lists;
    document.QuerySelectorAll(lists, ".hnmo-scroll");
    REQUIRE_FALSE(lists.empty());
    Rml::Element* list = lists.front();
    // A window with tabs has a list per tab, and its model shows one of them.
    for (size_t other = 1; other < lists.size(); ++other)
        lists[other]->SetProperty("display", "none");
    auto filler = document.CreateElement("div");
    filler->SetProperty("display", "block");
    filler->SetProperty("height", "3000px");
    list->AppendChild(std::move(filler));
    fixture.Refresh();
    int parts = 0;
    for (int child = 0; child < list->GetNumChildren(true); ++child)
    {
        Rml::Element* bar = list->GetChild(child);
        if (bar->GetTagName() != "scrollbarvertical")
            continue;
        CHECK(bar->IsVisible());
        for (int part = 0; part < bar->GetNumChildren(true); ++part)
        {
            CAPTURE(bar->GetChild(part)->GetTagName());
            CHECK(HasPicture(*bar->GetChild(part)));
            ++parts;
        }
    }
    CHECK(parts == 4);
}

// By hand: a long comment is too deep for the regular expressions of the Windows compiler.
std::string WithoutComments(std::string text)
{
    for (size_t start = text.find("/*"); start != std::string::npos; start = text.find("/*", start))
    {
        const size_t end = text.find("*/", start + 2);
        text.replace(start, end == std::string::npos ? std::string::npos : end + 2 - start, " ");
    }
    return text;
}

std::string Body(const std::filesystem::path& path)
{
    const std::string text = UI::Tests::ReadFile(path);
    const size_t start = text.find("<body");
    REQUIRE(start != std::string::npos);
    return text.substr(start);
}
} // namespace

TEST_CASE("no interface sheet uses an at-rule RmlUi rejects [ui][styling][data]")
{
    // StyleSheetParser.cpp's own list; anything else is reported, and the rules after it are lost with it.
    const std::set<std::string> known = {"keyframes", "decorator", "spritesheet", "media", "font-face"};
    const std::regex atRule(R"((?:^|[\s};])@([\w-]+))");
    int sheets = 0;
    for (const auto& entry : std::filesystem::recursive_directory_iterator(RmlRoot()))
    {
        if (entry.path().extension() != ".rcss")
            continue;
        ++sheets;
        CAPTURE(entry.path().lexically_relative(RmlRoot()).generic_string());
        const std::string text = WithoutComments(UI::Tests::ReadFile(entry.path()));
        for (auto it = std::sregex_iterator(text.begin(), text.end(), atRule); it != std::sregex_iterator(); ++it)
            CHECK_MESSAGE(known.count((*it)[1].str()) == 1, (*it)[1].str());
    }
    CHECK(sheets > 100);
}

TEST_CASE("every HNMO window has the game's frame, buttons, close button and scrollbar in every theme "
          "[ui][styling][data]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    for (const char* theme : Themes)
        for (const char* name : Windows)
        {
            CAPTURE(std::string(theme));
            CAPTURE(std::string(name));
            Rml::ElementDocument* document = fixture.Load(theme, name);
            CheckNothingSelfDrawn(*document);
            // The template's body is the window's panel, so it is the document itself.
            Rml::Element* panel = document->GetElementById("panel");
            REQUIRE(panel != nullptr);
            CHECK(HasPicture(*panel));
            for (const char* part : {".hnmo-title-banner", ".hnmo-close", ".hnmo-btn"})
                CheckPictures(*document, part);
            for (const char* part : {"input", ".hnmo-check"})
                CheckPictures(*document, part, false);
            CheckScrollbar(*document, fixture);
            document->Close();
            fixture.Refresh();
        }
}

TEST_CASE("an HNMO window with a long list stays on the screen, its parts inside its frame [ui][styling][data]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const Rml::Vector2i screen : {Rml::Vector2i(640, 360), Rml::Vector2i(1024, 768), Rml::Vector2i(1920, 1080)})
        for (const char* theme : Themes)
            for (const WindowState& state : WindowStates())
            {
                CAPTURE(screen.x);
                CAPTURE(std::string(theme));
                CAPTURE(std::string(state.name));
                CAPTURE(state.off.count("is_create") + 2 * state.off.count("is_sell"));
                fixture.Configure(screen, 100);
                Rml::ElementDocument* document = LoadState(fixture, theme, state);
                CheckScrollbar(*document, fixture);
                Rml::Element* panel = document->GetElementById("panel");
                REQUIRE(panel != nullptr);
                const Rml::Vector2f at = panel->GetAbsoluteOffset(Rml::BoxArea::Border);
                const Rml::Vector2f size = panel->GetBox().GetSize(Rml::BoxArea::Border);
                CHECK(at.x >= 0.f);
                CHECK(at.x + size.x <= static_cast<float>(screen.x));
                CHECK(at.y + size.y <= static_cast<float>(screen.y));
                Rml::ElementList buttons;
                document->QuerySelectorAll(buttons, ".hnmo-footer .hnmo-btn, .hnmo-close");
                for (Rml::Element* button : buttons)
                {
                    const Rml::Vector2f corner = button->GetAbsoluteOffset(Rml::BoxArea::Border);
                    const Rml::Vector2f box = button->GetBox().GetSize(Rml::BoxArea::Border);
                    CHECK(corner.x >= at.x);
                    CHECK(corner.y >= at.y);
                    CHECK(corner.x + box.x <= at.x + size.x);
                    CHECK(corner.y + box.y <= at.y + size.y);
                }
                document->Close();
                fixture.Refresh();
            }
}

TEST_CASE("the progress bars, tabs and calendar days of the HNMO windows are the game's pictures [ui][styling][data]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    for (const char* theme : Themes)
        for (const auto& [name, parts] : {std::pair{"hnmo_missions", ".mi-bar, .mi-fill, .mi-tab, .mi-day"},
                                          std::pair{"hnmo_guild_levels", ".gl-bar, .gl-fill"},
                                          std::pair{"hnmo_onboarding", ".ob-bar, .ob-fill"}})
        {
            CAPTURE(std::string(theme));
            CAPTURE(std::string(name));
            Rml::ElementDocument* document = fixture.Load(theme, name);
            CheckPictures(*document, parts);
            document->Close();
            fixture.Refresh();
        }
}

TEST_CASE("the new-player guide keeps its place at the right edge, the guild levels their width [ui][styling]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const float dp = fixture.context->GetDensityIndependentPixelRatio();
    for (const char* theme : Themes)
    {
        CAPTURE(std::string(theme));
        Rml::Element* guide = fixture.Load(theme, "hnmo_onboarding")->GetElementById("panel");
        CHECK(guide->GetAbsoluteOffset(Rml::BoxArea::Border).x + guide->GetBox().GetSize(Rml::BoxArea::Border).x ==
              doctest::Approx(1024.f - 8.f * dp).epsilon(0.002));
        Rml::Element* levels = fixture.Load(theme, "hnmo_guild_levels")->GetElementById("panel");
        CHECK(levels->GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(260.f * dp).epsilon(0.005));
    }
}

TEST_CASE("the Ultimate Auto Play bar is drawn from the game's pictures in every theme [ui][styling][data]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    for (const char* theme : Themes)
    {
        CAPTURE(std::string(theme));
        Rml::ElementDocument* document = fixture.Load(theme, AutoplayBar);
        CheckNothingSelfDrawn(*document);
        CheckPictures(*document, "#hnmo-ultimate-hud");
        CheckPictures(*document, ".uap-btn");
        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("every picture of the HNMO windows is in the Season 6.3 and the Season 9 data [ui][styling][data]")
{
    const std::filesystem::path data = RmlRoot().parent_path().parent_path();
    std::set<std::string> seasonSix;
    for (const auto& entry : std::filesystem::directory_iterator(data / "Interface"))
        seasonSix.insert("interface/" + UI::Tests::Lower(entry.path().filename().string()));
    const std::regex source(R"rcss(src:\s*"\.\./\.\./\.\./([^"]+)\.(tga|jpg)")rcss");
    for (const char* sheet : {"hnmo_window.rcss", "ultimate_autoplay_window.rcss"})
    {
        CAPTURE(std::string(sheet));
        const std::string text = UI::Tests::ReadFile(RmlRoot() / "themes" / "legacy" / sheet);
        int pictures = 0;
        for (auto it = std::sregex_iterator(text.begin(), text.end(), source); it != std::sregex_iterator(); ++it)
        {
            ++pictures;
            const std::string file =
                "interface/" + UI::Tests::Lower((*it)[1].str()) + ((*it)[2].str() == "tga" ? ".ozt" : ".ozj");
            CAPTURE(file);
            CHECK(seasonSix.count(file) == 1);
            CHECK(UI::Tests::SeasonNineFiles().count(file) == 1);
        }
        CHECK(pictures > 0);
        // Every sprite a decorator names is one the sheet cuts out of those pictures.
        const std::regex decorator(R"(decorator:([^;]*);)");
        const std::regex sprite(R"((?:hnmo|uap)-[\w-]+)");
        for (auto it = std::sregex_iterator(text.begin(), text.end(), decorator); it != std::sregex_iterator(); ++it)
        {
            const std::string value = (*it)[1].str();
            for (auto name = std::sregex_iterator(value.begin(), value.end(), sprite); name != std::sregex_iterator();
                 ++name)
            {
                CAPTURE(name->str());
                CHECK(std::regex_search(text, std::regex(name->str() + R"(:\s+\d+px\s+\d+px\s+\d+px\s+\d+px;)")));
            }
        }
    }
}

TEST_CASE("every colour the shared HNMO sheets name is a token of the theme they stand in [ui][styling][data]")
{
    const std::regex token(R"(token\(([\w-]+)\))");
    const UI::RmlBridge::ThemeInheritance legacy(RmlRoot() / "themes" / "legacy");
    for (const char* sheet : {"hnmo_window.rcss", "ultimate_autoplay_window.rcss"})
    {
        const std::string text = UI::Tests::ReadFile(RmlRoot() / "themes" / "legacy" / sheet);
        for (auto it = std::sregex_iterator(text.begin(), text.end(), token); it != std::sregex_iterator(); ++it)
        {
            CAPTURE((*it)[1].str());
            CHECK(legacy.GetSetting("Tokens", (*it)[1].str()).has_value());
        }
    }
}

TEST_CASE("the modern theme's copies of the HNMO templates keep the legacy theme's markup [ui][styling][data]")
{
    const std::filesystem::path themes = RmlRoot() / "themes";
    for (const char* name : {"hnmo_window.rml", "autoplay_bar.rml"})
    {
        CAPTURE(std::string(name));
        CHECK(Body(themes / "modern" / name) == Body(themes / "legacy" / name));
    }
}
