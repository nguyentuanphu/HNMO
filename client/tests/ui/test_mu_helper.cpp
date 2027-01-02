#include "App/stdafx.h"

#include <doctest.h>

#include "Core/Globals/InterfaceList.h"
#include "Core/Globals/_enum.h"
#include "Data/GameConfig/GameConfig.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "MUHelper/MuHelper.h"
#include "MUHelper/MuHelperData.h"
#include "MUHelper/MuHelperHnmoState.h"
#include "Network/Server/WSclient.h"
#include "RmlLayoutFixture.h"
#include "UI/Core/WindowManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Inventory/InventoryCtrl.h"
#include "UI/MuHelper/MuHelperConfigWindow.h"
#include "UI/MuHelper/MuHelperDetailWindow.h"
#include "UI/MuHelper/MuHelperShared.h"
#include "UI/RmlBridge/RmlTheme.h"
#include "UI/RmlBridge/RmlThemedView.h"
#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/ElementDocument.h>
#include <algorithm>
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

TEST_CASE("mu_helper_config opens as unified 5-tab UI across desktop themes [ui][muhelper]")
{
    UI::Tests::RmlLayoutFixture fixture;
    for (const char* theme : {"legacy", "classic", "modern"})
    {
        CAPTURE(std::string(theme));
        auto* doc = fixture.Load(theme, "mu_helper_config");
        REQUIRE(doc != nullptr);
        CHECK(doc->GetElementById("mhc_tabs") != nullptr);
        CHECK(doc->GetElementById("mh_tab_0") != nullptr);
        CHECK(doc->GetElementById("mh_tab_1") != nullptr);
        CHECK(doc->GetElementById("mh_tab_2") != nullptr);
        CHECK(doc->GetElementById("mh_tab_3") != nullptr);
        CHECK(doc->GetElementById("mh_tab_4") != nullptr);
        CHECK(doc->GetElementById("mhc_body") != nullptr);
        CHECK(doc->GetElementById("tab_panel_hunting") != nullptr);
        CHECK(doc->GetElementById("tab_panel_recovery") != nullptr);
        CHECK(doc->GetElementById("tab_panel_obtain") != nullptr);
        CHECK(doc->GetElementById("tab_panel_ultimate") != nullptr);
        CHECK(doc->GetElementById("tab_panel_presets") != nullptr);
        CHECK(doc->GetElementById("btn_reset_off") != nullptr);
        CHECK(doc->GetElementById("uap-offlevel") != nullptr);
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
    CHECK(cfg.iHuntingRange == 6);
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
    CHECK(cfg.iObtainingRange == 8);
    CHECK(cfg.bPickAllItems);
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

TEST_CASE("MuHelperConfigWindow gates Advanced tab on policy, hides dead controls, and presets preserve settings [ui][muhelper]")
{
    struct Scope
    {
        UI::Tests::RmlLayoutFixture fixture;
        std::filesystem::path previousCwd = std::filesystem::current_path();
        std::string previousTheme = UI::RmlBridge::GetActiveThemeName();
        std::wstring previousLang = GameConfig::GetInstance().GetLanguageSelection();
        MUHelper::UltimateAutoPlayPolicy previousPolicy = MUHelper::HnmoState().Policy();
        MUHelper::HnmoAutoPlaySettings previousSettings = MUHelper::HnmoState().Settings();
        MUHelper::ConfigData previousStaged = UI::MuHelper::StagedConfig();
        mu::ui::window::CManager manager;
        mu::ui::window::CMuHelperConfigWindow configWin;

        Scope()
        {
            std::filesystem::current_path(MU_BIN_DIR);
            UI::RmlBridge::SetActiveThemeName("legacy");
            UI::RmlBridge::SetContextResolver([this](std::string_view) { return fixture.context; });
            GameConfig::GetInstance().SetUILocale(L"en");
            GameLogic::SeasonNine::ClientState().Reset();
            MUHelper::HnmoState().ResetSettingsToDefaults();
            auto policy = MUHelper::HnmoState().Policy();
            policy.enabled = false;
            MUHelper::HnmoState().SetPolicyForTesting(policy);
        }

        ~Scope()
        {
            configWin.Release();
            UI::RmlBridge::SetContextResolver({});
            GameConfig::GetInstance().SetLanguageSelection(previousLang);
            GameLogic::SeasonNine::ClientState().Reset();
            MUHelper::HnmoState().SetPolicyForTesting(previousPolicy);
            MUHelper::HnmoState().Settings() = previousSettings;
            UI::MuHelper::StagedConfig() = previousStaged;
            UI::RmlBridge::SetActiveThemeName(previousTheme);
            std::filesystem::current_path(previousCwd);
        }
    } scope;

    REQUIRE(scope.configWin.Create(&scope.manager));
    scope.manager.ShowInterface(mu::ui::window::INTERFACE_MUHELPER, true);
    scope.manager.Update();
    scope.fixture.Refresh();

    Rml::ElementDocument* configDoc = scope.configWin.GetPlacedDocument();
    REQUIRE(configDoc != nullptr);

    // 1. Advanced tab is hidden when server policy has hnmo.enabled == false.
    Rml::Element* tab3 = configDoc->GetElementById("mh_tab_3");
    REQUIRE(tab3 != nullptr);
    CHECK(tab3->IsClassSet("hidden"));
    CHECK(configDoc->GetElementById("tab_panel_ultimate")->IsClassSet("hidden"));

    // 2. Restored HNMO controls and HUD stats section are present in mu_helper_config.rml.
    for (const char* restoredId : {"uap-go-town", "uap-add-spot", "uap-clear-spots", "uap-reset-stats",
                                   "sec_hud_stats", "hnmo_mana_pct", "hnmo_sd_pct", "hnmo_retreat_hp",
                                   "hnmo_stop_minutes", "hnmo_patrol_idle", "hnmo_potions_buy"})
    {
        CAPTURE(std::string(restoredId));
        CHECK(configDoc->GetElementById(restoredId) != nullptr);
    }
    CHECK(configDoc->GetElementById("uap-offlevel") != nullptr);
    CHECK(configDoc->GetElementById("uap_policy_notice") != nullptr);

    // 3. When policy.enabled == true, Advanced tab becomes visible.
    auto policy = MUHelper::HnmoState().Policy();
    policy.enabled = true;
    policy.presetsStats.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(policy);
    scope.configWin.SelectTab(3);
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK_FALSE(tab3->IsClassSet("hidden"));
    CHECK_FALSE(configDoc->GetElementById("tab_panel_ultimate")->IsClassSet("hidden"));

    // 4. R20: Clicking a quick preset preserves unrelated settings and stores matching UltimatePreset enum.
    Rml::Element* autoFriend = configDoc->GetElementById("cb_auto_friend");
    REQUIRE(autoFriend != nullptr);
    const bool prevAutoFriend = UI::MuHelper::StagedConfig().bAutoAcceptFriend;
    autoFriend->Click();
    scope.manager.Update();
    scope.fixture.Refresh();
    REQUIRE(UI::MuHelper::StagedConfig().bAutoAcceptFriend == !prevAutoFriend);

    scope.configWin.SelectTab(4);
    scope.manager.Update();
    scope.fixture.Refresh();

    Rml::ElementList presetEls;
    configDoc->QuerySelectorAll(presetEls, ".hnmo-preset");
    REQUIRE(presetEls.size() >= 4);
    presetEls[1]->Click(); // Party Buff (presetIndex 1 -> UltimatePreset::Balanced)
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK(UI::MuHelper::StagedConfig().bAutoAcceptFriend == !prevAutoFriend);
    CHECK(MUHelper::HnmoState().Settings().preset == MUHelper::UltimatePreset::Balanced);

    presetEls[2]->Click(); // Boss Hunt (presetIndex 2 -> UltimatePreset::BossHunt)
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK(MUHelper::HnmoState().Settings().preset == MUHelper::UltimatePreset::BossHunt);

    presetEls[3]->Click(); // AFK Farm (presetIndex 3 -> UltimatePreset::AfkFarm)
    scope.manager.Update();
    scope.fixture.Refresh();
    CHECK(MUHelper::HnmoState().Settings().preset == MUHelper::UltimatePreset::AfkFarm);
}

TEST_CASE("New-character Reset defaults pickup on while saved C2 AE zero-pickup stays preserved [ui][muhelper]")
{
    const MUHelper::ConfigData previousStaged = UI::MuHelper::StagedConfig();
    const MUHelper::ConfigData previousBot = MUHelper::g_MuHelper.GetConfig();
    const MUHelper::HnmoAutoPlaySettings previousHnmo = MUHelper::HnmoState().Settings();

    mu::ui::window::CMuHelperConfigWindow configWin;

    // Entering MainScene for a brand new character calls Reset() before any C2 AE packet arrives.
    configWin.Reset();
    CHECK(UI::MuHelper::StagedConfig().iObtainingRange == 8);
    CHECK(UI::MuHelper::StagedConfig().bPickAllItems);
    CHECK(UI::MuHelper::StagedConfig().iHuntingRange == 6);
    CHECK(MUHelper::g_MuHelper.GetConfig().iObtainingRange == 8);
    CHECK(MUHelper::g_MuHelper.GetConfig().bPickAllItems);

    // Receiving saved C2 AE settings with pickup disabled (0, false) must never be overwritten by new-char defaults.
    PRECEIVE_MUHELPER_DATA savedPacket{};
    savedPacket.ObtainRange = 0;
    savedPacket.PickAllNearItems = 0;
    savedPacket.HuntingRange = 4;
    MUHelper::ConfigData deserialized{};
    MUHelper::ConfigDataSerDe::Deserialize(savedPacket, deserialized);
    CHECK(deserialized.iObtainingRange == 0);
    CHECK_FALSE(deserialized.bPickAllItems);
    configWin.LoadSavedConfig(deserialized);
    CHECK(UI::MuHelper::StagedConfig().iObtainingRange == 0);
    CHECK_FALSE(UI::MuHelper::StagedConfig().bPickAllItems);
    CHECK(UI::MuHelper::StagedConfig().iHuntingRange == 4);
    CHECK(MUHelper::g_MuHelper.GetConfig().iObtainingRange == 0);
    CHECK_FALSE(MUHelper::g_MuHelper.GetConfig().bPickAllItems);

    // Explicit Reset All OFF clears options while keeping hunting range 6 and pickup range 8.
    UI::Tests::RmlLayoutFixture fixture;
    const std::filesystem::path previousCwd = std::filesystem::current_path();
    const std::string previousTheme = UI::RmlBridge::GetActiveThemeName();
    struct Guard
    {
        std::filesystem::path cwd;
        std::string theme;
        ~Guard()
        {
            UI::RmlBridge::SetContextResolver({});
            UI::RmlBridge::SetActiveThemeName(theme);
            std::filesystem::current_path(cwd);
        }
    } guard{previousCwd, previousTheme};

    std::filesystem::current_path(MU_BIN_DIR);
    UI::RmlBridge::SetActiveThemeName("legacy");
    UI::RmlBridge::SetContextResolver([&fixture](std::string_view) { return fixture.context; });

    mu::ui::window::CManager manager;
    mu::ui::window::CMuHelperConfigWindow interactiveWin;
    REQUIRE(interactiveWin.Create(&manager));
    manager.ShowInterface(mu::ui::window::INTERFACE_MUHELPER, true);
    manager.Update();
    fixture.Refresh();

    Rml::ElementDocument* doc = interactiveWin.GetPlacedDocument();
    REQUIRE(doc != nullptr);
    Rml::Element* btnInit = doc->GetElementById("btn_init");
    Rml::Element* btnResetOff = doc->GetElementById("btn_reset_off");
    REQUIRE(btnInit != nullptr);
    REQUIRE(btnResetOff != nullptr);

    btnInit->Click();
    CHECK(UI::MuHelper::StagedConfig().iObtainingRange == 8);
    CHECK(UI::MuHelper::StagedConfig().bPickAllItems);

    btnResetOff->Click();
    CHECK(UI::MuHelper::StagedConfig().iHuntingRange == 6);
    CHECK(UI::MuHelper::StagedConfig().iObtainingRange == 8);
    CHECK_FALSE(UI::MuHelper::StagedConfig().bPickAllItems);
    CHECK_FALSE(UI::MuHelper::StagedConfig().bLongRangeCounterAttack);
    CHECK_FALSE(UI::MuHelper::StagedConfig().bRepairItem);
    CHECK_FALSE(UI::MuHelper::StagedConfig().bPickSelectItems);
    CHECK_FALSE(UI::MuHelper::StagedConfig().bPickZen);
    interactiveWin.Release();

    // Restoring state cleanly.
    UI::MuHelper::StagedConfig() = previousStaged;
    MUHelper::g_MuHelper.Load(previousBot);
    MUHelper::HnmoState().Settings() = previousHnmo;
}

namespace
{
bool TagWithClickActionHasHiddenClass(const std::string& rml, const std::string& action, bool& foundTag)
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
}

constexpr std::array<const char*, 4> kHiddenClickActions = {
    "muhelper_hnmo_preset(0)",
    "muhelper_hnmo_preset(1)",
    "muhelper_hnmo_preset(2)",
    "muhelper_hnmo_preset(3)",
};
} // namespace

TEST_CASE("Desktop mu_helper_config exposes unified 5-tab controls across legacy classic and modern themes [ui][muhelper]")
{
    UI::Tests::RmlLayoutFixture fixture;
    const std::string previousTheme = UI::RmlBridge::GetActiveThemeName();
    struct ThemeGuard
    {
        std::string prev;
        ~ThemeGuard() { UI::RmlBridge::SetActiveThemeName(prev); }
    } guard{previousTheme};

    constexpr std::array<const char*, 2> kWiredIds = {
        "mhc_tier", "uap-offlevel",
    };
    constexpr std::array<const char*, 11> kRemovedIds = {
        "hnmo_mana_pct", "hnmo_mana_buy", "hnmo_sd_pct", "hnmo_retreat_hp",
        "hnmo_potions_buy", "hnmo_stop_minutes", "uap-go-town",
        "hnmo_patrol_idle", "uap-add-spot", "uap-clear-spots", "uap-reset-stats",
    };
    constexpr std::array<const char*, 11> kKeptIds = {
        "btn_helper_toggle", "btn_reset_off", "uap-autopick-skills",
        "cb_pick_all", "btn_pick_add", "btn_pick_minus",
        "cb_auto_friend", "cb_auto_guild", "btn_save", "btn_init", "btn_exit",
    };

    for (const char* theme : {"legacy", "classic", "modern"})
    {
        CAPTURE(std::string(theme));
        UI::RmlBridge::SetActiveThemeName(theme);
        auto* doc = fixture.Load(theme, "mu_helper_config");
        REQUIRE(doc != nullptr);

        for (const char* id : kWiredIds)
        {
            CAPTURE(std::string(id));
            Rml::Element* el = doc->GetElementById(id);
            REQUIRE(el != nullptr);
            CHECK(el->IsVisible(true));
        }

        Rml::ElementList presets;
        doc->QuerySelectorAll(presets, ".hnmo-preset");
        REQUIRE(presets.size() == 4);
        int visiblePresets = 0;
        for (Rml::Element* preset : presets)
        {
            CHECK_FALSE(preset->IsClassSet("hidden"));
            CHECK(preset->IsVisible(true));
            ++visiblePresets;
        }
        CHECK(visiblePresets == 4);

        for (const char* id : kRemovedIds)
        {
            CAPTURE(std::string(id));
            CHECK(doc->GetElementById(id) != nullptr);
        }

        Rml::ElementList hiddenRows;
        doc->QuerySelectorAll(hiddenRows, ".hnmo-row.hidden");
        CHECK(hiddenRows.empty());

        for (const char* clsSelector : {".ap-hr", ".ap-sub"})
        {
            CAPTURE(std::string(clsSelector));
            Rml::ElementList els;
            doc->QuerySelectorAll(els, clsSelector);
            REQUIRE_FALSE(els.empty());
            for (Rml::Element* el : els)
                CHECK(el->IsVisible(true));
        }
        for (const char* id : kKeptIds)
        {
            CAPTURE(std::string(id));
            Rml::Element* el = doc->GetElementById(id);
            REQUIRE(el != nullptr);
            CHECK(el->IsVisible(true));
        }

        Rml::ElementList showHudRows;
        doc->QuerySelectorAll(showHudRows, "#sec_hud_stats .hnmo-row.clickable");
        CHECK(showHudRows.empty());

        const std::string boundMarkup = UI::Tests::AssetMarkup(theme, "mu_helper_config", true);
        for (const char* action : kHiddenClickActions)
        {
            CAPTURE(std::string(action));
            bool foundTag = false;
            const bool isHidden = TagWithClickActionHasHiddenClass(boundMarkup, action, foundTag);
            REQUIRE(foundTag);
            CHECK_FALSE(isHidden);
        }
        for (const char* keptAction : {"muhelper_hnmo_action('autopick_skills')", "muhelper_hnmo_action('reset_all_off')", "muhelper_hnmo_action('start_offlevel')"})
        {
            CAPTURE(std::string(keptAction));
            bool foundTag = false;
            const bool isHidden = TagWithClickActionHasHiddenClass(boundMarkup, keptAction, foundTag);
            REQUIRE(foundTag);
            CHECK_FALSE(isHidden);
        }

        fixture.context->UnloadDocument(doc);
        fixture.Refresh();
    }
}

TEST_CASE("ExtraItemNames filter sanitization strips unsafe links and caps tags at 12 [ui][muhelper][MUH-T03]")
{
    CHECK(mu::ui::window::CMuHelperConfigWindow::SanitizeExtraItemTag("  <Jewel of Bless>\n\t ") == "Jewel of Bless");
    CHECK(mu::ui::window::CMuHelperConfigWindow::SanitizeExtraItemTag("https://github.com/evil/repo").empty());
    CHECK(mu::ui::window::CMuHelperConfigWindow::SanitizeExtraItemTag("   \r\n  ").empty());
    CHECK(mu::ui::window::CMuHelperConfigWindow::MaxExtraItemTags == 12);

    const std::string overMax(40, 'X');
    CHECK(mu::ui::window::CMuHelperConfigWindow::SanitizeExtraItemTag(overMax, 15).size() == 15);
}

TEST_CASE("4 Quick Presets populate valid settings and obey Classic 0.97d combo gate [ui][muhelper][MUH-T02]")
{
    const MUHelper::ConfigData previousStaged = UI::MuHelper::StagedConfig();
    const MUHelper::ConfigData previousBot = MUHelper::g_MuHelper.GetConfig();
    const MUHelper::HnmoAutoPlaySettings previousHnmo = MUHelper::HnmoState().Settings();
    GameLogic::SeasonNine::ClientState().Reset();

    mu::ui::window::CMuHelperConfigWindow configWin;
    for (int p = 0; p < 4; ++p)
    {
        configWin.ApplyQuickPreset(p);
        CHECK(UI::MuHelper::StagedConfig().iHuntingRange >= 1);
        CHECK(UI::MuHelper::StagedConfig().iHuntingRange <= 6);
        CHECK(UI::MuHelper::StagedConfig().bUseHealPotion);
    }

    // Classic 0.97d keeps Combo disabled even on Boss Hunt preset.
    const std::string classicJson = R"({"season":"classic","isClassic":true,"muHelper":true})";
    std::vector<std::uint8_t> settingsPkt(5 + classicJson.size(), 0);
    settingsPkt[0] = 0xC2;
    settingsPkt[1] = static_cast<std::uint8_t>((settingsPkt.size() >> 8) & 0xFF);
    settingsPkt[2] = static_cast<std::uint8_t>(settingsPkt.size() & 0xFF);
    settingsPkt[3] = 0xF5;
    settingsPkt[4] = 0x59;
    std::copy(classicJson.begin(), classicJson.end(), settingsPkt.begin() + 5);
    REQUIRE(GameLogic::SeasonNine::ClientState().HandlePacket(settingsPkt.data(), static_cast<std::int32_t>(settingsPkt.size())));

    configWin.ApplyQuickPreset(2);
    CHECK_FALSE(UI::MuHelper::StagedConfig().bUseCombo);

    GameLogic::SeasonNine::ClientState().Reset();
    UI::MuHelper::StagedConfig() = previousStaged;
    MUHelper::g_MuHelper.Load(previousBot);
    MUHelper::HnmoState().Settings() = previousHnmo;
}

TEST_CASE("Hunting range clamps at 6 and Classic hides Ancient loot filter while preserving saved value [ui][muhelper]")
{
    struct Scope
    {
        UI::Tests::RmlLayoutFixture fixture;
        std::filesystem::path previousCwd = std::filesystem::current_path();
        std::string previousTheme = UI::RmlBridge::GetActiveThemeName();
        MUHelper::ConfigData previousStaged = UI::MuHelper::StagedConfig();

        Scope()
        {
            std::filesystem::current_path(MU_BIN_DIR);
            UI::RmlBridge::SetContextResolver([this](std::string_view) { return fixture.context; });
            GameLogic::SeasonNine::ClientState().Reset();
        }

        ~Scope()
        {
            UI::RmlBridge::SetContextResolver({});
            GameLogic::SeasonNine::ClientState().Reset();
            UI::MuHelper::StagedConfig() = previousStaged;
            UI::RmlBridge::SetActiveThemeName(previousTheme);
            std::filesystem::current_path(previousCwd);
        }
    } scope;

    const std::string classicJson = R"({"season":"classic","isClassic":true,"muHelper":true})";
    std::vector<std::uint8_t> settingsPkt(5 + classicJson.size(), 0);
    settingsPkt[0] = 0xC2;
    settingsPkt[1] = static_cast<std::uint8_t>((settingsPkt.size() >> 8) & 0xFF);
    settingsPkt[2] = static_cast<std::uint8_t>(settingsPkt.size() & 0xFF);
    settingsPkt[3] = 0xF5;
    settingsPkt[4] = 0x59;
    std::copy(classicJson.begin(), classicJson.end(), settingsPkt.begin() + 5);
    REQUIRE(GameLogic::SeasonNine::ClientState().HandlePacket(settingsPkt.data(), static_cast<std::int32_t>(settingsPkt.size())));

    UI::MuHelper::StagedConfig().iHuntingRange = 6;
    UI::MuHelper::StagedConfig().iObtainingRange = 7;
    UI::MuHelper::StagedConfig().bPickAncient = true;

    for (const char* theme : {"legacy", "classic", "modern"})
    {
        CAPTURE(std::string(theme));
        UI::RmlBridge::SetActiveThemeName(theme);
        mu::ui::window::CManager manager;
        mu::ui::window::CMuHelperConfigWindow win;
        REQUIRE(win.Create(&manager));
        manager.ShowInterface(mu::ui::window::INTERFACE_MUHELPER, true);
        win.SelectTab(2);
        manager.Update();
        scope.fixture.Refresh();

        Rml::ElementDocument* doc = win.GetPlacedDocument();
        REQUIRE(doc != nullptr);

        Rml::Element* pickAncient = doc->GetElementById("cb_pick_ancient");
        REQUIRE(pickAncient != nullptr);
        CHECK(pickAncient->IsClassSet("hidden"));

        // Preserved in memory even when Boss Hunt preset runs in Classic.
        win.ApplyQuickPreset(2);
        CHECK(UI::MuHelper::StagedConfig().bPickAncient);
        // Toggle ignored in Classic.
        pickAncient->Click();
        CHECK(UI::MuHelper::StagedConfig().bPickAncient);

        // Hunting range clamps at 6 while obtaining range still reaches 8.
        Rml::Element* btnHuntAdd = doc->GetElementById("btn_hunt_add");
        Rml::Element* btnPickAdd = doc->GetElementById("btn_pick_add");
        REQUIRE(btnHuntAdd != nullptr);
        REQUIRE(btnPickAdd != nullptr);
        UI::MuHelper::StagedConfig().iHuntingRange = 6;
        UI::MuHelper::StagedConfig().iObtainingRange = 7;
        btnHuntAdd->Click();
        btnPickAdd->Click();
        CHECK(UI::MuHelper::StagedConfig().iHuntingRange == 6);
        CHECK(UI::MuHelper::StagedConfig().iObtainingRange == 8);

        win.Release();
    }
}

TEST_CASE("OnHnmoToggle and OnRavenMode toggle all 13 HNMO switches and raven mode on and off [ui][muhelper]")
{
    const MUHelper::ConfigData previousStaged = UI::MuHelper::StagedConfig();
    const MUHelper::HnmoAutoPlaySettings previousHnmo = MUHelper::HnmoState().Settings();
    const MUHelper::UltimateAutoPlayPolicy previousPolicy = MUHelper::HnmoState().Policy();

    MUHelper::UltimateAutoPlayPolicy allowAll;
    allowAll.enabled = true;
    allowAll.isVip = true;
    allowAll.vipLevel = 3;
    allowAll.sparkleGuide.allowed = true;
    allowAll.extrasTown.allowed = true;
    allowAll.manaSdPotions.allowed = true;
    allowAll.jewelDeposit.allowed = true;
    allowAll.targetPriority.allowed = true;
    allowAll.patrol.allowed = true;
    allowAll.survival.allowed = true;
    allowAll.bossFocus.allowed = true;
    allowAll.presetsStats.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(allowAll);
    MUHelper::HnmoState().Settings() = MUHelper::HnmoAutoPlaySettings{};

    mu::ui::window::CMuHelperConfigWindow win;
    const auto& s = MUHelper::HnmoState().Settings();

    // When policy is disabled (before Hub/host rules arrive or pol.enabled == false),
    // advanced switches must stay off and not toggle on.
    MUHelper::UltimateAutoPlayPolicy disabledPol = allowAll;
    disabledPol.enabled = false;
    MUHelper::HnmoState().SetPolicyForTesting(disabledPol);
    win.OnHnmoToggle("use_mana");
    win.OnHnmoToggle("boss_focus");
    win.OnHnmoToggle("patrol_enabled");
    CHECK_FALSE(s.useManaPotion);
    CHECK_FALSE(s.bossFocus);
    CHECK_FALSE(s.patrolEnabled);

    MUHelper::HnmoState().SetPolicyForTesting(allowAll);
    const char* keys[] = {
        "use_mana", "use_sd", "return_out_potions", "auto_deposit_jewels",
        "prioritize_rare", "return_bag_full", "sell_junk", "boss_focus",
        "sparkle_guide", "auto_return_death", "alert_death", "alert_bag_full",
        "patrol_enabled"
    };
    const bool* ptrs[] = {
        &s.useManaPotion, &s.useSdPotion, &s.returnWhenOutOfPotions, &s.autoDepositJewels,
        &s.prioritizeRareDrops, &s.returnWhenBagFull, &s.sellJunk, &s.bossFocus,
        &s.sparkleGuide, &s.autoReturnAfterDeath, &s.alertOnDeath, &s.alertOnBagFull,
        &s.patrolEnabled
    };
    for (size_t i = 0; i < std::size(keys); ++i)
    {
        CAPTURE(std::string(keys[i]));
        CHECK_FALSE(*ptrs[i]);
        win.OnHnmoToggle(keys[i]);
        CHECK(*ptrs[i]);
        win.OnHnmoToggle(keys[i]);
        CHECK_FALSE(*ptrs[i]);
    }

    win.OnRavenMode(2);
    CHECK(UI::MuHelper::StagedConfig().iDarkRavenMode == 2);
    win.OnRavenMode(0);
    CHECK(UI::MuHelper::StagedConfig().iDarkRavenMode == 0);

    win.OnSkillSubCon(1, 2);
    CHECK((UI::MuHelper::StagedConfig().aiSkillCondition[1] & MUHelper::ON_CONDITION) != 0);

    MUHelper::HnmoState().SetPolicyForTesting(previousPolicy);
    MUHelper::HnmoState().Settings() = previousHnmo;
    UI::MuHelper::StagedConfig() = previousStaged;
}

TEST_CASE("SeasonNineClientState::CashShopEnabled returns false when server disables cashShop [ui][cashshop]")
{
    auto& cs = GameLogic::SeasonNine::ClientState();
    auto& cache = GameLogic::SeasonNine::RealmSessionCache::Instance();
    const auto previousRealm = cache.ActiveRealm();

    cs.Reset();
    cache.SwitchRealm(GameLogic::SeasonNine::RealmKey::SeasonSix, 44406);
    const std::string offJson = R"({"season":"s6","isClassic":false,"cashShop":false})";
    std::vector<std::uint8_t> pkt(5 + offJson.size(), 0);
    pkt[0] = 0xC2;
    pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
    pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
    pkt[3] = 0xF5;
    pkt[4] = 0x59;
    std::copy(offJson.begin(), offJson.end(), pkt.begin() + 5);
    REQUIRE(cs.HandlePacket(pkt.data(), static_cast<std::int32_t>(pkt.size())));
    CHECK_FALSE(cs.CashShopEnabled());

    cs.Reset();
    cache.SwitchRealm(previousRealm, 44406);
}

TEST_CASE("SeasonNineClientState parses muHelperPolicy.features.buffs from F5 59 [ui][muhelper][N82]")
{
    GameLogic::SeasonNine::ClientState().Reset();
    const std::string jsonText =
        R"({"season":"s9","isClassic":false,"muHelper":true,"muHelperPolicy":{"enabled":true,"vipLevel":0,"features":{"buffs":{"mode":2,"allowed":false,"vipRequired":true,"requiredVipLevel":1}}}})";
    std::vector<std::uint8_t> pkt(5 + jsonText.size(), 0);
    pkt[0] = 0xC2;
    pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
    pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
    pkt[3] = 0xF5;
    pkt[4] = 0x59;
    std::copy(jsonText.begin(), jsonText.end(), pkt.begin() + 5);
    REQUIRE(GameLogic::SeasonNine::ClientState().HandlePacket(pkt.data(), static_cast<std::int32_t>(pkt.size())));

    const auto& mp = GameLogic::SeasonNine::ClientState().MuHelperPolicy();
    CHECK(mp.enabled);
    CHECK(mp.buffs.mode == 2);
    CHECK_FALSE(mp.buffs.allowed);
    CHECK(mp.buffs.vipRequired);
    CHECK(mp.buffs.requiredVipLevel == 1);

    GameLogic::SeasonNine::ClientState().Reset();
    CHECK(GameLogic::SeasonNine::ClientState().MuHelperPolicy().buffs.allowed);
}

TEST_CASE("HnmoAutoPlayState F5 84/85 autoMapProgression and autoJoinEvents roundtrip and rollback [ui][muhelper]")
{
    auto& state = MUHelper::HnmoState();
    state.ResetPrefs();

    const auto query = state.BuildPrefsQueryPacket();
    REQUIRE(query.size() > 5);
    CHECK(query[0] == 0xC2);
    CHECK(query[3] == 0xF5);
    CHECK(query[4] == 0x84);
    const std::string queryBody(reinterpret_cast<const char*>(query.data() + 5), query.size() - 5);
    CHECK(queryBody.find("\"queryOnly\":true") != std::string::npos);

    auto makePrefsResponse = [](const std::string& json) {
        std::vector<std::uint8_t> pkt(5 + json.size(), 0);
        pkt[0] = 0xC2;
        pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
        pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
        pkt[3] = 0xF5;
        pkt[4] = 0x85;
        std::copy(json.begin(), json.end(), pkt.begin() + 5);
        return pkt;
    };

    const auto initial = makePrefsResponse(
        R"({"ok":true,"allowAutoMapProgression":true,"allowAutoJoinEvents":false,"autoMapProgression":false,"autoJoinEvents":false,"autoStatEnabled":true,"strPercent":50})");
    REQUIRE(state.HandlePrefsPacket(initial.data(), initial.size()));
    CHECK(state.Prefs().allowAutoMapProgression);
    CHECK_FALSE(state.Prefs().allowAutoJoinEvents);
    CHECK_FALSE(state.Prefs().autoMapProgression);
    CHECK_FALSE(state.Prefs().autoJoinEvents);
    CHECK_FALSE(state.PrefsSaveFailed());

    CHECK_FALSE(state.ToggleAutoJoinEvents(true));
    CHECK_FALSE(state.Prefs().autoJoinEvents);

    REQUIRE(state.ToggleAutoMapProgression(true));
    CHECK(state.Prefs().autoMapProgression);
    const auto save = state.BuildPrefsSavePacket();
    REQUIRE(save.size() > 5);
    CHECK(save[0] == 0xC2);
    CHECK(save[3] == 0xF5);
    CHECK(save[4] == 0x84);
    const std::string saveBody(reinterpret_cast<const char*>(save.data() + 5), save.size() - 5);
    CHECK(saveBody.find("\"autoMapProgression\":true") != std::string::npos);
    CHECK(saveBody.find("\"autoJoinEvents\":false") != std::string::npos);
    CHECK(saveBody.find("\"autoStatEnabled\":true") != std::string::npos);

    const auto failed = makePrefsResponse(
        R"({"ok":false,"error":"save_failed","allowAutoMapProgression":true,"allowAutoJoinEvents":false,"autoMapProgression":false,"autoJoinEvents":false})");
    REQUIRE(state.HandlePrefsPacket(failed.data(), failed.size()));
    CHECK_FALSE(state.Prefs().autoMapProgression);
    CHECK(state.PrefsSaveFailed());
    CHECK(state.PrefsSaveErrorCode() == "save_failed");

    const auto recovered = makePrefsResponse(
        R"({"ok":true,"allowAutoMapProgression":true,"allowAutoJoinEvents":true,"autoMapProgression":true,"autoJoinEvents":true})");
    REQUIRE(state.HandlePrefsPacket(recovered.data(), recovered.size()));
    CHECK(state.Prefs().autoMapProgression);
    CHECK(state.Prefs().autoJoinEvents);
    CHECK_FALSE(state.PrefsSaveFailed());

    state.ResetPrefs();
}

TEST_CASE("CInventoryCtrl::HasStackRoomFor detects room on existing stack when grid is full [ui][inventory]")
{
    std::vector<ITEM_ATTRIBUTE> scratchAttr;
    ITEM_ATTRIBUTE* prevAttr = ItemAttribute;
    if (ItemAttribute == nullptr)
    {
        scratchAttr.resize(MAX_ITEM);
        ItemAttribute = scratchAttr.data();
    }

    mu::ui::window::CItemMng itemMng;
    mu::ui::window::CInventoryCtrl ctrl;
    REQUIRE(ctrl.Create(STORAGE_TYPE::INVENTORY, &itemMng, nullptr, 1, 1, 12, false));

    auto& itemAttr = ItemAttribute[ITEM_POTION];
    const auto prevWidth = itemAttr.Width;
    const auto prevHeight = itemAttr.Height;
    itemAttr.Width = 1;
    itemAttr.Height = 1;

    ITEM existing{};
    existing.Type = ITEM_POTION;
    existing.Key = 1;
    existing.Level = 0;
    existing.Durability = 2;
    REQUIRE(ctrl.AddItem(0, 0, &existing));
    CHECK(ctrl.FindEmptySlot(1, 1) == -1);

    ITEM incoming{};
    incoming.Type = ITEM_POTION;
    incoming.Level = 0;
    incoming.Durability = 1;
    CHECK(ctrl.HasStackRoomFor(&incoming));

    ITEM* stored = ctrl.GetItem(0);
    REQUIRE(stored != nullptr);
    stored->Durability = 3;
    CHECK_FALSE(ctrl.HasStackRoomFor(&incoming));

    ITEM other{};
    other.Type = ITEM_SWORD;
    other.Level = 0;
    other.Durability = 1;
    CHECK_FALSE(ctrl.HasStackRoomFor(&other));

    ctrl.RemoveAllItems();
    ctrl.Release();
    itemAttr.Width = prevWidth;
    itemAttr.Height = prevHeight;
    ItemAttribute = prevAttr;
}

TEST_CASE("HnmoAutoPlayState SetStatSplit validates sum==100 and SetAutoResetStopAt enforces allowAutoReset [ui][muhelper]")
{
    auto& state = MUHelper::HnmoState();
    state.ResetPrefs();

    // Rejects sum != 100 and negative values.
    CHECK_FALSE(state.SetStatSplit(50, 20, 10, 10, 0));
    CHECK_FALSE(state.SetStatSplit(-10, 60, 20, 30, 0));
    REQUIRE(state.SetStatSplit(40, 30, 20, 10, 0));
    CHECK(state.Prefs().strPercent == 40);
    CHECK(state.Prefs().agiPercent == 30);
    CHECK(state.Prefs().vitPercent == 20);
    CHECK(state.Prefs().enePercent == 10);
    CHECK(state.Prefs().cmdPercent == 0);

    // Enforces allowAutoReset gate.
    CHECK_FALSE(state.SetAutoResetStopAt(25));
    const std::string allowJson = R"({"ok":true,"allowAutoReset":true,"autoReset":true,"autoResetStopAt":0})";
    std::vector<std::uint8_t> pkt(5 + allowJson.size(), 0);
    pkt[0] = 0xC2;
    pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
    pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
    pkt[3] = 0xF5;
    pkt[4] = 0x85;
    std::copy(allowJson.begin(), allowJson.end(), pkt.begin() + 5);
    REQUIRE(state.HandlePrefsPacket(pkt.data(), pkt.size()));
    REQUIRE(state.SetAutoResetStopAt(25));
    CHECK(state.Prefs().autoResetStopAt == 25);
    state.ResetPrefs();
}

TEST_CASE("HnmoAutoPlayState F5 84/85 offlevel 6 fields roundtrip, clamping, and omitted townTrip [ui][muhelper]")
{
    auto& state = MUHelper::HnmoState();
    state.ResetPrefs();
    state.ResetSettingsToDefaults();

    auto makePrefsResponse = [](const std::string& json) {
        std::vector<std::uint8_t> pkt(5 + json.size(), 0);
        pkt[0] = 0xC2;
        pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
        pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
        pkt[3] = 0xF5;
        pkt[4] = 0x85;
        std::copy(json.begin(), json.end(), pkt.begin() + 5);
        return pkt;
    };

    auto& s = state.Settings();
    s.retreatHpPercent = 99;
    s.autoReturnAfterDeath = true;
    s.returnWhenOutOfPotions = false;
    s.returnWhenBagFull = true;
    s.sellJunk = false;
    s.stopAfterMinutes = 2000;
    s.autoDepositJewels = true;
    s.useSdPotion = true;

    // Must not build a save packet before a C2 F5 85 reply has arrived for this character.
    CHECK(state.BuildPrefsSavePacket().empty());

    const auto initialReply = makePrefsResponse(R"({"ok":true})");
    REQUIRE(state.HandlePrefsPacket(initialReply.data(), initialReply.size()));

    const auto save = state.BuildPrefsSavePacket();
    REQUIRE(save.size() > 5);
    CHECK(save[0] == 0xC2);
    CHECK(save[3] == 0xF5);
    CHECK(save[4] == 0x84);
    const std::string saveBody(reinterpret_cast<const char*>(save.data() + 5), save.size() - 5);
    CHECK(saveBody.find("\"retreatBelowHpPercent\":95") != std::string::npos);
    CHECK(saveBody.find("\"returnAfterDeath\":true") != std::string::npos);
    // Reply omitted townTripForPotionsAndRepair and TownTrip is not dirty, so save must omit it.
    CHECK(saveBody.find("\"townTripForPotionsAndRepair\"") == std::string::npos);
    CHECK(saveBody.find("\"autoStopMinutes\":1440") != std::string::npos);
    CHECK(saveBody.find("\"jewelsToVault\":true") != std::string::npos);
    CHECK(saveBody.find("\"useSdPotion\":true") != std::string::npos);

    // Echoed response with 0/false server values must NOT overwrite player's m_settings;
    // it is recorded separately in ServerOfflevelPrefsState() with clamped ints.
    const auto cleared = makePrefsResponse(
        R"({"ok":true,"retreatBelowHpPercent":-5,"returnAfterDeath":false,"townTripForPotionsAndRepair":false,"autoStopMinutes":9999,"jewelsToVault":false,"useSdPotion":false})");
    REQUIRE(state.HandlePrefsPacket(cleared.data(), cleared.size()));
    CHECK(s.retreatHpPercent == 99);
    CHECK(s.autoReturnAfterDeath);
    CHECK_FALSE(s.returnWhenOutOfPotions);
    CHECK(s.returnWhenBagFull);
    CHECK_FALSE(s.sellJunk);
    CHECK(s.stopAfterMinutes == 2000);
    CHECK(s.autoDepositJewels);
    CHECK(s.useSdPotion);

    const auto& echoedCleared = state.ServerOfflevelPrefsState();
    CHECK(echoedCleared.received);
    CHECK(echoedCleared.retreatBelowHpPercent == 0);
    CHECK_FALSE(echoedCleared.returnAfterDeath);
    REQUIRE(echoedCleared.townTripForPotionsAndRepair.has_value());
    CHECK_FALSE(*echoedCleared.townTripForPotionsAndRepair);
    CHECK(echoedCleared.autoStopMinutes == 1440);
    CHECK_FALSE(echoedCleared.jewelsToVault);
    CHECK_FALSE(echoedCleared.useSdPotion);

    // townTripForPotionsAndRepair=true is recorded in ServerOfflevelPrefsState() without mutating m_settings.
    s.returnWhenOutOfPotions = false;
    s.returnWhenBagFull = false;
    s.sellJunk = false;
    const auto enabled = makePrefsResponse(R"({"ok":true,"townTripForPotionsAndRepair":true})");
    REQUIRE(state.HandlePrefsPacket(enabled.data(), enabled.size()));
    CHECK_FALSE(s.returnWhenOutOfPotions);
    CHECK_FALSE(s.returnWhenBagFull);
    CHECK_FALSE(s.sellJunk);
    REQUIRE(state.ServerOfflevelPrefsState().townTripForPotionsAndRepair.has_value());
    CHECK(*state.ServerOfflevelPrefsState().townTripForPotionsAndRepair);

    // Omitted townTripForPotionsAndRepair sets std::nullopt in ServerOfflevelPrefsState()
    // and preserves player's m_settings.
    const auto omitted = makePrefsResponse(R"({"ok":true,"retreatBelowHpPercent":30,"autoStopMinutes":120})");
    REQUIRE(state.HandlePrefsPacket(omitted.data(), omitted.size()));
    CHECK(s.retreatHpPercent == 99);
    CHECK(s.stopAfterMinutes == 2000);
    CHECK(state.ServerOfflevelPrefsState().retreatBelowHpPercent == 30);
    CHECK(state.ServerOfflevelPrefsState().autoStopMinutes == 120);
    CHECK_FALSE(state.ServerOfflevelPrefsState().townTripForPotionsAndRepair.has_value());

    // Character A receives a C2 F5 85 reply and has non-default switches.
    s.returnWhenBagFull = true;
    CHECK(state.ServerOfflevelPrefsState().received);
    CHECK(state.Settings().autoDepositJewels);
    CHECK(state.Settings().useSdPotion);
    CHECK(state.Settings().retreatHpPercent == 99);
    CHECK(state.Settings().autoReturnAfterDeath);
    CHECK(state.Settings().returnWhenBagFull);
    CHECK(state.Settings().stopAfterMinutes == 2000);

    // Entering with character B calls ResetPrefs(): must clear received flag,
    // prevent building a save packet, and reset both m_prefs and m_settings
    // switches to defaults until character B's own C2 F5 85 reply arrives.
    state.ResetPrefs();
    CHECK_FALSE(state.ServerOfflevelPrefsState().received);
    CHECK(state.BuildPrefsSavePacket().empty());
    CHECK_FALSE(state.Settings().autoDepositJewels);
    CHECK_FALSE(state.Settings().useSdPotion);
    CHECK(state.Settings().retreatHpPercent == 0);
    CHECK_FALSE(state.Settings().autoReturnAfterDeath);
    CHECK_FALSE(state.Settings().returnWhenBagFull);
    CHECK_FALSE(state.Settings().returnWhenOutOfPotions);
    CHECK_FALSE(state.Settings().sellJunk);
    CHECK(state.Settings().stopAfterMinutes == 0);
    CHECK_FALSE(state.Prefs().autoReset);
    CHECK_FALSE(state.Prefs().afkSummary);
    CHECK_FALSE(state.Prefs().autoStatEnabled);
    CHECK_FALSE(state.Prefs().antiPkRetreat);
    CHECK_FALSE(state.Prefs().autoMapProgression);
    CHECK_FALSE(state.Prefs().autoJoinEvents);

    // Once character B's own C2 F5 85 reply arrives, saving is allowed again
    // and reflects B's defaults instead of A's switches.
    const auto charBReply = makePrefsResponse(R"({"ok":true})");
    REQUIRE(state.HandlePrefsPacket(charBReply.data(), charBReply.size()));
    CHECK(state.ServerOfflevelPrefsState().received);
    const auto charBSave = state.BuildPrefsSavePacket();
    REQUIRE(charBSave.size() > 5);
    const std::string charBSaveBody(reinterpret_cast<const char*>(charBSave.data() + 5), charBSave.size() - 5);
    CHECK(charBSaveBody.find("\"retreatBelowHpPercent\":0") != std::string::npos);
    CHECK(charBSaveBody.find("\"returnAfterDeath\":false") != std::string::npos);
    CHECK(charBSaveBody.find("\"townTripForPotionsAndRepair\"") == std::string::npos);
    CHECK(charBSaveBody.find("\"autoStopMinutes\":0") != std::string::npos);
    CHECK(charBSaveBody.find("\"jewelsToVault\":false") != std::string::npos);
    CHECK(charBSaveBody.find("\"useSdPotion\":false") != std::string::npos);

    state.ResetPrefs();
}

TEST_CASE("HnmoAutoPlayState first C2 F5 85 reply fills 6 offlevel fields, echoes leave them untouched, dirty edits win, and extras persist per character [ui][muhelper]")
{
    auto& state = MUHelper::HnmoState();
    state.ResetPrefs();

    auto makePrefsResponse = [](const std::string& json) {
        std::vector<std::uint8_t> pkt(5 + json.size(), 0);
        pkt[0] = 0xC2;
        pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
        pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
        pkt[3] = 0xF5;
        pkt[4] = 0x85;
        std::copy(json.begin(), json.end(), pkt.begin() + 5);
        return pkt;
    };

    // 1. Character B has all 6 saved ON/non-zero on server -> ResetPrefs -> first C2 F5 85 reply
    //    -> BuildPrefsSavePacket sends the exact same 6 (jewels to vault stays ON!).
    const auto charBServerReply = makePrefsResponse(
        R"({"ok":true,"retreatBelowHpPercent":35,"returnAfterDeath":true,"townTripForPotionsAndRepair":true,"autoStopMinutes":180,"jewelsToVault":true,"useSdPotion":true})");
    REQUIRE(state.HandlePrefsPacket(charBServerReply.data(), charBServerReply.size()));

    CHECK(state.Settings().retreatHpPercent == 35);
    CHECK(state.Settings().autoReturnAfterDeath);
    CHECK(state.Settings().returnWhenOutOfPotions);
    CHECK(state.Settings().returnWhenBagFull);
    CHECK(state.Settings().sellJunk);
    CHECK(state.Settings().stopAfterMinutes == 180);
    CHECK(state.Settings().autoDepositJewels);
    CHECK(state.Settings().useSdPotion);

    const auto saveB = state.BuildPrefsSavePacket();
    REQUIRE(saveB.size() > 5);
    const std::string saveBBody(reinterpret_cast<const char*>(saveB.data() + 5), saveB.size() - 5);
    CHECK(saveBBody.find("\"retreatBelowHpPercent\":35") != std::string::npos);
    CHECK(saveBBody.find("\"returnAfterDeath\":true") != std::string::npos);
    CHECK(saveBBody.find("\"townTripForPotionsAndRepair\":true") != std::string::npos);
    CHECK(saveBBody.find("\"autoStopMinutes\":180") != std::string::npos);
    CHECK(saveBBody.find("\"jewelsToVault\":true") != std::string::npos);
    CHECK(saveBBody.find("\"useSdPotion\":true") != std::string::npos);

    // 2. Second C2 F5 85 echo with different values changes NOTHING in m_settings.
    const auto secondEcho = makePrefsResponse(
        R"({"ok":true,"retreatBelowHpPercent":10,"returnAfterDeath":false,"townTripForPotionsAndRepair":false,"autoStopMinutes":0,"jewelsToVault":false,"useSdPotion":false})");
    REQUIRE(state.HandlePrefsPacket(secondEcho.data(), secondEcho.size()));
    CHECK(state.Settings().retreatHpPercent == 35);
    CHECK(state.Settings().autoReturnAfterDeath);
    CHECK(state.Settings().returnWhenOutOfPotions);
    CHECK(state.Settings().returnWhenBagFull);
    CHECK(state.Settings().sellJunk);
    CHECK(state.Settings().stopAfterMinutes == 180);
    CHECK(state.Settings().autoDepositJewels);
    CHECK(state.Settings().useSdPotion);

    // 3. Player edits useSdPotion before first reply -> first reply preserves player's useSdPotion
    //    while applying the other 5.
    state.ResetPrefs();
    state.Settings().useSdPotion = false;
    state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::UseSdPotion);
    REQUIRE(state.HandlePrefsPacket(charBServerReply.data(), charBServerReply.size()));
    CHECK(state.Settings().retreatHpPercent == 35);
    CHECK(state.Settings().autoReturnAfterDeath);
    CHECK(state.Settings().returnWhenOutOfPotions);
    CHECK(state.Settings().returnWhenBagFull);
    CHECK(state.Settings().sellJunk);
    CHECK(state.Settings().stopAfterMinutes == 180);
    CHECK(state.Settings().autoDepositJewels);
    CHECK_FALSE(state.Settings().useSdPotion);

    // 4. A -> B -> A via SaveExtrasToFile / LoadExtrasFromFile gives A's extras back,
    //    and ResetPrefs() resets session stats.
    const std::filesystem::path tempDir = std::filesystem::temp_directory_path() / "hnmo_autoplay_extras_test";
    std::filesystem::remove_all(tempDir);
    std::filesystem::create_directories(tempDir);
    const std::filesystem::path pathA = tempDir / "charA.json";
    const std::filesystem::path pathB = tempDir / "charB.json";

    state.ResetPrefs();
    state.SetCharacterIdentity("s9", "CharA");
    state.Settings().manaPotionsToBuy = 42;
    state.Settings().potionsToBuy = 77;
    state.Settings().targetPriority = MUHelper::TargetPriority::LowestHp;
    state.AddPatrolSpot(0, 125, 130);
    state.Settings().alertOnDeath = true;
    state.Settings().bossFocus = true;
    state.Settings().preset = MUHelper::UltimatePreset::BossHunt;
    state.Stats().kills = 123;
    state.Stats().zenGained = 50000;
    REQUIRE(state.SaveExtrasToFile(pathA));

    // Switch to B: ResetPrefs clears session stats and settings.
    state.ResetPrefs();
    CHECK(state.Stats().kills == 0);
    CHECK(state.Stats().zenGained == 0);
    state.SetCharacterIdentity("s9", "CharB");
    state.Settings().manaPotionsToBuy = 5;
    state.Settings().bossFocus = false;
    REQUIRE(state.SaveExtrasToFile(pathB));

    // Switch back to A and load A's extras.
    state.ResetPrefs();
    state.SetCharacterIdentity("s9", "CharA");
    REQUIRE(state.LoadExtrasFromFile(pathA));
    CHECK(state.Settings().manaPotionsToBuy == 42);
    CHECK(state.Settings().potionsToBuy == 77);
    CHECK(state.Settings().targetPriority == MUHelper::TargetPriority::LowestHp);
    REQUIRE(state.Settings().patrolSpots.size() == 1);
    CHECK(state.Settings().patrolSpots[0].map == 0);
    CHECK(state.Settings().patrolSpots[0].x == 125);
    CHECK(state.Settings().patrolSpots[0].y == 130);
    CHECK(state.Settings().alertOnDeath);
    CHECK(state.Settings().bossFocus);
    CHECK(state.Settings().preset == MUHelper::UltimatePreset::BossHunt);

    std::filesystem::remove_all(tempDir);
    state.ResetPrefs();
}

