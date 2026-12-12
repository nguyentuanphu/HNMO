#pragma once

#include <RmlUi/Core/Types.h>

#include <vector>

namespace mu::ui::window
{
struct MatchingUiRow
{
    int id = 0;
    Rml::String title;
    Rml::String meta;
    // "join", "cancel" or "mine"
    Rml::String action;
    Rml::String actionLabel;

    bool operator==(const MatchingUiRow&) const = default;
};

struct MatchingApplicantUiRow
{
    Rml::String name;
    Rml::String meta;

    bool operator==(const MatchingApplicantUiRow&) const = default;
};

struct MatchingRmlModel
{
    float textPx = 0.f;
    Rml::String title;
    Rml::String exitTooltip;
    Rml::String tabPartyLabel;
    Rml::String tabGuildLabel;
    Rml::String searchLabel;
    Rml::String searchButton;
    Rml::String listingTitleLabel;
    Rml::String levelLabel;
    Rml::String postLabel;
    Rml::String ownText;
    Rml::String removeLabel;
    Rml::String noRequestsText;
    Rml::String acceptLabel;
    Rml::String declineLabel;
    Rml::String statusText;
    Rml::String emptyText;
    Rml::String query;
    Rml::String postTitle;
    Rml::String minLevel;
    Rml::String maxLevel;
    int activeTab = 0;
    bool hasOwnListing = false;

    std::vector<MatchingUiRow> listings;
    std::vector<MatchingApplicantUiRow> applicants;
};
} // namespace mu::ui::window
