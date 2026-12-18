#include "App/stdafx.h"

#include <doctest.h>

#include "Core/Globals/InterfaceList.h"
#include "Core/Globals/_enum.h"
#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "MUHelper/MuHelperData.h"
#include "MUHelper/MuHelperHnmoState.h"
#include "RmlLayoutFixture.h"
#include "UI/Core/WindowManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/MuHelper/MuHelperConfigWindow.h"
#include "UI/MuHelper/MuHelperDetailWindow.h"
#include "UI/MuHelper/MuHelperShared.h"
#include "UI/MuHelper/UltimateAutoPlayWindow.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/ElementDocument.h>
#include <array>
#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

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

TEST_CASE("mu_helper_config opens as unified 1-page 6-section scrollable UI without tabs [ui][muhelper]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "modern"})
    {
        auto* doc = fixture.Load(theme, "mu_helper_config");
        REQUIRE(doc != nullptr);
        CHECK(doc->GetElementById("tab_0") == nullptr);
        CHECK(doc->GetElementById("tab_3") == nullptr);
        CHECK(doc->GetElementById("tab_4") == nullptr);
        CHECK(doc->GetElementById("box_extension") == nullptr);
        CHECK(doc->GetElementById("mhc_body") != nullptr);
        CHECK(doc->GetElementById("sec_combat") != nullptr);
        CHECK(doc->GetElementById("sec_buffs_party") != nullptr);
        CHECK(doc->GetElementById("sec_recovery") != nullptr);
        CHECK(doc->GetElementById("sec_loot_town") != nullptr);
        CHECK(doc->GetElementById("sec_patrol_social") != nullptr);
        CHECK(doc->GetElementById("sec_hud_stats") != nullptr);
        CHECK(doc->GetElementById("btn_reset_off") != nullptr);
        CHECK(doc->GetElementById("potion_pct") != nullptr);
        CHECK(doc->GetElementById("heal_pct") != nullptr);
        CHECK(doc->GetElementById("party_heal_pct") != nullptr);
        CHECK(doc->GetElementById("buff_interval") != nullptr);

        fixture.context->UnloadDocument(doc);
        fixture.Refresh();
    }
}

TEST_CASE("All 16+ MU Helper & Ultimate Autoplay character settings default OFF [ui][muhelper]")
{
    MUHelper::ConfigData cfg;
    CHECK(cfg.iHuntingRange == 0);
    CHECK(cfg.iMaxSecondsAway == 0);
    CHECK_FALSE(cfg.bLongRangeCounterAttack);
    CHECK_FALSE(cfg.bReturnToOriginalPosition);
    CHECK_FALSE(cfg.bUseCombo);
    CHECK_FALSE(cfg.bBuffDuration);
    CHECK_FALSE(cfg.bBuffDurationParty);
    CHECK(cfg.iBuffCastInterval == 0);
    CHECK_FALSE(cfg.bAutoHeal);
    CHECK(cfg.iHealThreshold == 0);
    CHECK_FALSE(cfg.bSupportParty);
    CHECK_FALSE(cfg.bAutoHealParty);
    CHECK(cfg.iHealPartyThreshold == 0);
    CHECK_FALSE(cfg.bUseHealPotion);
    CHECK(cfg.iPotionThreshold == 0);
    CHECK_FALSE(cfg.bUseDrainLife);
    CHECK_FALSE(cfg.bUseDarkRaven);
    CHECK_FALSE(cfg.bRepairItem);
    CHECK(cfg.iObtainingRange == 0);
    CHECK_FALSE(cfg.bPickAllItems);
    CHECK_FALSE(cfg.bPickSelectItems);
    CHECK_FALSE(cfg.bUseSelfDefense);
    CHECK_FALSE(cfg.bAutoAcceptFriend);
    CHECK_FALSE(cfg.bAutoAcceptGuild);
    CHECK_FALSE(cfg.bFallbackBasicAttack);

    MUHelper::HnmoAutoPlaySettings hnmo;
    CHECK_FALSE(hnmo.returnWhenBagFull);
    CHECK_FALSE(hnmo.returnWhenOutOfPotions);
    CHECK(hnmo.potionsToBuy == 0);
    CHECK_FALSE(hnmo.sellJunk);
    CHECK(hnmo.stopAfterMinutes == 0);
    CHECK_FALSE(hnmo.alertOnDeath);
    CHECK_FALSE(hnmo.alertOnBagFull);
    CHECK(hnmo.preset == MUHelper::UltimatePreset::Custom);
    CHECK_FALSE(hnmo.useManaPotion);
    CHECK(hnmo.manaThreshold == 0);
    CHECK(hnmo.manaPotionsToBuy == 0);
    CHECK_FALSE(hnmo.useSdPotion);
    CHECK(hnmo.sdThreshold == 0);
    CHECK_FALSE(hnmo.autoDepositJewels);
    CHECK_FALSE(hnmo.prioritizeRareDrops);
    CHECK_FALSE(hnmo.patrolEnabled);
    CHECK(hnmo.patrolIdleSeconds == 0);
    CHECK(hnmo.retreatHpPercent == 0);
    CHECK_FALSE(hnmo.autoReturnAfterDeath);
    CHECK_FALSE(hnmo.showUltimateHud);
    CHECK_FALSE(hnmo.sparkleGuide);
    CHECK_FALSE(hnmo.bossFocus);

    auto& state = MUHelper::HnmoState();
    state.ApplyPreset(MUHelper::UltimatePreset::AfkFarm);
    CHECK(state.Settings().returnWhenBagFull);
    CHECK(state.Settings().patrolEnabled);
    state.ResetSettingsToDefaults();
    CHECK_FALSE(state.Settings().returnWhenBagFull);
    CHECK_FALSE(state.Settings().patrolEnabled);
    CHECK(state.Settings().potionsToBuy == 0);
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
    state.ResetSettingsToDefaults();
}

