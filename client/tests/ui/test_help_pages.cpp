#include "App/stdafx.h"

#include <doctest.h>

#include <algorithm>
#include <string>
#include <vector>

#include "I18N/All.h"
#include "Core/Utilities/StringUtils.h"
#include "UI/Dialogs/HelpPages.h"
#include "UI/Hnmo/HnmoShortcutWindows.h"

namespace
{
long CountHeadings(const std::vector<UI::Help::PageLine>& lines)
{
    return std::count_if(lines.begin(), lines.end(), [](const UI::Help::PageLine& line) { return line.heading; });
}
} // namespace

TEST_CASE("help key page: heading, F1-F4, engine hotkeys, then the shipped keys [ui][help]")
{
    const auto lines = UI::Help::BuildPage(UI::Help::KeyFunctionPage);

    // Spacer, heading, spacer, 4 + 5 + 15 key rows, the way to the next page, spacer.
    REQUIRE(lines.size() == 29);
    CHECK(lines.front().halfSpacer);
    CHECK(lines[2].halfSpacer);
    CHECK(lines.back().halfSpacer);
    CHECK(lines[1].heading);
    CHECK(lines[1].text == I18N::Game::KeyFunction);
    CHECK(CountHeadings(lines) == 1);

    CHECK(lines[3].text == I18N::Game::F1HelpOnOff);
    CHECK(lines[6].text == I18N::Game::F4AdjustChatWindowSize);
    CHECK(lines[7].text == I18N::Game::F8ToggleMonsterHPBar);
    CHECK(lines[12].text == I18N::Game::EnterChattingMode);
    CHECK(lines[26].text == I18N::Game::PrintScreenSaveScreenshots);
    CHECK(UI::Help::SplitKeyLine(lines[27].text).key == L"F1");
}

TEST_CASE("help window key page: every window this realm offers, with its key [ui][help]")
{
    const auto lines = UI::Help::BuildPage(UI::Help::WindowKeyPage);
    CHECK(lines[1].heading);
    CHECK(lines[1].text == UI::Help::PageTitle(UI::Help::WindowKeyPage));

    std::vector<std::wstring> keys;
    for (const auto& line : lines)
    {
        if (line.heading || line.halfSpacer)
            continue;
        const auto split = UI::Help::SplitKeyLine(line.text);
        CHECK_FALSE(split.description.empty());
        keys.push_back(split.key);
    }
    std::vector<std::wstring> expected{L"U"};
    for (const auto& shortcut : mu::ui::hnmo::kWindowShortcuts)
    {
        CAPTURE(shortcut.name);
        CHECK_FALSE(mu::ui::hnmo::ShortcutName(shortcut).empty());
        if (mu::ui::hnmo::ShortcutOffered(shortcut))
            expected.push_back(StringUtils::NarrowToWide(shortcut.key));
    }
    CHECK(keys == expected);
    CHECK(keys.size() > 10);
}

TEST_CASE("help chat page: heading and the sixteen chat rows [ui][help]")
{
    const auto lines = UI::Help::BuildPage(UI::Help::ChattingPage);

    REQUIRE(lines.size() == 20);
    CHECK(lines[1].heading);
    CHECK(lines[1].text == I18N::Game::ChattingInstructions);
    CHECK(CountHeadings(lines) == 1);
    CHECK(lines[3].text == I18N::Game::TabSwitchToTheIDWindow);
    CHECK(lines[18].text == I18N::Game::MoveCursorDownAdjustChatWindow);
    CHECK(lines.back().halfSpacer);
    CHECK(lines.back().text.empty());
}

TEST_CASE("help line: split at the first separator into key and description [ui][help]")
{
    const auto line = UI::Help::SplitKeyLine(L"F1 : Help On/Off");
    CHECK(line.key == L"F1");
    CHECK(line.description == L"Help On/Off");

    // Only the first separator splits.
    const auto two = UI::Help::SplitKeyLine(L"Ctrl+1~5 : Use skill : hotkey");
    CHECK(two.key == L"Ctrl+1~5");
    CHECK(two.description == L"Use skill : hotkey");

    // " - " and "->" split too; whichever comes first.
    const auto dash = UI::Help::SplitKeyLine(L"F10 - Lock / Unlock Camera Zoom");
    CHECK(dash.key == L"F10");
    CHECK(dash.description == L"Lock / Unlock Camera Zoom");
    const auto arrow = UI::Help::SplitKeyLine(L"Move cursor down-> Adjust chat window");
    CHECK(arrow.key == L"Move cursor down");
    CHECK(arrow.description == L"Adjust chat window");
    const auto first = UI::Help::SplitKeyLine(L"Alt - drop names: on/off");
    CHECK(first.key == L"Alt");
    CHECK(first.description == L"drop names: on/off");

    // No separator, or nothing before it: all of it is the description.
    const auto plain = UI::Help::SplitKeyLine(L"  Chat freely  ");
    CHECK(plain.key.empty());
    CHECK(plain.description == L"Chat freely");
    const auto noKey = UI::Help::SplitKeyLine(L" : orphan");
    CHECK(noKey.key.empty());
    CHECK(noKey.description == L": orphan");

    CHECK(UI::Help::SplitKeyLine(L"").key.empty());
    CHECK(UI::Help::SplitKeyLine(L"").description.empty());
}

TEST_CASE("help page title: each page is titled by its heading [ui][help]")
{
    CHECK(UI::Help::PageTitle(UI::Help::KeyFunctionPage) == std::wstring(I18N::Game::KeyFunction));
    CHECK(UI::Help::PageTitle(UI::Help::ChattingPage) == std::wstring(I18N::Game::ChattingInstructions));
}

TEST_CASE("help column headings: key and function over the key page, command and function over the chat page [ui][help]")
{
    const auto keys = UI::Help::PageColumnHeadings(UI::Help::KeyFunctionPage);
    CHECK(keys.key == std::wstring(I18N::Game::HelpKeyColumn));
    CHECK(keys.description == std::wstring(I18N::Game::HelpFunctionColumn));
    const auto chat = UI::Help::PageColumnHeadings(UI::Help::ChattingPage);
    CHECK(chat.key == std::wstring(I18N::Game::HelpCommandColumn));
    CHECK(chat.description == std::wstring(I18N::Game::HelpFunctionColumn));
    CHECK_FALSE(keys.key.empty());
    CHECK_FALSE(keys.description.empty());
    CHECK_FALSE(chat.key.empty());
}