TEST_CASE("HnmoAutoPlayState omits unset townTrip until dirty and uses distinct hex-encoded identity-checked extras files [ui][muhelper]")
{
    auto& state = MUHelper::HnmoState();
    state.ResetPrefs();

    auto makePrefsResponse = [](const std::string& json) {
        std::vector<std::uint8_t> pkt(5 + json.size(), 0);
        pkt[0] = 0xC2;
        pkt[1] = static_cast<std::uint8_t>((pkt.size() >> 8) & 0xFF);
        pkt[2] = static_cast<std::uint8_t>(pkt.size() & 0xFF);
        pkt[3] = 0xF5;
        pkt[4] = 0x85;
        std::copy(json.begin(), json.end(), pkt.begin() + 5);
        return pkt;
    };

    // 1. Reply without townTripForPotionsAndRepair, then toggle Auto reset -> save packet omits townTripForPotionsAndRepair.
    const auto replyNoTown = makePrefsResponse(R"({"ok":true,"allowAutoReset":true,"autoReset":false})");
    REQUIRE(state.HandlePrefsPacket(replyNoTown.data(), replyNoTown.size()));
    REQUIRE(state.ToggleAutoReset(true));
    const auto saveNoTown = state.BuildPrefsSavePacket();
    REQUIRE(saveNoTown.size() > 5);
    const std::string saveNoTownBody(reinterpret_cast<const char*>(saveNoTown.data() + 5), saveNoTown.size() - 5);
    CHECK(saveNoTownBody.find("\"autoReset\":true") != std::string::npos);
    CHECK(saveNoTownBody.find("\"townTripForPotionsAndRepair\"") == std::string::npos);

    // 2. Touch the town row -> save packet includes townTripForPotionsAndRepair.
    state.Settings().returnWhenBagFull = true;
    state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::TownTrip);
    const auto saveWithTown = state.BuildPrefsSavePacket();
    REQUIRE(saveWithTown.size() > 5);
    const std::string saveWithTownBody(reinterpret_cast<const char*>(saveWithTown.data() + 5), saveWithTown.size() - 5);
    CHECK(saveWithTownBody.find("\"townTripForPotionsAndRepair\":true") != std::string::npos);

    // 3. Pending save flag is set when dirty edits happened before the first reply.
    state.ResetPrefs();
    state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::UseSdPotion);
    REQUIRE(state.HandlePrefsPacket(replyNoTown.data(), replyNoTown.size()));
    CHECK(state.NeedsPendingSaveAfterFirstReply());
    state.ClearPendingSaveAfterFirstReply();
    CHECK_FALSE(state.NeedsPendingSaveAfterFirstReply());

    // 4. Names A# vs A$ and Hero vs hero get distinct ExtrasFilePath() values; different servers too.
    state.SetCharacterIdentity("s9", "A#", "srv1.example");
    const std::filesystem::path pathHash = state.ExtrasFilePath();
    state.SetCharacterIdentity("s9", "A$", "srv1.example");
    const std::filesystem::path pathDollar = state.ExtrasFilePath();
    if (!pathHash.empty() || !pathDollar.empty())
    {
        CHECK(pathHash != pathDollar);
    }

    state.SetCharacterIdentity("s9", "Hero", "srv1.example");
    const std::filesystem::path pathUpper = state.ExtrasFilePath();
    state.SetCharacterIdentity("s9", "hero", "srv1.example");
    const std::filesystem::path pathLower = state.ExtrasFilePath();
    if (!pathUpper.empty() || !pathLower.empty())
    {
        CHECK(pathUpper != pathLower);
    }

    state.SetCharacterIdentity("s9", "Hero", "srv2.example");
    const std::filesystem::path pathOtherServer = state.ExtrasFilePath();
    if (!pathUpper.empty() || !pathOtherServer.empty())
    {
        CHECK(pathUpper != pathOtherServer);
    }

    // 5. Loading extras belonging to another character/season/server is refused without mutating m_settings.
    state.ResetPrefs();
    state.SetCharacterIdentity("s9", "CharA", "srv1.example");
    state.Settings().manaPotionsToBuy = 77;
    state.Settings().potionsToBuy = 33;
    const std::string jsonCharA = state.SerializeExtrasJson();

    state.ResetPrefs();
    state.SetCharacterIdentity("s9", "CharB", "srv1.example");
    state.Settings().manaPotionsToBuy = 11;
    CHECK_FALSE(state.ApplyExtrasJson(jsonCharA));
    CHECK(state.Settings().manaPotionsToBuy == 11);

    state.SetCharacterIdentity("s6", "CharA", "srv1.example");
    CHECK_FALSE(state.ApplyExtrasJson(jsonCharA));
    CHECK(state.Settings().manaPotionsToBuy == 11);

    state.SetCharacterIdentity("s9", "CharA", "srv2.example");
    CHECK_FALSE(state.ApplyExtrasJson(jsonCharA));
    CHECK(state.Settings().manaPotionsToBuy == 11);

    state.SetCharacterIdentity("s9", "CharA", "srv1.example");
    REQUIRE(state.ApplyExtrasJson(jsonCharA));
    CHECK(state.Settings().manaPotionsToBuy == 77);
    CHECK(state.Settings().potionsToBuy == 33);

    state.ResetPrefs();
}

