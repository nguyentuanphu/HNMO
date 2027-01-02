// The Season 9 windows that stand on a frame of the game's own: nothing inside one is drawn by a style sheet. Buttons,
// rows, bars, check boxes, input fields and scroll bars are the S9 interface's pictures.
// The frames and pictures are imported from Data_S9, as a Season 9 Realm's client does.
#include "stdafx.h"
#include <doctest.h>

#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/S9FrameLayout.h"
#include "GameLogic/SeasonNine/S9InterfaceImporter.h"
#include "RmlLayoutFixture.h"
#include "UI/RmlBridge/RmlElementBox.h"
#include "UI/RmlBridge/RmlPanelGeometry.h"
#include "UI/RmlBridge/RmlPointer.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/RmlBridge/S9ThemeLayout.h"
#include "UI/RmlBridge/ThemeInheritance.h"
#include "UI/Scaling/UITransform.h"

#include <algorithm>
#include <cmath>
#include <filesystem>
#include <fstream>
#include <map>
#include <memory>
#include <regex>
#include <set>
#include <sstream>
#include <string>
#include <vector>

namespace
{
namespace Bridge = UI::RmlBridge;
using GameLogic::SeasonNine::RealmKey;
using GameLogic::SeasonNine::RealmSessionCache;

struct S9Window
{
    const char* document;
    // Its own parts: each is drawn from a picture and lies inside the frame.
    std::vector<const char*> parts;
};

const std::vector<S9Window>& Windows()
{
    static const std::vector<S9Window> windows = {
        {"command_window", {".cmd-btn", "#btn_exit"}},
        {"party_info", {".party-row .gbox-content-fill", ".party-hp-fill", ".party-flag", ".party-kick-btn", "#btn_exit"}},
        {"move_command", {"#close_bar"}},
        {"quick_command", {}},
        {"my_quest_info", {"#btn_exit", ".tab-btn", ".quest-contents", ".quest-btn-open", ".quest-btn-giveup"}},
        {"npc_dialogue", {"#btn_exit", ".nd-btn-l", ".nd-btn-r"}},
        {"quest_progress", {"#btn_exit", ".qp-btn-l", ".qp-btn-r", ".qp-reward-list", "#btn_complete"}},
        {"guild_make", {"#frame_corner_close", "#btn_make", "#btn_back", "#btn_next", ".gm-cell"}},
        {"guild_info", {"#btn_exit", ".gi-tab-hit", ".gi-btn"}},
        {"inventory_extension", {"#btn_exit", ".inv-shell-edge", ".inv-groove"}},
        {"blood_castle_enter", {"#btn_exit"}},
        {"empire_guardian_enter", {"#frame_corner_close", ".entry-btn"}},
        {"duel_watch", {"#frame_corner_close", ".watch-btn"}},
        {"gold_bowman", {"#frame_corner_close", ".entry-btn"}},
        {"gateman", {"#btn_exit", "#restriction", "#checkbox", "#check_mark", "#fee_back", ".fee-btn", "#btn_confirm", "#btn_enter"}},
        {"muun_window", {"#btn_exit", ".s9-row", ".s9-btn"}},
        {"pentagram_window", {"#btn_exit", ".pg-open-0", ".pg-open-4", ".pg-light", ".pg-tab", ".pg-line", ".pg-colorbar", ".pg-attack", ".pg-defense", ".pg-mix", ".s9-btn"}},
        {"gremory_case", {"#btn_exit", ".s9-row", ".s9-btn"}},
        {"event_inventory", {"#btn_exit", ".s9-btn"}},
        {"matching_window", {"#btn_exit", ".s9-list .s9-row", ".s9-btn", ".s9-input"}},
        {"store_search", {"#btn_exit", ".s9-btn"}},
        {"option_window", {".opt-close", ".opt-nav-item", ".opt-toggle", ".opt-slider", ".opt-slider-thumb",
                           ".option-dropdown-value", ".option-dropdown-list", ".opt-tuning-reset"}},
        {"mu_helper_config", {"#btn_exit", "#btn_helper_toggle", ".hnmo-preset", ".ap-h2", ".ap-switch", ".mh-slot",
                              ".hnmo-num", ".ap-btn", ".ap-step-btn", "#btn_save", "#btn_init"}},
        {"friend_shell", {"#btn_close", "#btn_minimize", "#tabs .btn", "#reject .check", ".headers", ".row .check",
                          ".row .read_state", ".actions .btn"}},
        {"storage_ext", {"#btn_exit", "#frame_corner_close"}},
        {"message_box_view", {"#buttons .box-btn"}},
        {"generic_menu_dialog", {".gmd-btn"}},
        {"window_menu", {}},
        {"mu_helper_bar", {"#btn_config", "#btn_start", "#btn_stop"}},
        {"mu_helper_detail", {"#btn_init", "#btn_save", "#btn_exit"}},
        {"cursed_temple_enter", {"#btn_enter", "#btn_close"}},
        {"cursed_temple_result", {"#btn_close"}},
        {"devil_square_enter", {"#btn_exit", ".entry-btn-art"}},
        {"doppelganger_enter", {"#frame_corner_close", ".entry-btn"}},
        {"doppelganger_frame", {}},
        {"blood_castle_time", {}},
        {"chaos_castle_time", {}},
        {"empire_guardian_timer", {}},
        {"duel_watch_frame", {"#exit"}},
        {"duel_watch_spectators", {}},
        {"gold_bowman_lena", {"#frame_corner_close", ".entry-btn"}},
        {"npc_quest", {"#btn_exit", "#btn_complete"}},
        {"quest_progress_etc", {"#btn_exit", "#btn_prev", "#btn_next"}},
        {"item_endurance", {}},
        {"tooltip", {"#tooltip_panel"}},
        {"party_list", {".card-back", ".card-health", ".card-leave"}},
        {"buff_strip", {}},
    };
    return windows;
}

// The imported pictures and the s9 theme, for one test case.
class SeasonNineTheme
{
public:
    SeasonNineTheme() : m_Theme(Bridge::GetActiveThemeName()), m_Folder(std::filesystem::current_path())
    {
        const std::filesystem::path bin =
            std::filesystem::path(MU_RMLUI_DIR).parent_path().parent_path().parent_path();
        m_Cache = std::filesystem::temp_directory_path() / "hnmo_s9_window_parts";
        GameLogic::SeasonNine::S9ImportOptions options;
        options.sourceRoot = bin / "Data_S9";
        options.cacheRoot = m_Cache;
        const auto imported = GameLogic::SeasonNine::ImportS9InterfaceAssets(options);
        REQUIRE_MESSAGE(imported.ok, imported.errorCode);
        std::filesystem::current_path(bin);
        RealmSessionCache::Instance().SwitchRealm(RealmKey::SeasonNine, 0);
        Bridge::SetValidatedS9BundleDir(imported.bundleDir, "");
        Bridge::SetActiveThemeName("s9", false);
        REQUIRE(Bridge::GetActiveThemeName() == "s9");
    }
    ~SeasonNineTheme()
    {
        Bridge::ResetS9BundleCache();
        RealmSessionCache::Instance().SwitchRealm(m_Realm, m_Port);
        Bridge::SetActiveThemeName(m_Theme, false);
        std::filesystem::current_path(m_Folder);
        std::error_code ignored;
        std::filesystem::remove_all(m_Cache, ignored);
    }
    SeasonNineTheme(const SeasonNineTheme&) = delete;
    SeasonNineTheme& operator=(const SeasonNineTheme&) = delete;

private:
    RealmKey m_Realm = RealmSessionCache::Instance().ActiveRealm();
    std::uint16_t m_Port = RealmSessionCache::Instance().ActiveConnectPort();
    std::string m_Theme;
    std::filesystem::path m_Folder;
    std::filesystem::path m_Cache;
};

// The document as ThemedDocumentLoader makes it, with one row in each list.
Rml::ElementDocument* LoadWindow(UI::Tests::RmlLayoutFixture& fixture, const std::string& name, bool withModel = false)
{
    std::string markup = Bridge::PrepareS9Markup(name + ".rml", UI::Tests::AssetMarkup("s9", name, withModel));
    const size_t head = markup.find("</head>");
    REQUIRE(head != std::string::npos);
    std::string links;
    for (const char* sheet : {"s9_frames.rcss", "s9_windows.rcss"})
    {
        const auto path = std::filesystem::path(MU_RMLUI_DIR) / "themes/s9" / sheet;
        CHECK_MESSAGE(std::filesystem::exists(path), sheet);
        if (std::filesystem::exists(path))
            links += "<link type=\"text/rcss\" href=\"" + path.generic_string() + "\"/>";
    }
    markup.insert(head, links);
    Rml::ElementDocument* document = fixture.LoadMarkup(markup);
    Bridge::ApplyS9Layout(document, name + ".rml");
    fixture.Refresh();
    return document;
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
    // "selection": RmlUi's own box behind marked text in an input field.
    if (!element.IsVisible() || element.GetTagName() == "selection")
        return;
    CAPTURE(element.GetAddress());
    CHECK(PropertyText(element, "decorator").find("gradient") == std::string::npos);
    const Rml::Property* shadow = element.GetProperty("box-shadow");
    CHECK((shadow == nullptr || shadow->ToString().empty() || shadow->ToString() == "none"));
    const auto& style = element.GetComputedValues();
    CHECK(style.border_top_width() + style.border_right_width() + style.border_bottom_width() +
              style.border_left_width() ==
          doctest::Approx(0.f));
    // An open list and an item's tooltip lie over other texts: without a ground of their own both texts mix.
    // The tooltip keeps the game's picture on top of its ground.
    const bool tooltip = element.IsClassSet("s9w-tooltip");
    CHECK((!tooltip || HasPicture(element)));
    if (!element.IsClassSet("option-dropdown-list") && !tooltip)
        CHECK(static_cast<int>(style.background_color().alpha) == 0);
    for (int child = 0; child < element.GetNumChildren(true); ++child)
        CheckNothingSelfDrawn(*element.GetChild(child));
}
} // namespace

