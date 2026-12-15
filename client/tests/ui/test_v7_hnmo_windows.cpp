#include "App/stdafx.h"

#include <doctest.h>

#include "RmlLayoutFixture.h"
#include "UI/Hnmo/HnmoGroup2Windows.h"
#include <RmlUi/Core/Element.h>

TEST_CASE("V7 Group 2 shared RML documents load cleanly in legacy and modern themes [ui][v7]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern"})
    {
        for (const char* docName : {"hnmo_onboarding", "hnmo_missions", "guide_window",
                                    "hnmo_world_bosses", "hnmo_top_races", "timetable_window", "lucky_number_window",
                                    "hnmo_gift_codes", "jewel_bank_window", "market_window", "escrow_window",
                                    "leftovers_window", "gift_box_window",
                                    "hnmo_community", "hnmo_guild_levels", "marriage_window",
                                    "party_options_window", "arena_window",
                                    "season_plan_window", "mount_chain_window", "vip_window",
                                    "bug_report_window", "news_window", "settings_window"})
        {
            auto* doc = fixture.Load(theme, docName);
            REQUIRE(doc != nullptr);
            CHECK(doc->GetElementById("panel") != nullptr);
        }
    }
}
