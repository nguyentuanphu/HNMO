#include "App/stdafx.h"

#include <doctest.h>

#include "Core/Globals/_enum.h"
#include "MUHelper/MuHelperHnmoState.h"
#include "RmlLayoutFixture.h"
#include "UI/MuHelper/MuHelperShared.h"
#include <RmlUi/Core/Element.h>
#include <array>
#include <cstdint>
#include <string>

using UI::MuHelper::ClassFeatures;
using UI::MuHelper::ResolveClassFeatures;

// Each expectation below is one of native's RegisterBtnCharacter/RegisterBoxCharacter/
// RegisterIconCharacter/RegisterTextCharacter calls, restated per class.

TEST_CASE("every class but the dark lord has a third attack skill [ui][muhelper]")
{
    for (int c : { CLASS_WIZARD, CLASS_KNIGHT, CLASS_ELF, CLASS_DARK, CLASS_SUMMONER, CLASS_RAGEFIGHTER })
        CHECK(ResolveClassFeatures(c).skill3);
    CHECK_FALSE(ResolveClassFeatures(CLASS_DARK_LORD).skill3);
}

TEST_CASE("class-only controls belong to exactly their class [ui][muhelper]")
{
    const ClassFeatures dk = ResolveClassFeatures(CLASS_KNIGHT);
    CHECK(dk.combo);
    CHECK_FALSE(dk.pet);
    CHECK_FALSE(dk.party);

    const ClassFeatures dl = ResolveClassFeatures(CLASS_DARK_LORD);
    CHECK(dl.pet);
    CHECK_FALSE(dl.combo);
    CHECK_FALSE(dl.party);

    CHECK(ResolveClassFeatures(CLASS_ELF).autoHeal);
    CHECK(ResolveClassFeatures(CLASS_SUMMONER).drainLife);
    for (int c : { CLASS_WIZARD, CLASS_KNIGHT, CLASS_DARK, CLASS_DARK_LORD, CLASS_RAGEFIGHTER })
    {
        CHECK_FALSE(ResolveClassFeatures(c).autoHeal);
        CHECK_FALSE(ResolveClassFeatures(c).drainLife);
    }
}

TEST_CASE("party support is the wizard's and the elf's, each on its own page [ui][muhelper]")
{
    CHECK(ResolveClassFeatures(CLASS_WIZARD).party);
    CHECK(ResolveClassFeatures(CLASS_WIZARD).partyPage == SUB_PAGE_PARTY_CONFIG);
    CHECK(ResolveClassFeatures(CLASS_ELF).party);
    CHECK(ResolveClassFeatures(CLASS_ELF).partyPage == SUB_PAGE_PARTY_CONFIG_ELF);
    for (int c : { CLASS_KNIGHT, CLASS_DARK, CLASS_DARK_LORD, CLASS_SUMMONER, CLASS_RAGEFIGHTER })
        CHECK_FALSE(ResolveClassFeatures(c).party);
}

TEST_CASE("every class has one potion setting, opening its own page [ui][muhelper]")
{
    for (int c : { CLASS_WIZARD, CLASS_KNIGHT, CLASS_DARK, CLASS_DARK_LORD, CLASS_RAGEFIGHTER })
    {
        CHECK(ResolveClassFeatures(c).potionPage == SUB_PAGE_POTION_CONFIG);
        CHECK_FALSE(ResolveClassFeatures(c).potionSummoner);
    }
    CHECK(ResolveClassFeatures(CLASS_ELF).potionPage == SUB_PAGE_POTION_CONFIG_ELF);
    CHECK(ResolveClassFeatures(CLASS_SUMMONER).potionPage == SUB_PAGE_POTION_CONFIG_SUMMY);
    CHECK(ResolveClassFeatures(CLASS_SUMMONER).potionSummoner);
}