TEST_CASE("a Season 9 window's own parts are the game's pictures, inside its frame [ui][styling][data][season]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const SeasonNineTheme theme;
    for (const S9Window& window : Windows())
    {
        CAPTURE(std::string(window.document));
        Rml::ElementDocument* document = LoadWindow(fixture, window.document);
        // The friends window is one of the shells whose frame is the document itself.
        Rml::Element* frame = document->IsClassSet("s9-frame") ? document : document->QuerySelector(".s9-frame");
        // Owner-approved exception: Auto Play (mu_helper_config.rml) uses our custom-drawn compact .ap-win frame.
        const bool isAutoPlay = (std::string(window.document) == "mu_helper_config" ||
                                 std::string(window.document) == "mu_helper_config.rml");
        if (frame == nullptr && isAutoPlay)
            frame = document->QuerySelector(".ap-win");
        REQUIRE(frame != nullptr);
        if (!isAutoPlay)
            CheckNothingSelfDrawn(*document);

        const Rml::Vector2f corner = frame->GetAbsoluteOffset(Rml::BoxArea::Border);
        const Rml::Vector2f size = frame->GetBox().GetSize(Rml::BoxArea::Border);
        for (const char* selector : window.parts)
        {
            CAPTURE(std::string(selector));
            Rml::ElementList parts;
            document->QuerySelectorAll(parts, selector);
            CHECK_FALSE(parts.empty());
            for (Rml::Element* part : parts)
            {
                // A button laid on the frame's shows the frame's own looks (except Auto Play's owner-approved custom UI).
                if (std::string(window.document) != "mu_helper_config" &&
                    std::string(window.document) != "mu_helper_config.rml")
                    CHECK((HasPicture(*part) || part->IsClassSet("s9-button")));
                if (!part->IsVisible(true))
                    continue;
                if (isAutoPlay)
                {
                    bool insideScrollableBody = false;
                    for (Rml::Element* anc = part->GetParentNode(); anc != nullptr; anc = anc->GetParentNode())
                    {
                        if (anc->GetId() == "mhc_body")
                        {
                            insideScrollableBody = true;
                            break;
                        }
                    }
                    if (insideScrollableBody)
                        continue;
                }
                const Rml::Vector2f at = part->GetAbsoluteOffset(Rml::BoxArea::Border) - corner;
                const Rml::Vector2f extent = part->GetBox().GetSize(Rml::BoxArea::Border);
                CHECK(at.x >= -0.5f);
                CHECK(at.x + extent.x <= size.x + 0.5f);
                // A list that scrolls clips what is above and below it.
                if (part->Closest(".scroll-pane") != nullptr)
                    continue;
                CHECK(at.y >= -0.5f);
                CHECK(at.y + extent.y <= size.y + 0.5f);
            }
        }
        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("MU Rummy's throw button stands where the match button does and is clicked when shown [ui][data][season][rummy]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const SeasonNineTheme theme;
    float textPx = 11.f;
    bool canMatch = true;
    bool canThrow = false;
    int matches = 0;
    int throws = 0;
    auto c = fixture.context->CreateDataModel("event_inventory");
    c.Bind("text_px", &textPx);
    c.Bind("can_match", &canMatch);
    c.Bind("can_throw", &canThrow);
    c.BindEventCallback("rummy_match", [&](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ++matches; });
    c.BindEventCallback("rummy_throw", [&](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) { ++throws; });
    Rml::DataModelHandle model = c.GetModelHandle();

    Rml::ElementDocument* document = LoadWindow(fixture, "event_inventory", true);
    fixture.Refresh();
    // The last row's two buttons.
    Rml::ElementList buttons;
    document->QuerySelectorAll(buttons, ".s9-btn");
    REQUIRE(buttons.size() >= 2);
    Rml::Element* match = buttons[buttons.size() - 2];
    Rml::Element* discard = buttons.back();
    CHECK(match->IsVisible(true));
    CHECK_FALSE(discard->IsVisible(true));
    const Rml::Vector2f place = match->GetAbsoluteOffset(Rml::BoxArea::Border);

    canMatch = false;
    canThrow = true;
    model.DirtyAllVariables();
    fixture.Refresh();
    fixture.Refresh();
    CHECK_FALSE(match->IsVisible(true));
    CHECK(discard->IsVisible(true));
    CHECK(discard->GetAbsoluteOffset(Rml::BoxArea::Border) == place);
    discard->Click();
    CHECK(throws == 1);
    CHECK(matches == 0);

    document->Close();
    fixture.Refresh();
    fixture.context->RemoveDataModel("event_inventory");
}

TEST_CASE("the windows Season 9 takes from the 6.3 interface have their pictures in the Season 9 data [ui][data][season]")
{
    const std::filesystem::path root = MU_RMLUI_DIR;
    const Bridge::ThemeInheritance season(root / "themes/s9");
    const auto looks = season.Section("Looks");
    static const std::set<std::string> kIntentionalLegacyLooks{
        "battle_soccer_score.rml",
        "castle_window.rml",
        "catapult.rml",
        "chat_command.rml",
        "chat_log.rml",
        "chat_room.rml",
        "credit_win.rml",
        "gate_switch.rml",
        "guard_window.rml",
        "hud_status.rml",
        "igs_buy_package.rml",
        "igs_buy_select.rml",
        "igs_send_gift.rml",
        "in_game_shop.rml",
        "kanturu_enter.rml",
        "kanturu_info.rml",
        "letter_read.rml",
        "letter_write.rml",
        "lucky_coin_exchange.rml",
        "lucky_coin_registration.rml",
        "lucky_item.rml",
        "master_level.rml",
        "match_status.rml",
        "mu_helper_skill_picker.rml",
        "reconnect_dialog.rml",
        "siege_warfare.rml",
        "system_log.rml",
        "united_market_place.rml",
    };
    for (const auto& expected : kIntentionalLegacyLooks)
    {
        CAPTURE(expected);
        CHECK(looks.contains(expected));
    }
    for (const auto& [name, look] : looks)
    {
        CAPTURE(name);
        CHECK(kIntentionalLegacyLooks.contains(name));
    }
    const std::regex source(R"rcss(src:\s*"([^"]+)\.(tga|jpg)")rcss");
    const std::regex link(R"rcss(href="([^"]+\.(?:rcss|rml))")rcss");
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    for (const auto& [name, look] : looks)
    {
        CAPTURE(name);
        CHECK_FALSE(season.GetSetting("S9Documents", name).has_value());
        const Bridge::ThemeInheritance theme(root / "themes" / look.value);
        REQUIRE(theme.IsValid());

        int pictures = 0;
        std::vector<std::string> files{name};
        for (size_t at = 0; at < files.size(); ++at)
        {
            CAPTURE(files[at]);
            const std::filesystem::path file = theme.ResolveFile(files[at]).value_or(root / files[at]);
            REQUIRE(std::filesystem::exists(file));
            const std::string text = UI::Tests::ReadFile(file);
            for (auto it = std::sregex_iterator(text.begin(), text.end(), link); it != std::sregex_iterator(); ++it)
                if (std::find(files.begin(), files.end(), (*it)[1].str()) == files.end())
                    files.push_back((*it)[1].str());
            for (auto it = std::sregex_iterator(text.begin(), text.end(), source); it != std::sregex_iterator(); ++it)
            {
                // Relative to a sheet in RmlUi/themes/<theme>/, as "../../../newui_x"; the data's own folder is Data.
                const std::string path = std::filesystem::path("data/interface/rmlui/themes/x/" + (*it)[1].str())
                                             .lexically_normal()
                                             .generic_string();
                const std::string picture =
                    UI::Tests::Lower(path.substr(path.find('/') + 1)) + ((*it)[2].str() == "tga" ? ".ozt" : ".ozj");
                CAPTURE(picture);
                CHECK(UI::Tests::SeasonNineFiles().count(picture) == 1);
                ++pictures;
            }
        }
        CHECK(pictures > 0);

        Rml::ElementDocument* document = fixture.Load(look.value, name.substr(0, name.find('.')));
        Rml::ElementList elements;
        document->QuerySelectorAll(elements, "*");
        for (Rml::Element* element : elements)
        {
            CAPTURE(element->GetAddress());
            CHECK(PropertyText(*element, "decorator").find("gradient") == std::string::npos);
        }
        document->Close();
        fixture.Refresh();
    }
}

TEST_CASE("every element theme.ini lays on a Season 9 frame is in its document [ui][data][season]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const SeasonNineTheme theme;
    for (const S9Window& window : Windows())
    {
        CAPTURE(std::string(window.document));
        Rml::ElementDocument* document = LoadWindow(fixture, window.document);
        std::optional<std::set<std::string>> cssKept;
        for (const auto& [doc, keep] : Bridge::GetActiveThemeSection("S9CssOwned"))
        {
            if (doc != std::string(window.document) + ".rml")
                continue;
            cssKept.emplace();
            std::istringstream words(keep);
            for (std::string name; words >> name;)
                cssKept->insert(name);
            break;
        }
        for (const auto& [key, path] : Bridge::GetActiveThemeSection("S9Anchors " + std::string(window.document) + ".rml"))
        {
            if (cssKept && cssKept->count(key) == 0)
                continue;
            CAPTURE(key);
            CAPTURE(path);
            const bool selector = key.find_first_of(".# ") != std::string::npos;
            Rml::Element* element = selector ? document->QuerySelector(key) : document->GetElementById(key);
            CHECK(element != nullptr);
            if (element != nullptr)
                CHECK(element->IsClassSet("s9-anchored"));
        }
        document->Close();
        fixture.Refresh();
    }
}

// The web client reads the same frames with a reader of its own (client/web/src/ui/seasonNineFrame.ts) and compares it
// with the same table (client/web/tests/season-nine-places.test.mjs, which also writes it).
TEST_CASE("the desktop and the web put the Season 9 windows' elements in the same places [ui][data][season]")
{
    using GameLogic::SeasonNine::S9FrameLayout;
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const SeasonNineTheme theme;
    const auto bundle = Bridge::ActiveS9BundleDir();
    REQUIRE(bundle);

    const auto readFile = [](const std::filesystem::path& path) {
        std::ifstream file(path, std::ios::binary);
        REQUIRE_MESSAGE(file, path.generic_string());
        std::ostringstream text;
        text << file.rdbuf();
        return text.str();
    };
    std::map<std::string, S9FrameLayout> frames;
    std::map<std::string, size_t> anchors;
    std::istringstream table(readFile(MU_TEST_S9_PLACES));
    for (std::string line; std::getline(table, line);)
    {
        if (!line.empty() && line.back() == '\r')
            line.pop_back();
        if (line.empty() || line.front() == '#')
            continue;
        CAPTURE(line);
        std::vector<std::string> cells;
        std::istringstream row(line);
        for (std::string cell; std::getline(row, cell, '\t');)
            cells.push_back(cell);
        REQUIRE(cells.size() == 11);

        auto found = frames.find(cells[1]);
        if (found == frames.end())
        {
            auto parsed = S9FrameLayout::Parse(readFile(*bundle / "gfx" / (cells[1] + ".json")));
            REQUIRE(parsed);
            found = frames.emplace(cells[1], std::move(*parsed)).first;
        }
        const S9FrameLayout& frame = found->second;
        const std::string& spec = cells[4];
        const auto rect = frame.FindAnchor(cells[2], spec);
        REQUIRE(rect);
        CHECK(rect->x == doctest::Approx(std::stod(cells[5])).epsilon(0.001).scale(100));
        CHECK(rect->y == doctest::Approx(std::stod(cells[6])).epsilon(0.001).scale(100));
        CHECK((rect->hasSize ? rect->width : 0.f) == doctest::Approx(std::stod(cells[7])).epsilon(0.001).scale(100));
        CHECK((rect->hasSize ? rect->height : 0.f) == doctest::Approx(std::stod(cells[8])).epsilon(0.001).scale(100));
        if (!spec.empty())
        {
            ++anchors[cells[0]];
            const auto text = frame.TextStyle(S9FrameLayout::AnchorPath(cells[2], spec.substr(0, spec.find('+'))));
            CHECK(text.has_value() == (cells[9] != "-"));
            if (text && cells[9] != "-")
            {
                CHECK(text->fontHeight == doctest::Approx(std::stod(cells[9])).epsilon(0.001).scale(100));
                CHECK(text->align == std::stoi(cells[10]));
            }
        }
    }

    // The table has every window of theme.ini, with each of its elements.
    for (const auto& [document, entry] : Bridge::GetActiveThemeSection("S9Documents"))
    {
        CAPTURE(document);
        size_t expected = 0;
        for (const auto& [key, value] : Bridge::GetActiveThemeSection("S9Anchors " + document))
            expected += value.empty() ? 0 : 1;
        CHECK(anchors[document.substr(0, document.rfind(".rml"))] == expected);
    }
}

TEST_CASE("an S9 window's texts leave the native size where theme.ini says so [ui][season]")
{
    CHECK(Bridge::StripAttributeEverywhere(
              R"(<div id="a" data-style-x="n + 'px'"><span data-style-x="m"/>data-style-x="text"</div>)", "data-style-x") ==
          R"(<div id="a" ><span />data-style-x="text"</div>)");
    CHECK(Bridge::StripAttributeEverywhere(R"(<p my-data-style-x="n"/>)", "data-style-x") ==
          R"(<p my-data-style-x="n"/>)");
}

TEST_CASE("Season 9 devil_square_enter, doppelganger_enter, gold_bowman_lena, and npc_quest keep S9 art and layout [ui][styling][data][season]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const SeasonNineTheme theme;

    const auto hasArtRect = [](Rml::ElementDocument& doc, const Rml::Vector2f& panelCorner, float expectedWidth,
                               float expectedHeight) {
        Rml::ElementList art;
        doc.QuerySelectorAll(art, ".s9-art");
        for (Rml::Element* piece : art)
        {
            const Rml::Vector2f size = piece->GetBox().GetSize(Rml::BoxArea::Border);
            if (std::abs(size.x - expectedWidth) < 1.f && std::abs(size.y - expectedHeight) < 1.f)
            {
                const Rml::Vector2f rel = piece->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner;
                if (rel.x >= -1.f && rel.y >= -1.f)
                    return true;
            }
        }
        return false;
    };

    const auto appendEntryTexts = [](Rml::ElementDocument& doc, size_t totalCount) {
        Rml::Element* container = doc.QuerySelector(".entry-texts");
        REQUIRE(container != nullptr);
        Rml::ElementList existing;
        doc.QuerySelectorAll(existing, ".entry-text");
        for (size_t i = existing.size(); i < totalCount; ++i)
        {
            Rml::ElementPtr row = doc.CreateElement("div");
            row->SetClass("entry-text", true);
            row->SetInnerRML(R"(<span class="sharp-text sharp-centre">Line</span>)");
            container->AppendChild(std::move(row));
        }
        Rml::ElementList populated;
        doc.QuerySelectorAll(populated, ".entry-text");
        REQUIRE(populated.size() == totalCount);
        return populated;
    };

    // 1. devil_square_enter description lines stay visible, tournament widgets stay hidden, and 7 bands fit @6.
    {
        Rml::ElementDocument* doc = LoadWindow(fixture, "devil_square_enter");
        Rml::Element* panel = doc->QuerySelector("#panel.s9-frame.s9w-devil_square_enter");
        REQUIRE(panel != nullptr);
        const Rml::Vector2f panelCorner = panel->GetAbsoluteOffset(Rml::BoxArea::Border);
        CHECK_FALSE(hasArtRect(*doc, panelCorner, 70.f, 30.f));
        CHECK_FALSE(hasArtRect(*doc, panelCorner, 281.f, 52.f));
        CHECK_FALSE(hasArtRect(*doc, panelCorner, 125.f, 35.f));

        Rml::Element* line = doc->QuerySelector("#entry_description .entry-line");
        REQUIRE(line != nullptr);
        line->SetInnerRML("Enter Devil Square");
        Rml::Element* descPane = doc->QuerySelector("#entry_description");
        Rml::Element* levelsPane = doc->QuerySelector("#entry_levels");
        REQUIRE(descPane != nullptr);
        REQUIRE(levelsPane != nullptr);
        for (int i = 1; i < 7; ++i)
        {
            Rml::ElementPtr btn = doc->CreateElement("div");
            btn->SetClass("entry-btn", true);
            btn->SetInnerRML(R"(<div class="entry-btn-art"></div><span class="entry-label">Devil Square</span>)");
            levelsPane->AppendChild(std::move(btn));
        }
        fixture.Refresh();
        CHECK(PropertyText(*line, "display") != "none");
        CHECK(line->IsVisible(true));
        CHECK(line->GetBox().GetSize().y > 0.f);
        const float descBottom =
            (descPane->GetAbsoluteOffset(Rml::BoxArea::Border).y - panelCorner.y) + descPane->GetBox().GetSize().y;
        const float levelsTop = levelsPane->GetAbsoluteOffset(Rml::BoxArea::Border).y - panelCorner.y;
        CHECK(descBottom <= levelsTop);
        Rml::ElementList levelButtons;
        doc->QuerySelectorAll(levelButtons, "#entry_levels .entry-btn");
        REQUIRE(levelButtons.size() == 7);
        Rml::Element* lastLevel = levelButtons.back();
        const float lastBottom =
            (lastLevel->GetAbsoluteOffset(Rml::BoxArea::Border).y - panelCorner.y) + lastLevel->GetBox().GetSize().y;
        CHECK(lastBottom <= 541.f);
        doc->Close();
        fixture.Refresh();
    }

    // 2. doppelganger_enter hides OrdealSquare tournament widgets, lays out 9 lines + 3D preview inside 327x639,
    //    hides legacy second Close button, and styles locked state.
    {
        Rml::ElementDocument* doc = LoadWindow(fixture, "doppelganger_enter");
        Rml::Element* panel = doc->QuerySelector("#panel.s9-frame.s9w-doppelganger_enter");
        REQUIRE(panel != nullptr);
        const Rml::Vector2f panelCorner = panel->GetAbsoluteOffset(Rml::BoxArea::Border);
        CHECK_FALSE(hasArtRect(*doc, panelCorner, 70.f, 30.f));
        CHECK_FALSE(hasArtRect(*doc, panelCorner, 281.f, 52.f));
        CHECK_FALSE(hasArtRect(*doc, panelCorner, 125.f, 35.f));

        const Rml::ElementList texts = appendEntryTexts(*doc, 9);
        Rml::Element* itemImg = doc->QuerySelector("#entry_item");
        Rml::Element* itemBox = doc->QuerySelector("#entry_item_box");
        REQUIRE(itemImg != nullptr);
        REQUIRE(itemBox != nullptr);
        Rml::Element* first = doc->QuerySelector(".entry-btn");
        REQUIRE(first != nullptr);
        CHECK(first->IsVisible(true));
        CHECK(PropertyText(*first, "decorator").find("btn_l01.png") != std::string::npos);

        first->SetClass("locked", true);
        fixture.Refresh();
        CHECK(PropertyText(*first, "decorator").find("btn_l04.png") != std::string::npos);

        Rml::ElementPtr second = doc->CreateElement("div");
        second->SetClass("entry-btn", true);
        first->GetParentNode()->AppendChild(std::move(second));
        fixture.Refresh();

        const Rml::Vector2f titleAt = texts[0]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner;
        CHECK(titleAt.x == doctest::Approx(63.f));
        CHECK(titleAt.y == doctest::Approx(43.f));
        CHECK(texts[0]->GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(200.f));
        for (size_t i = 1; i <= 5; ++i)
        {
            const Rml::Vector2f pos = texts[i]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner;
            CHECK(pos.x == doctest::Approx(35.f));
            CHECK(pos.y >= 102.f);
            CHECK(pos.y < 214.f);
            CHECK(texts[i]->GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(254.f));
        }
        const Rml::Vector2f itemImgSize = itemImg->GetBox().GetSize(Rml::BoxArea::Border);
        CHECK(itemImgSize.x == doctest::Approx(327.f));
        CHECK(itemImgSize.y == doctest::Approx(639.f));
        const Rml::Vector2f boxAt = itemBox->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner;
        CHECK(boxAt.x == doctest::Approx(143.f));
        CHECK(boxAt.y == doctest::Approx(214.f));
        CHECK((texts[6]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(282.f));
        CHECK((texts[7]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(410.f));
        CHECK((texts[8]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(432.f));

        Rml::ElementList buttons;
        doc->QuerySelectorAll(buttons, ".entry-btn");
        REQUIRE(buttons.size() == 2);
        CHECK(buttons[0]->IsVisible(true));
        CHECK((buttons[0]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(578.f));
        CHECK_FALSE(buttons[1]->IsVisible(true));
        CHECK(PropertyText(*buttons[1], "display") == "none");
        doc->Close();
        fixture.Refresh();
    }

    // 3. gold_bowman_lena hides baked btnCertify, lays out 10 texts + 2 Rena previews inside 327x639,
    //    and aligns normal and locked sprites cleanly without 125px vs 155px conflict.
    {
        Rml::ElementDocument* doc = LoadWindow(fixture, "gold_bowman_lena");
        Rml::Element* panel = doc->QuerySelector("#panel.s9-frame.s9w-gold_bowman_lena");
        REQUIRE(panel != nullptr);
        const Rml::Vector2f panelCorner = panel->GetAbsoluteOffset(Rml::BoxArea::Border);
        CHECK_FALSE(hasArtRect(*doc, panelCorner, 95.f, 35.f));

        const Rml::ElementList texts = appendEntryTexts(*doc, 10);
        Rml::Element* itemImg = doc->QuerySelector("#entry_item");
        Rml::Element* box1 = doc->QuerySelector("#entry_item_box_1");
        Rml::Element* box2 = doc->QuerySelector("#entry_item_box_2");
        REQUIRE(itemImg != nullptr);
        REQUIRE(box1 != nullptr);
        REQUIRE(box2 != nullptr);

        Rml::Element* first = doc->QuerySelector(".entry-btn");
        REQUIRE(first != nullptr);
        CHECK(PropertyText(*first, "decorator").find("btn_l01.png") != std::string::npos);
        CHECK(first->GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(155.f));
        first->SetClass("locked", true);
        fixture.Refresh();
        CHECK(PropertyText(*first, "decorator").find("btn_l04.png") != std::string::npos);
        CHECK(first->GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(155.f));

        const Rml::Vector2f titleAt = texts[0]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner;
        CHECK(titleAt.x == doctest::Approx(73.f));
        CHECK(titleAt.y == doctest::Approx(43.f));
        CHECK(texts[0]->GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(180.f));
        for (size_t i = 1; i <= 3; ++i)
        {
            const Rml::Vector2f pos = texts[i]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner;
            CHECK(pos.x == doctest::Approx(35.f));
            CHECK(pos.y >= 110.f);
            CHECK(pos.y <= 200.f);
            CHECK(texts[i]->GetBox().GetSize(Rml::BoxArea::Border).x == doctest::Approx(254.f));
        }
        const Rml::Vector2f itemImgSize = itemImg->GetBox().GetSize(Rml::BoxArea::Border);
        CHECK(itemImgSize.x == doctest::Approx(327.f));
        CHECK(itemImgSize.y == doctest::Approx(639.f));
        const Rml::Vector2f box1At = box1->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner;
        const Rml::Vector2f box2At = box2->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner;
        CHECK(box1At.x == doctest::Approx(108.f));
        CHECK(box1At.y == doctest::Approx(358.f));
        CHECK(box2At.x == doctest::Approx(108.f));
        CHECK(box2At.y == doctest::Approx(426.f));
        CHECK((texts[4]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(334.f));
        CHECK((texts[5]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(364.f));
        CHECK((texts[6]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(402.f));
        CHECK((texts[7]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(432.f));
        CHECK((texts[8]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(492.f));
        CHECK((texts[9]->GetAbsoluteOffset(Rml::BoxArea::Border) - panelCorner).y == doctest::Approx(512.f));
        doc->Close();
        fixture.Refresh();
    }

    // 4. npc_quest roots S9 frame on #content_root, hides modern #panel, shows S9 #btn_exit, and lays out 327x639 controls.
    {
        Rml::ElementDocument* doc = LoadWindow(fixture, "npc_quest");
        Rml::Element* frame = doc->QuerySelector("#content_root.s9-frame.s9w-npc_quest");
        REQUIRE(frame != nullptr);
        const Rml::Vector2f frameCorner = frame->GetAbsoluteOffset(Rml::BoxArea::Border);
        const Rml::Vector2f frameSize = frame->GetBox().GetSize(Rml::BoxArea::Border);
        CHECK(frameSize.x == doctest::Approx(327.f));
        CHECK(frameSize.y == doctest::Approx(639.f));

        Rml::Element* modernPanel = doc->QuerySelector("#panel");
        REQUIRE(modernPanel != nullptr);
        CHECK_FALSE(modernPanel->IsVisible(true));

        Rml::Element* exitBtn = doc->QuerySelector("#btn_exit");
        REQUIRE(exitBtn != nullptr);
        CHECK(exitBtn->IsVisible(true));
        CHECK(exitBtn->IsClassSet("s9-button"));
        CHECK(HasPicture(*exitBtn));
        CHECK(PropertyText(*exitBtn, "decorator").find("gradient") == std::string::npos);

        Rml::Element* completeBtn = doc->QuerySelector("#btn_complete");
        REQUIRE(completeBtn != nullptr);
        completeBtn->SetClass("hidden", false);
        fixture.Refresh();
        CHECK(completeBtn->IsVisible(true));
        CHECK(PropertyText(*completeBtn, "decorator").find("btn_l01.png") != std::string::npos);
        const Rml::Vector2f completeAt = completeBtn->GetAbsoluteOffset(Rml::BoxArea::Border) - frameCorner;
        CHECK(completeAt.x == doctest::Approx(116.f));
        CHECK(completeAt.y == doctest::Approx(578.f));
        completeBtn->SetClass("disabled", true);
        fixture.Refresh();
        CHECK(PropertyText(*completeBtn, "decorator").find("btn_l04.png") != std::string::npos);

        Rml::Element* cost = doc->QuerySelector(".nq-cost");
        REQUIRE(cost != nullptr);
        cost->SetClass("hidden", false);
        fixture.Refresh();
        CHECK(PropertyText(*cost, "decorator").find("textfield01.png") != std::string::npos);
        CHECK((cost->GetAbsoluteOffset(Rml::BoxArea::Border) - frameCorner).y >= 500.f);

        Rml::Element* dialogue = doc->QuerySelector("#nq_dialogue");
        REQUIRE(dialogue != nullptr);
        CHECK(dialogue->GetBox().GetSize(Rml::BoxArea::Border).x >= 260.f);

        Rml::Element* conditions = doc->QuerySelector("#conditions_anchor");
        REQUIRE(conditions != nullptr);
        conditions->SetClass("hidden", false);
        fixture.Refresh();
        const Rml::Vector2f condAt = conditions->GetAbsoluteOffset(Rml::BoxArea::Border) - frameCorner;
        CHECK(condAt.x == doctest::Approx(72.f));
        CHECK(condAt.y == doctest::Approx(325.f));

        doc->Close();
        fixture.Refresh();
    }
}

TEST_CASE("Season 9 docked windows register in S9Slots and size to their S9 frames across resolutions [ui][data][season]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const SeasonNineTheme theme;

    const auto toMap = [](const std::vector<std::pair<std::string, std::string>>& entries) {
        return std::map<std::string, std::string>(entries.begin(), entries.end());
    };
    const auto docs = toMap(Bridge::GetActiveThemeSection("S9Documents"));
    const auto slots = toMap(Bridge::GetActiveThemeSection("S9Slots"));
    const std::string windowSystem = UI::Tests::ReadFile(std::filesystem::path(MU_CLIENT_SOURCE_DIR) / "UI/Core/WindowSystem.cpp");
    const std::regex slotReg(R"cpp(slot\([^,]+,\s*"([^"]+)",\s*[^,]+,\s*"([^"]+)")cpp");

    std::map<std::string, std::string> expectedSlots;
    for (auto it = std::sregex_iterator(windowSystem.begin(), windowSystem.end(), slotReg); it != std::sregex_iterator(); ++it)
    {
        const std::string slotName = (*it)[1].str();
        const std::string docName = (*it)[2].str();
        if (docs.contains(docName))
            expectedSlots.emplace(slotName, docName);
    }
    REQUIRE(expectedSlots.size() >= 39);

    for (const auto& [slotName, docName] : expectedSlots)
    {
        CAPTURE(slotName);
        CAPTURE(docName);
        const auto found = slots.find(slotName);
        REQUIRE(found != slots.end());
        CHECK(found->second == docName);

        for (const auto& viewport : std::vector<std::pair<float, float>>{
                 {800.f, 600.f}, {1024.f, 768.f}, {1280.f, 720.f}, {1920.f, 1080.f}})
        {
            CAPTURE(viewport.first);
            CAPTURE(viewport.second);
            const auto box = Bridge::S9SlotBox(slotName, viewport.first, viewport.second);
            REQUIRE(box.has_value());
            CHECK(box->width > 0.f);
            CHECK(box->height > 0.f);
            CHECK(box->scale > 0.f);
        }
    }

    for (const char* largeDock : {
             "storage_extension",
             "mu_helper_detail",
             "cursed_temple_entry",
             "cursed_temple_result",
             "devil_square_entry",
             "doppelganger_entry",
             "gold_bowman_lena",
             "npc_quest",
             "quest_progress_etc",
         })
    {
        CAPTURE(largeDock);
        const auto box = Bridge::S9SlotBox(largeDock, 1024.f, 768.f);
        REQUIRE(box.has_value());
        CHECK(box->width >= 306.f);
    }
}

TEST_CASE("storage #btn_stacks label counter-scales and centers inside #btn_stacks across all four themes in EN and VI [ui][styling][season]")
{
    struct TestCell
    {
        std::string tint;
        std::string drop;
        std::string count;
    };
    struct StorageModel
    {
        float textPx = 14.f;
        std::string title = "Storage (Open)";
        bool titleLocked = false;
        std::string zenText = "0";
        std::string zenTier = "base";
        bool expandVisible = false;
        std::string expandTooltip;
        bool storageLocked = false;
        std::string insertTooltip;
        std::string takeTooltip;
        std::string lockTooltip;
        bool stacksVisible = true;
        std::string stacksLabel = "Stacks";
        std::string stacksTooltip;
        std::vector<TestCell> gridCells;
    };

    const auto bindModel = [](Rml::Context& context, StorageModel& model)
    {
        Rml::DataModelConstructor c = context.CreateDataModel("storage");
        REQUIRE(c);
        if (auto cellStruct = c.RegisterStruct<TestCell>())
        {
            cellStruct.RegisterMember("tint", &TestCell::tint);
            cellStruct.RegisterMember("drop", &TestCell::drop);
            cellStruct.RegisterMember("count", &TestCell::count);
        }
        c.RegisterArray<std::vector<TestCell>>();
        c.Bind("grid_cells", &model.gridCells);
        c.Bind("text_px", &model.textPx);
        c.Bind("title", &model.title);
        c.Bind("title_locked", &model.titleLocked);
        c.Bind("zen_text", &model.zenText);
        c.Bind("zen_tier", &model.zenTier);
        c.Bind("expand_visible", &model.expandVisible);
        c.Bind("expand_tooltip", &model.expandTooltip);
        c.Bind("storage_locked", &model.storageLocked);
        c.Bind("insert_tooltip", &model.insertTooltip);
        c.Bind("take_tooltip", &model.takeTooltip);
        c.Bind("lock_tooltip", &model.lockTooltip);
        c.Bind("stacks_visible", &model.stacksVisible);
        c.Bind("stacks_label", &model.stacksLabel);
        c.Bind("stacks_tooltip", &model.stacksTooltip);
        return c.GetModelHandle();
    };

    const auto verifyTheme = [&](const char* themeName, bool isS9)
    {
        for (const auto& [viewportW, viewportH, rootScale] :
             {std::tuple{1280, 720, 1.5f}, std::tuple{1920, 1080, 2.0f}})
        {
            UI::Tests::RmlLayoutFixture fixture;
            fixture.Configure({viewportW, viewportH}, 100);

            struct ThemeScope
            {
                std::filesystem::path prevCwd = std::filesystem::current_path();
                std::string prevTheme = Bridge::GetActiveThemeName();
                std::unique_ptr<SeasonNineTheme> s9;

                ThemeScope(const char* name, bool useS9)
                {
                    const auto bin =
                        std::filesystem::path(MU_RMLUI_DIR).parent_path().parent_path().parent_path();
                    std::filesystem::current_path(bin);
                    if (useS9)
                    {
                        s9 = std::make_unique<SeasonNineTheme>();
                    }
                    else
                    {
                        Bridge::SetActiveThemeName(name, false);
                    }
                }
                ~ThemeScope()
                {
                    s9.reset();
                    Bridge::SetActiveThemeName(prevTheme, false);
                    std::filesystem::current_path(prevCwd);
                }
            } themeScope(themeName, isS9);

            StorageModel model;
            model.textPx = UI::Scaling::NativeTextPixelSize(UI::Scaling::FontRole::Normal, viewportW, viewportH);
            Rml::DataModelHandle handle = bindModel(*fixture.context, model);

            Rml::ElementDocument* doc = isS9
                ? LoadWindow(fixture, "storage", true)
                : fixture.LoadMarkup(UI::Tests::AssetMarkup(themeName, "storage", true));
            REQUIRE(doc != nullptr);
            Bridge::SlotPlacement placement{40.f, 40.f, rootScale};
            placement.Apply(doc, "panel");
            fixture.Refresh();

            for (const char* text : {"Stacks", "Ch\xE1\xBB\x93ng"})
            {
                CAPTURE(std::string(themeName));
                CAPTURE(viewportW);
                CAPTURE(rootScale);
                CAPTURE(std::string(text));

                model.stacksLabel = text;
                handle.DirtyVariable("stacks_label");
                fixture.Refresh();

                Rml::Element* btn = doc->GetElementById("btn_stacks");
                REQUIRE(btn != nullptr);
                Rml::Element* label = nullptr;
                for (int i = 0; i < btn->GetNumChildren(); ++i)
                {
                    if (btn->GetChild(i)->IsClassSet("stor-stacks-label"))
                    {
                        label = btn->GetChild(i);
                        break;
                    }
                }
                REQUIRE(label != nullptr);
                CHECK(label->IsClassSet("sharp-text"));
                CHECK(label->IsClassSet("sharp-middle"));
                CHECK(label->IsClassSet("sharp-centre"));

                const float labelScale = Bridge::DrawnScale(*label);
                CHECK(labelScale == doctest::Approx(1.f).epsilon(0.02f));

                Rml::Vector2f btnPos, btnSize, labelPos, labelSize;
                REQUIRE(Bridge::DrawnBox(*btn, Rml::BoxArea::Border, btnPos, btnSize));
                REQUIRE(Bridge::DrawnBox(*label, Rml::BoxArea::Content, labelPos, labelSize));

                CHECK(labelPos.x + labelSize.x * 0.5f == doctest::Approx(btnPos.x + btnSize.x * 0.5f).epsilon(1.f));
                CHECK(labelPos.y + labelSize.y * 0.5f == doctest::Approx(btnPos.y + btnSize.y * 0.5f).epsilon(1.f));

                const float textWidthPx =
                    static_cast<float>(Rml::ElementUtilities::GetStringWidth(label, Rml::String(text))) * labelScale;
                const float fontHeightPx = label->GetComputedValues().font_size() * labelScale;
                CHECK(textWidthPx > 0.f);
                CHECK(textWidthPx <= btnSize.x);
                CHECK(fontHeightPx <= btnSize.y);
            }

            doc->Close();
            fixture.Refresh();
        }
    };

    for (const char* theme : {"legacy", "classic", "modern"})
    {
        verifyTheme(theme, false);
    }
    verifyTheme("s9", true);
}

TEST_CASE("Season 9 mu_helper_config exposes unified Ultimate AutoPlay controls and working actions [ui][muhelper][season]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const SeasonNineTheme theme;
    Rml::ElementDocument* document = LoadWindow(fixture, "mu_helper_config");
    REQUIRE(document != nullptr);

    auto tagWithClickActionHasHiddenClass = [](const std::string& rml, const std::string& action, bool& foundTag) -> bool
    {
        foundTag = false;
        const std::string needle = "data-event-click=\"" + action + "\"";
        const size_t pos = rml.find(needle);
        if (pos == std::string::npos)
            return false;
        const size_t openTag = rml.rfind('<', pos);
        const size_t closeTag = rml.find('>', pos);
        if (openTag == std::string::npos || closeTag == std::string::npos || openTag > pos)
            return false;
        foundTag = true;
        const std::string tag = rml.substr(openTag, closeTag - openTag + 1);
        const size_t clsAttr = tag.find("class=\"");
        if (clsAttr == std::string::npos)
            return false;
        const size_t clsStart = clsAttr + 7;
        const size_t clsEnd = tag.find('"', clsStart);
        if (clsEnd == std::string::npos)
            return false;
        const std::string classes = " " + tag.substr(clsStart, clsEnd - clsStart) + " ";
        return classes.find(" hidden ") != std::string::npos;
    };

    for (const char* visibleId : {
             "mhc_tier", "mhc_tabs", "mh_tab_0", "mh_tab_4", "uap-offlevel"})
    {
        CAPTURE(std::string(visibleId));
        Rml::Element* el = document->GetElementById(visibleId);
        REQUIRE(el != nullptr);
    }

    for (const char* restoredId : {
             "hnmo_mana_pct", "hnmo_mana_buy", "hnmo_sd_pct", "hnmo_retreat_hp",
             "hnmo_potions_buy", "hnmo_stop_minutes", "uap-go-town",
             "hnmo_patrol_idle", "uap-add-spot", "uap-clear-spots", "uap-reset-stats", "sec_hud_stats"})
    {
        CAPTURE(std::string(restoredId));
        CHECK(document->GetElementById(restoredId) != nullptr);
    }

    Rml::ElementList presets;
    document->QuerySelectorAll(presets, ".hnmo-preset");
    REQUIRE(presets.size() == 4);
    for (Rml::Element* preset : presets)
    {
        CHECK_FALSE(preset->IsClassSet("hidden"));
    }

    Rml::ElementList hiddenRows;
    document->QuerySelectorAll(
        hiddenRows,
        "#sec_hud_stats .hnmo-row.hidden, #sec_recovery .hnmo-row.hidden, "
        "#sec_patrol_social .hnmo-row.hidden");
    CHECK(hiddenRows.empty());

    for (const char* clsSelector : {".ap-hr", ".ap-sub"})
    {
        CAPTURE(std::string(clsSelector));
        Rml::ElementList els;
        document->QuerySelectorAll(els, clsSelector);
        REQUIRE_FALSE(els.empty());
    }
    for (const char* keptId : {"btn_helper_toggle", "btn_reset_off", "uap-autopick-skills", "cb_pick_all", "cb_auto_friend", "cb_auto_guild", "btn_save", "btn_init"})
    {
        CAPTURE(std::string(keptId));
        Rml::Element* el = document->GetElementById(keptId);
        REQUIRE(el != nullptr);
        CHECK(el->IsVisible(true));
    }
    Rml::ElementList showHudRows;
    document->QuerySelectorAll(showHudRows, "#sec_hud_stats .hnmo-row.clickable");
    CHECK(showHudRows.empty());

    const std::string boundMarkup = UI::Tests::AssetMarkup("s9", "mu_helper_config", true);
    for (const char* action : {
             "muhelper_hnmo_preset(0)",
             "muhelper_hnmo_preset(1)",
             "muhelper_hnmo_preset(2)",
             "muhelper_hnmo_preset(3)",
             "muhelper_hnmo_action('autopick_skills')",
             "muhelper_hnmo_action('start_offlevel')",
             "muhelper_hnmo_action('reset_all_off')"})
    {
        CAPTURE(std::string(action));
        bool foundTag = false;
        const bool isHidden = tagWithClickActionHasHiddenClass(boundMarkup, action, foundTag);
        REQUIRE(foundTag);
        CHECK_FALSE(isHidden);
    }

    document->Close();
    fixture.Refresh();
}

TEST_CASE("Gremory Case row switches to gremory_itembtn01 on hover in Season 9 [ui][styling][data][season]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1024, 768}, 100);
    const SeasonNineTheme theme;

    const auto docs = Bridge::GetActiveThemeSection("S9Documents");
    REQUIRE(std::any_of(docs.begin(), docs.end(), [](const auto& entry) { return entry.first == "gremory_case.rml"; }));

    const auto bundle = Bridge::ActiveS9BundleDir();
    REQUIRE(bundle);
    const auto idleTex = GameLogic::SeasonNine::ResolveS9BundleTexture(*bundle, "gremory_itembtn00.png");
    const auto hoverTex = GameLogic::SeasonNine::ResolveS9BundleTexture(*bundle, "gremory_itembtn01.png");
    REQUIRE(idleTex);
    REQUIRE(hoverTex);
    CHECK(std::filesystem::exists(*idleTex));
    CHECK(std::filesystem::exists(*hoverTex));

    Rml::ElementDocument* document = LoadWindow(fixture, "gremory_case");
    REQUIRE(document != nullptr);
    Rml::Element* row = document->QuerySelector(".s9-list .s9-row");
    REQUIRE(row != nullptr);

    const std::string idle = PropertyText(*row, "decorator");
    CHECK(idle.find("s9tex://gremory_itembtn00.png") != std::string::npos);
    CHECK(idle.find("s9tex://gremory_itembtn01.png") == std::string::npos);

    row->SetPseudoClass("hover", true);
    fixture.Refresh();
    const std::string hovered = PropertyText(*row, "decorator");
    CHECK(hovered.find("s9tex://gremory_itembtn01.png") != std::string::npos);

    row->SetPseudoClass("hover", false);
    fixture.Refresh();
    CHECK(PropertyText(*row, "decorator") == idle);

    document->Close();
    fixture.Refresh();
}

TEST_CASE("Season 9 my_inventory holds pointer within its placed panel and action buttons [ui][styling][data][season]")
{
    UI::Tests::RmlLayoutFixture fixture;
    fixture.Configure({1280, 720}, 100);
    const SeasonNineTheme theme;

    Rml::ElementDocument* document = LoadWindow(fixture, "my_inventory");
    REQUIRE(document != nullptr);
    UI::RmlBridge::SlotPlacement placement;
    placement.Set(983.f, 20.f, 0.908f);
    placement.Apply(document, "panel");
    fixture.Refresh();

    Rml::Element* panel = document->GetElementById("panel");
    Rml::Element* grid = document->GetElementById("item_grid");
    Rml::Element* repairBtn = document->GetElementById("btn_repair");
    REQUIRE(panel != nullptr);
    REQUIRE(grid != nullptr);
    REQUIRE(repairBtn != nullptr);

    Rml::Vector2f gridOffset, gridSize;
    REQUIRE(Bridge::DrawnBox(*grid, Rml::BoxArea::Border, gridOffset, gridSize));
    const Rml::Vector2f gridCenter = gridOffset + gridSize * 0.5f;
    CHECK(Bridge::IsPointWithin(panel, gridCenter));

    Rml::Vector2f btnOffset, btnSize;
    REQUIRE(Bridge::DrawnBox(*repairBtn, Rml::BoxArea::Border, btnOffset, btnSize));
    const Rml::Vector2f btnCenter = btnOffset + btnSize * 0.5f;
    CHECK(Bridge::IsPointWithin(panel, btnCenter));

    fixture.context->ProcessMouseMove(static_cast<int>(btnCenter.x), static_cast<int>(btnCenter.y), 0);
    CHECK(Bridge::IsPointerOver(repairBtn));
    CHECK_FALSE(fixture.context->ProcessMouseButtonDown(0, 0));

    document->Close();
    fixture.Refresh();
}
