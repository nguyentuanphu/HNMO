#pragma once

#include <string>
#include <vector>

// The help window's pages (F1), as the original's CHelpWindow::Render() filled the shared
// TextList before drawing it with RenderTipTextList(). The text stays localised through I18N and
// is handed to RmlUi whole, one row per entry.
namespace UI::Help
{
struct PageLine
{
    std::wstring text;
    bool heading = false;    // TEXT_COLOR_BLUE and bold
    bool halfSpacer = false; // the "\n" row: half a text height, no text
};

// F1 opens the key page, turns to the keys of the windows and to the chat page; one more press closes the window. The
// original also built two further pages (clock, event times) that no key or menu ever reached.
constexpr int KeyFunctionPage = 0;
constexpr int WindowKeyPage = 1;
constexpr int ChattingPage = 2;
constexpr int PageCount = 3;

std::vector<PageLine> BuildPage(int page);

// The heading of a page ("Key Function", "Window keys", "Chatting Instructions"), localised.
std::wstring PageTitle(int page);

// The two column headings over a page's rows, for a theme that shows the key and what it does in two columns
// (Season 9's header bar): "Key" / "Function" on the key page, "Command" / "Function" on the chat page, localised.
struct ColumnHeadings
{
    std::wstring key;
    std::wstring description;
};
ColumnHeadings PageColumnHeadings(int page);

// A help line split into the key and what it does at its first ":", " - " or "->" ("F1 : Help On/Off" is "F1"
// and "Help On/Off"), both trimmed; a line without one, or with nothing before it, is all description.
struct KeyLine
{
    std::wstring key;
    std::wstring description;
};
KeyLine SplitKeyLine(const std::wstring& text);
} // namespace UI::Help
