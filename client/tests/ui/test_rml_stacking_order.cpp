#include <doctest.h>

#include "UI/RmlBridge/RmlStackingOrder.h"

#include <filesystem>
#include <fstream>
#include <iterator>
#include <regex>
#include <set>
#include <string>

using UI::RmlBridge::DocumentScene;
using UI::RmlBridge::SceneForDocument;
using UI::RmlBridge::StackingDepthForDocument;
using UI::RmlBridge::StackingDepthOutsideMainScene;

namespace
{
float Depth(const char* documentName)
{
    const auto depth = StackingDepthForDocument(documentName);
    REQUIRE_MESSAGE(depth.has_value(), documentName);
    return *depth;
}

// Every "Data/Interface/RmlUi/<name>.rml" the client sources name.
std::set<std::string> DocumentsNamedInSources()
{
    const std::regex documentPath(R"(Data/Interface/RmlUi/([a-z_]+\.rml))");
    std::set<std::string> names;
    for (const auto& entry : std::filesystem::recursive_directory_iterator(MU_CLIENT_SOURCE_DIR))
    {
        const auto extension = entry.path().extension();
        if (!entry.is_regular_file() || (extension != ".cpp" && extension != ".h"))
            continue;
        std::ifstream file(entry.path());
        const std::string text((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
        for (std::sregex_iterator it(text.begin(), text.end(), documentPath), end; it != end; ++it)
            names.insert((*it)[1].str());
    }
    return names;
}
} // namespace

TEST_CASE("every document the client loads has a stacking depth [ui][stacking]")
{
    const std::set<std::string> names = DocumentsNamedInSources();
    CHECK(names.size() > 100);
    for (const std::string& name : names)
        CHECK_MESSAGE(StackingDepthForDocument(name).has_value(), name);
}

TEST_CASE("every document the client loads has a scene [ui][stacking]")
{
    for (const std::string& name : DocumentsNamedInSources())
        CHECK_MESSAGE(SceneForDocument(name).has_value(), name);
}

TEST_CASE("only the main scene's windows are suspended outside it [ui][stacking]")
{
    // CNewUIManager's windows, the HUD, the world labels and their tooltip and message boxes.
    for (const char* name : {"my_inventory.rml", "move_command.rml", "friend_shell.rml",
                             "chat_room.rml", "letter_read.rml", "letter_write.rml",
                             "blood_castle_enter.rml", "duel_window.rml", "siege_warfare.rml", "main_frame.rml",
                             "world_labels.rml", "map_name.rml", "tooltip.rml", "message_box_view.rml",
                             "generic_confirm_dialog.rml"})
        CHECK_MESSAGE(SceneForDocument(name) == DocumentScene::Main, name);
    // Shown and hidden by their own scene's code: the scene windows, the notices, the loading
    // screens and the reconnect dialog.
    for (const char* name : {"login_scene.rml", "login.rml", "server_select.rml", "char_sel_main.rml",
                             "char_make.rml", "char_info_balloon.rml", "msg_win.rml", "sys_menu.rml",
                             "notices.rml", "loading.rml", "title_scene.rml", "reconnect_dialog.rml"})
        CHECK_MESSAGE(SceneForDocument(name) == DocumentScene::Any, name);
}

TEST_CASE("the options window stands over the windows of the scene it opens in [ui][stacking]")
{
    CHECK(SceneForDocument("option_window.rml") == DocumentScene::Every);
    // In the world: over the HUD, under the tooltips and message boxes.
    CHECK(Depth("option_window.rml") > Depth("main_frame.rml"));
    CHECK(Depth("option_window.rml") < Depth("tooltip.rml"));
    // At login and character selection: over the scene windows and their menu, under their prompt.
    const std::optional<float> outside = StackingDepthOutsideMainScene("option_window.rml");
    REQUIRE(outside.has_value());
    CHECK(*outside > Depth("login.rml"));
    CHECK(*outside > Depth("sys_menu.rml"));
    CHECK(*outside < Depth("remember_password_prompt.rml"));
    CHECK_FALSE(StackingDepthOutsideMainScene("login.rml").has_value());
}

// They open in the middle of the screen, where the chat's lines reach; the original's windows stand at its right edge.
TEST_CASE("the chat's lines are not drawn over an HNMO window [ui][stacking]")
{
    int windows = 0;
    for (const auto& entry : std::filesystem::directory_iterator(MU_RMLUI_DIR))
    {
        if (entry.path().extension() != ".rml")
            continue;
        std::ifstream file(entry.path());
        const std::string text((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
        if (text.find("template=\"hnmo_window\"") == std::string::npos)
            continue;
        const std::string name = entry.path().filename().string();
        ++windows;
        CHECK_MESSAGE(Depth(name.c_str()) > Depth("chat_log.rml"), name);
        CHECK_MESSAGE(Depth(name.c_str()) > Depth("chat_input.rml"), name);
        CHECK_MESSAGE(Depth(name.c_str()) < Depth("main_frame.rml"), name);
        CHECK_MESSAGE(Depth(name.c_str()) < Depth("message_box_view.rml"), name);
    }
    CHECK(windows > 20);
}

TEST_CASE("documents stack as the original's windows did [ui][stacking]")
{
    // Background HUD and status strips sit underneath the logs, while open windows (friends,
    // right-docked panels, character sheet, pet, quest journal) draw cleanly over both logs.
    for (const char* hud : {"world_labels.rml", "buff_strip.rml", "main_frame_top.rml", "slide_notice.rml", "kanturu_info.rml"})
    {
        CHECK_MESSAGE(Depth("system_log.rml") > Depth(hud), hud);
        CHECK_MESSAGE(Depth("chat_log.rml") > Depth(hud), hud);
    }
    for (const char* name : {"friend_shell.rml", "chat_room.rml", "letter_read.rml", "letter_write.rml"})
    {
        CHECK_MESSAGE(Depth(name) > Depth("chat_log.rml"), name);
        CHECK_MESSAGE(Depth(name) > Depth("system_log.rml"), name);
        CHECK_MESSAGE(Depth(name) > Depth("character_info.rml"), name);
        CHECK_MESSAGE(Depth(name) > Depth("my_inventory.rml"), name);
    }
    for (const char* window : {"castle_window.rml", "guard_window.rml", "gate_switch.rml",
                               "united_market_place.rml", "catapult.rml", "character_info.rml",
                               "pet_info.rml", "my_quest_info.rml"})
    {
        CHECK_MESSAGE(Depth(window) > Depth("chat_log.rml"), window);
        CHECK_MESSAGE(Depth(window) > Depth("system_log.rml"), window);
    }
    // TODO 33: help, move list and full map over the location bar.
    CHECK(Depth("help_window.rml") > Depth("mu_helper_bar.rml"));
    CHECK(Depth("move_command.rml") > Depth("mu_helper_bar.rml"));
    CHECK(Depth("mini_map.rml") > Depth("mu_helper_bar.rml"));
    // The window menu over the help; the bottom HUD over the full map.
    CHECK(Depth("window_menu.rml") > Depth("help_window.rml"));
    CHECK(Depth("main_frame.rml") > Depth("mini_map.rml"));
    // The modern top-right button row under every window, over the names.
    CHECK(Depth("main_frame_top.rml") > Depth("world_labels.rml"));
    CHECK(Depth("main_frame_top.rml") < Depth("duel_window.rml"));
    // Names under the duel board, the duel board under the panels (TODO 45, 48).
    CHECK(Depth("world_labels.rml") < Depth("duel_window.rml"));
    CHECK(Depth("duel_window.rml") < Depth("my_inventory.rml"));
    CHECK(Depth("world_labels.rml") < Depth("my_inventory.rml"));
    // TODO 44: the message box over the tooltip; the tooltip over every window.
    CHECK(Depth("message_box_view.rml") > Depth("tooltip.rml"));
    CHECK(Depth("tooltip.rml") > Depth("chat_command.rml"));
    // Notices sit above background logs and slide notices, and strictly under every open window,
    // HUD, options, tooltip, message boxes, loading screen, and scene windows.
    CHECK(Depth("notices.rml") > Depth("slide_notice.rml"));
    CHECK(Depth("notices.rml") > Depth("system_log.rml"));
    CHECK(Depth("notices.rml") > Depth("chat_log.rml"));
    CHECK(Depth("notices.rml") < Depth("quick_command.rml"));
    CHECK(Depth("notices.rml") < Depth("mu_helper_config.rml"));
    CHECK(Depth("notices.rml") < Depth("my_inventory.rml"));
    CHECK(Depth("notices.rml") < Depth("main_frame.rml"));
    CHECK(Depth("notices.rml") < Depth("chat_command.rml"));
    CHECK(Depth("notices.rml") < Depth("option_window.rml"));
    CHECK(Depth("notices.rml") < Depth("tooltip.rml"));
    CHECK(Depth("notices.rml") < Depth("message_box_view.rml"));
    CHECK(Depth("notices.rml") < Depth("generic_confirm_dialog.rml"));
    CHECK(Depth("loading.rml") > Depth("notices.rml"));
    CHECK(Depth("sys_menu.rml") > Depth("notices.rml"));
    CHECK(Depth("reconnect_dialog.rml") > Depth("loading.rml"));
    // The master skill tree's band shares its depth.
    CHECK(Depth("master_level_band.rml") == Depth("master_level.rml"));
}

TEST_CASE("scene messages cover scene windows and remain below blocking overlays [ui][stacking]")
{
    for (const char* window : {"login.rml", "char_make.rml", "char_sel_main.rml", "sys_menu.rml"})
        CHECK(Depth("msg_win.rml") > Depth(window));
    CHECK(Depth("msg_win.rml") < Depth("loading.rml"));
    CHECK(Depth("msg_win.rml") < Depth("reconnect_dialog.rml"));
}