TEST_CASE("CMuHelperDetailWindow Reset clears party support fields to zero and false [ui][muhelper]")
{
    MUHelper::ConfigData& cfg = UI::MuHelper::StagedConfig();
    const MUHelper::ConfigData original = cfg;

    for (int partyPage : { SUB_PAGE_PARTY_CONFIG, SUB_PAGE_PARTY_CONFIG_ELF })
    {
        cfg.bAutoHealParty = true;
        cfg.bBuffDurationParty = true;
        cfg.iHealPartyThreshold = 60;
        cfg.iBuffCastInterval = 15;

        mu::ui::window::CMuHelperDetailWindow detail;
        detail.Show(false);
        detail.Toggle(partyPage);
        REQUIRE(detail.IsVisible());

        detail.Reset();
        CHECK_FALSE(cfg.bAutoHealParty);
        CHECK_FALSE(cfg.bBuffDurationParty);
        CHECK(cfg.iHealPartyThreshold == 0);
        CHECK(cfg.iBuffCastInterval == 0);

        // Save() reads buffInterval from the RML model; ensure Reset() cleared the model field too.
        cfg.iBuffCastInterval = 99;
        detail.Save();
        CHECK(cfg.iBuffCastInterval == 0);
        detail.Show(false);
    }

    cfg = original;
}