TEST_CASE("HnmoAutoPlayState SaveExtrasToFile and LoadExtrasFromFile roundtrip under Unicode folder path [ui][muhelper]")
{
    auto& state = MUHelper::HnmoState();
    state.ResetPrefs();

    const std::filesystem::path baseTemp = std::filesystem::temp_directory_path() / "hnmo_unicode_extras_test";
    const std::filesystem::path unicodeDir = baseTemp / std::filesystem::path(u"Nguy\u1EC5n");
    const std::filesystem::path filePath = unicodeDir / "charA.json";

    std::error_code ec;
    std::filesystem::remove_all(baseTemp, ec);

    state.SetCharacterIdentity("s9", "CharA", "srv1.example");
    state.Settings().manaPotionsToBuy = 64;
    state.Settings().potionsToBuy = 88;
    state.Settings().bossFocus = true;
    state.Settings().targetPriority = MUHelper::TargetPriority::AggroFirst;
    REQUIRE(state.SaveExtrasToFile(filePath));

    state.ResetPrefs();
    state.SetCharacterIdentity("s9", "CharA", "srv1.example");
    REQUIRE(state.LoadExtrasFromFile(filePath));
    CHECK(state.Settings().manaPotionsToBuy == 64);
    CHECK(state.Settings().potionsToBuy == 88);
    CHECK(state.Settings().bossFocus);
    CHECK(state.Settings().targetPriority == MUHelper::TargetPriority::AggroFirst);

    std::filesystem::remove_all(baseTemp, ec);
    state.ResetPrefs();
}