TEST_CASE("an empty condition group is filled, a chosen one is kept [ui][muhelper]")
{
    uint32_t bits = MUHelper::ON_CONDITION;
    UI::MuHelper::EnsureConditionDefaults(bits);
    CHECK((bits & ~MUHelper::MUHELPER_SKILL_PRECON_CLEAR) == MUHelper::ON_MOBS_NEARBY);
    CHECK((bits & ~MUHelper::MUHELPER_SKILL_SUBCON_CLEAR) == MUHelper::ON_MORE_THAN_TWO_MOBS);
    CHECK((bits & MUHelper::ON_CONDITION) != 0);

    uint32_t chosen = static_cast<uint32_t>(MUHelper::ON_CONDITION)
                    | static_cast<uint32_t>(MUHelper::ON_MOBS_ATTACKING)
                    | static_cast<uint32_t>(MUHelper::ON_MORE_THAN_FIVE_MOBS);
    const uint32_t before = chosen;
    UI::MuHelper::EnsureConditionDefaults(chosen);
    CHECK(chosen == before);
}

TEST_CASE("numeric fields parse whole numbers only, anything else as zero [ui][muhelper]")
{
    CHECK(UI::MuHelper::ParseIntInput(L"42") == 42);
    CHECK(UI::MuHelper::ParseIntInput(L"") == 0);
    CHECK(UI::MuHelper::ParseIntInput(L"4a") == 0);
    CHECK(UI::MuHelper::ParseIntInput(nullptr) == 0);
}

TEST_CASE("mu_helper_config opens with Extras/Ultimate tabs and non-truncated labels [ui][muhelper]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern"})
    {
        auto* doc = fixture.Load(theme, "mu_helper_config");
        REQUIRE(doc != nullptr);
        CHECK(doc->GetElementById("tab_3") != nullptr);
        CHECK(doc->GetElementById("tab_4") != nullptr);
        CHECK(doc->GetElementById("hnmo_page_extras") != nullptr);
        CHECK(doc->GetElementById("hnmo_page_ultimate") != nullptr);

        if (std::string(theme) == "legacy")
        {
            for (const char* id : {"tab_2_label", "btn_save_label", "btn_init_label",
                                   "basic_skill_label", "activation1_label", "activation2_label", "distance_label"})
            {
                Rml::Element* el = doc->GetElementById(id);
                REQUIRE(el != nullptr);
                CHECK(el->IsClassSet("native-fit"));
                CHECK_FALSE(el->IsClassSet("marquee"));
            }
        }
        fixture.context->UnloadDocument(doc);
        fixture.Refresh();
    }
}

TEST_CASE("ultimate_autoplay_window opens on desktop themes [ui][muhelper]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern"})
    {
        auto* doc = fixture.Load(theme, "ultimate_autoplay_window");
        REQUIRE(doc != nullptr);
        CHECK(doc->GetElementById("hnmo-ultimate-hud") != nullptr);
        CHECK(doc->GetElementById("uap_btn_toggle") != nullptr);
        CHECK(doc->GetElementById("uap_btn_town") != nullptr);
        CHECK(doc->GetElementById("uap_btn_open") != nullptr);
        CHECK(doc->GetElementById("uap_btn_minimize") != nullptr);
        fixture.context->UnloadDocument(doc);
        fixture.Refresh();
    }
}

TEST_CASE("HnmoAutoPlayState parses C2 F5 57 policy packet and applies presets [ui][muhelper]")
{
    const std::string json = R"({"v":2,"enabled":true,"isVip":true,"vipLevel":2,"features":{"extrasTown":{"mode":2,"allowed":true,"vipRequired":true,"requiredVipLevel":1},"manaSdPotions":{"mode":3,"allowed":true,"vipRequired":true,"requiredVipLevel":2},"presetsStats":{"mode":3,"allowed":true,"vipRequired":true,"requiredVipLevel":2}}})";
    std::vector<std::uint8_t> pkt(5 + json.size(), 0);
    pkt[0] = 0xC2;
    pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
    pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
    pkt[3] = 0xF5;
    pkt[4] = 0x57;
    std::copy(json.begin(), json.end(), pkt.begin() + 5);

    auto& state = MUHelper::HnmoState();
    REQUIRE(state.HandlePolicyPacket(pkt.data(), pkt.size()));
    CHECK(state.Policy().enabled);
    CHECK(state.Policy().isVip);
    CHECK(state.Policy().vipLevel == 2);
    CHECK(state.Policy().extrasTown.allowed);
    CHECK(state.Policy().manaSdPotions.allowed);

    state.ApplyPreset(MUHelper::UltimatePreset::Balanced);
    CHECK(state.Settings().useManaPotion);
    CHECK(state.Settings().manaThreshold == 30);
    CHECK(state.Settings().autoDepositJewels);
}
