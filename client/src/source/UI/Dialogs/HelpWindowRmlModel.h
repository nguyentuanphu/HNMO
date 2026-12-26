#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
// One row of the open help page; the theme spaces the rows from the line heights.
struct HelpLineEntry
{
    Rml::String text;
    // The text split at its first colon (UI::Help::SplitKeyLine): the key and what it does, for a theme that
    // shows them in two columns (Season 9's). Empty key when the text names none.
    Rml::String key;
    Rml::String description;
    bool heading = false;
    bool halfSpacer = false;
};

// The page sits on the theme's .stage: the text sizes are physical px, the line heights the native
// renderer's, in reference px.
struct HelpWindowRmlModel
{
    float textPx = 0.f;
    float boldTextPx = 0.f;
    float lineHeight = 0.f;
    float boldLineHeight = 0.f;

    std::vector<HelpLineEntry> lines;

    // The open page (UI::Help::KeyFunctionPage, WindowKeyPage or ChattingPage), the page's heading and both pages' headings,
    // for a theme that shows the pages as tabs.
    int page = 0;
    Rml::String title;
    Rml::String keyPageTitle;
    Rml::String chatPageTitle;
    // The open page's column headings (UI::Help::PageColumnHeadings), for a theme with a header bar over the rows.
    Rml::String keyHeading;
    Rml::String descriptionHeading;
};
} // namespace mu::ui::window