TEST_CASE("CUltimateAutoPlayWindow respects default OFF toggle Classic gate and Open [ui][muhelper]")
{
    struct Scope
    {
        UI::Tests::RmlLayoutFixture fixture;
        std::filesystem::path previousCwd = std::filesystem::current_path();
        std::string previousTheme = UI::RmlBridge::GetActiveThemeName();
        std::wstring previousLang = GameConfig::GetInstance().GetLanguageSelection();
        MUHelper::UltimateAutoPlayPolicy previousPolicy = MUHelper::HnmoState().Policy();
        MUHelper::HnmoAutoPlaySettings previousSettings = MUHelper::HnmoState().Settings();
        mu::ui::window::CManager manager;
        mu::ui::window::CMuHelperConfigWindow configWin;
        mu::ui::window::CUltimateAutoPlayWindow hudWin;

        Scope()
        {
            std::filesystem::current_path(MU_BIN_DIR);
            UI::RmlBridge::SetActiveThemeName("legacy");
            UI::RmlBridge::SetContextResolver([this](std::string_view) { return fixture.context; });
            GameConfig::GetInstance().SetLanguageSelection(L"Eng");
            GameLogic::SeasonNine::ClientState().Reset();
            MUHelper::HnmoState().ResetSettingsToDefaults();
            auto policy = MUHelper::HnmoState().Policy();
            policy.enabled = true;
            MUHelper::HnmoState().SetPolicyForTesting(policy);
        }

        ~Scope()
        {
            hudWin.Release();
            configWin.Release();
            UI::RmlBridge::SetContextResolver({});
            GameConfig::GetInstance().SetLanguageSelection(previousLang);
            GameLogic::SeasonNine::ClientState().Reset();
            MUHelper::HnmoState().SetPolicyForTesting(previousPolicy);
            MUHelper::HnmoState().Settings() = previousSettings;
            UI::RmlBridge::SetActiveThemeName(previousTheme);
            std::filesystem::current_path(previousCwd);
        }
    } scope;

    REQUIRE(scope.configWin.Create(&scope.manager));
    REQUIRE(scope.hudWin.Create(&scope.manager));
    CHECK(scope.manager.FindUIObj(mu::ui::window::INTERFACE_ULTIMATE_AUTOPLAY) == &scope.hudWin);
    CHECK(g_pNewUISystem->IsImpossibleHideInterface(mu::ui::window::INTERFACE_ULTIMATE_AUTOPLAY));

    // 1. Default OFF (showUltimateHud == false) -> HUD stays hidden.
    CHECK_FALSE(MUHelper::HnmoState().Settings().showUltimateHud);
    scope.hudWin.SyncDocVisibility(true);
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK((scope.hudWin.Document() == nullptr || !scope.hudWin.Document()->IsVisible()));

    // 2. Toggling "Show floating HUD" in Window 1 shows CUltimateAutoPlayWindow with consistent 'Z' labels.
    scope.manager.ShowInterface(mu::ui::window::INTERFACE_MUHELPER, true);
    scope.manager.Update();
    scope.fixture.Refresh();
    Rml::ElementDocument* configDoc = scope.configWin.GetPlacedDocument();
    REQUIRE(configDoc != nullptr);
    Rml::Element* showHudRow = nullptr;
    Rml::ElementList rows;
    configDoc->QuerySelectorAll(rows, "#sec_hud_stats .hnmo-row.clickable");
    for (Rml::Element* row : rows)
    {
        if (row->GetAttribute<Rml::String>("data-event-click", "") == "muhelper_hnmo_toggle('show_hud')")
        {
            showHudRow = row;
            break;
        }
    }
    REQUIRE(showHudRow != nullptr);
    showHudRow->Click();
    REQUIRE(MUHelper::HnmoState().Settings().showUltimateHud);

    scope.manager.ShowInterface(mu::ui::window::INTERFACE_MUHELPER, false);
    scope.hudWin.SyncDocVisibility(true);
    scope.manager.Update();
    scope.fixture.Refresh();
    REQUIRE(scope.hudWin.Document() != nullptr);
    CHECK(scope.hudWin.Document()->IsVisible());
    Rml::Element* hudEl = scope.hudWin.Document()->GetElementById("hnmo-ultimate-hud");
    REQUIRE(hudEl != nullptr);
    CHECK_FALSE(hudEl->IsClassSet("hidden"));
    Rml::Element* openBtn = scope.hudWin.Document()->GetElementById("uap_btn_open");
    REQUIRE(openBtn != nullptr);
    CHECK(openBtn->GetInnerRML() == "Settings (Z)");

    GameConfig::GetInstance().SetLanguageSelection(L"Vietnamese");
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK(openBtn->GetInnerRML() == "C\xC3\xA0i \xC4\x91\xE1\xBA\xB7t (Z)");
    GameConfig::GetInstance().SetLanguageSelection(L"Eng");

    // 3. Classic 0.97d (!MuHelperEnabled()) suppresses the HUD even while showUltimateHud is true.
    const std::string classicJson = R"({"season":"classic","isClassic":true,"muHelper":false})";
    std::vector<std::uint8_t> settingsPkt(5 + classicJson.size(), 0);
    settingsPkt[0] = 0xC2;
    settingsPkt[1] = static_cast<std::uint8_t>((settingsPkt.size() >> 8) & 0xFF);
    settingsPkt[2] = static_cast<std::uint8_t>(settingsPkt.size() & 0xFF);
    settingsPkt[3] = 0xF5;
    settingsPkt[4] = 0x59;
    std::copy(classicJson.begin(), classicJson.end(), settingsPkt.begin() + 5);
    REQUIRE(GameLogic::SeasonNine::ClientState().HandlePacket(settingsPkt.data(), static_cast<std::int32_t>(settingsPkt.size())));
    REQUIRE_FALSE(GameLogic::SeasonNine::ClientState().MuHelperEnabled());

    scope.hudWin.SyncDocVisibility(true);
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK_FALSE(scope.hudWin.Document()->IsVisible());
    CHECK(hudEl->IsClassSet("hidden"));

    // Outside MAIN_SCENE also suppresses visibility when re-enabled.
    GameLogic::SeasonNine::ClientState().Reset();
    REQUIRE(GameLogic::SeasonNine::ClientState().MuHelperEnabled());
    scope.hudWin.SyncDocVisibility(false);
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK_FALSE(scope.hudWin.Document()->IsVisible());

    scope.hudWin.SyncDocVisibility(true);
    scope.manager.Update();
    scope.fixture.Refresh();
    REQUIRE(scope.hudWin.Document()->IsVisible());

    // 4. Clicking Open opens INTERFACE_MUHELPER cleanly.
    REQUIRE_FALSE(scope.manager.IsInterfaceVisible(mu::ui::window::INTERFACE_MUHELPER));
    openBtn->Click();
    CHECK(scope.manager.IsInterfaceVisible(mu::ui::window::INTERFACE_MUHELPER));
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK(configDoc->IsVisible());
}
