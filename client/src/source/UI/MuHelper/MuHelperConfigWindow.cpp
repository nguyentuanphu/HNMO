#include "stdafx.h"
#include "UI/MuHelper/MuHelperConfigWindow.h"

#include "Character/CharacterManager.h"
#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "Data/GameData/ItemData/ItemStructs.h"
#include "GameLogic/Maps/MapManager.h"
#include "I18N/All.h"
#include "MUHelper/MuHelper.h"
#include "MUHelper/MuHelperHnmoState.h"
#include "Network/Server/WSclient.h"
#include "Render/RmlUi/RmlUiRuntime.h"
#include "UI/Core/WindowGeometry.h"
#include "UI/Core/WindowManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/MuHelper/MuHelperDetailWindow.h"
#include "UI/MuHelper/MuHelperSkillPicker.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlNumericInputFilter.h"
#include "UI/RmlBridge/RmlPointer.h"
#include "UI/RmlBridge/RmlWindowClose.h"
#include "UI/RmlBridge/RmlNativeTextSize.h"
#include "UI/RmlBridge/RmlTheme.h"

#include <RmlUi/Core/Context.h>
#include <RmlUi/Core/Element.h>
#include <RmlUi/Core/ElementDocument.h>
#include <RmlUi/Core/Event.h>

#include <algorithm>
#include <string>

using namespace mu::ui::window;
using namespace MUHelper;

namespace
{
    constexpr int MaxHuntingRange = 6;
    constexpr int MaxObtainingRange = 8;

    constexpr const char* NumberFieldIds[] = { "distance_time", "skill2_delay", "skill3_delay" };

    // The extra-item list's own reference rect (mu_helper_config.rcss). The wheel is only claimed
    // over it, as native's list did -- elsewhere over the panel it still reaches the camera.

    Rml::String Narrow(const wchar_t* text) { return StringUtils::WideToNarrow(text); }

    bool IsVietnamese()
    {
        const std::wstring lang = GameConfig::GetInstance().GetLanguageSelection();
        return lang.rfind(L"Vie", 0) == 0 || lang.rfind(L"vi", 0) == 0 || lang.rfind(L"Vi", 0) == 0;
    }

    Rml::String Tx(const char* en, const char* vi)
    {
        return IsVietnamese() ? vi : en;
    }

    Rml::String FormatDuration(uint64_t ms)
    {
        const uint64_t totalSec = ms / 1000;
        const uint64_t h = totalSec / 3600;
        const uint64_t m = (totalSec % 3600) / 60;
        const uint64_t s = totalSec % 60;
        char buf[32];
        std::snprintf(buf, sizeof(buf), "%02llu:%02llu:%02llu",
            static_cast<unsigned long long>(h),
            static_cast<unsigned long long>(m),
            static_cast<unsigned long long>(s));
        return buf;
    }

    int BaseClass()
    {
        return Hero ? gCharacterManager.GetBaseClass(Hero->Class) : -1;
    }

    void SetConditionMode(uint32_t& bits, bool timer, bool enable)
    {
        // Timer and condition exclude each other; either click clears the other first, as native.
        bits &= timer ? ~static_cast<uint32_t>(ON_CONDITION) : ~static_cast<uint32_t>(ON_TIMER);
        const uint32_t flag = timer ? static_cast<uint32_t>(ON_TIMER) : static_cast<uint32_t>(ON_CONDITION);
        bits = enable ? (bits | flag) : (bits & ~flag);
    }
}

CMuHelperConfigWindow::CMuHelperConfigWindow()
{
    m_aiSelectedSkills.fill(-1);
}

CMuHelperConfigWindow::~CMuHelperConfigWindow()
{
    Release();
}

bool CMuHelperConfigWindow::Create(CManager* pNewUIMng)
{
    if (pNewUIMng == nullptr)
        return false;

    m_pNewUIMng = pNewUIMng;
    m_pNewUIMng->AddUIObj(INTERFACE_MUHELPER, this);

    BuildRmlUi();

    const ConfigData& config = UI::MuHelper::StagedConfig();
    MuHelperConfigRmlModel& model = m_RmlView.GetModel();
    model.distanceTime = std::to_string(config.iMaxSecondsAway);
    model.skill2Delay = std::to_string(config.aiSkillInterval[1]);
    model.skill3Delay = std::to_string(config.aiSkillInterval[2]);

    Show(false);

    return true;
}

void CMuHelperConfigWindow::Release()
{
    m_RmlView.Release();

    if (m_pNewUIMng)
    {
        m_pNewUIMng->RemoveUIObj(this);
        m_pNewUIMng = nullptr;
    }
}

void CMuHelperConfigWindow::Show(bool bShow)
{
    if (!bShow)
    {
        // A focused field in a hidden document would keep every window's key handling suspended
        // (RmlUiRuntime::IsTextInputActive()), so release it on every way out.
        BlurFocusedField();

        if (g_pMuHelperDetail)
            g_pMuHelperDetail->Show(false);
        if (g_pMuHelperSkillPicker)
            g_pMuHelperSkillPicker->Show(false);
    }

    CObject::Show(bShow);
}

void CMuHelperConfigWindow::BlurFocusedField()
{
    if (!m_RmlView.Document() || !RmlUiRuntime::Instance().IsCreated())
        return;

    Rml::Element* focused = RmlUiRuntime::Instance().GetContext()->GetFocusElement();
    if (focused != nullptr && focused->GetOwnerDocument() == m_RmlView.Document())
        focused->Blur();
}

bool CMuHelperConfigWindow::UpdateMouseEvent()
{
    Rml::ElementDocument* document = m_RmlView.Document();
    if (!UI::RmlBridge::IsPointerOver(document))
        return true;

    // The wheel scrolls the extra-item list, not the camera.
    if (m_iCurrentOpenTab == 1 && UI::RmlBridge::IsPointerOver(document->GetElementById("extra_list")))
        MouseWheel = 0;

    return false;
}

bool CMuHelperConfigWindow::UpdateKeyEvent()
{
    if (IsVisible() && IsPress(VK_ESCAPE))
    {
        g_pNewUISystem->Hide(INTERFACE_MUHELPER);
        g_pNewUISystem->Hide(INTERFACE_MUHELPER_SKILL_LIST);
        return false;
    }
    return true;
}

bool CMuHelperConfigWindow::Update()
{
    SyncRmlModel();
    return true;
}

bool CMuHelperConfigWindow::Render()
{
    // Nothing native left. Kept because CObject requires the override.
    return true;
}

float CMuHelperConfigWindow::GetLayerDepth()
{
    return 3.4f;
}

float CMuHelperConfigWindow::GetKeyEventOrder()
{
    return 3.4f;
}

void CMuHelperConfigWindow::SelectTab(int tab)
{
    if (tab < 0 || tab > 4 || tab == m_iCurrentOpenTab)
        return;

    // A field on the tab being left would stay focused while hidden.
    BlurFocusedField();
    m_iCurrentOpenTab = tab;
    if (tab >= 3 && SocketClient && SocketClient->ToGameServer())
        SocketClient->ToGameServer()->SendHnmoUltimateAutoPlayRequest();
}

void CMuHelperConfigWindow::OnHnmoToggle(const Rml::String& key)
{
    auto& state = MUHelper::HnmoState();
    const auto& p = state.Policy();
    auto& s = state.Settings();

    if (key == "return_bag_full" && p.enabled && p.extrasTown.allowed) s.returnWhenBagFull = !s.returnWhenBagFull;
    else if (key == "return_out_potions" && p.enabled && p.extrasTown.allowed) s.returnWhenOutOfPotions = !s.returnWhenOutOfPotions;
    else if (key == "sell_junk" && p.enabled && p.extrasTown.allowed) s.sellJunk = !s.sellJunk;
    else if (key == "alert_death") s.alertOnDeath = !s.alertOnDeath;
    else if (key == "alert_bag_full") s.alertOnBagFull = !s.alertOnBagFull;
    else if (key == "use_mana" && p.enabled && p.manaSdPotions.allowed) s.useManaPotion = !s.useManaPotion;
    else if (key == "use_sd" && p.enabled && p.manaSdPotions.allowed) s.useSdPotion = !s.useSdPotion;
    else if (key == "auto_return_death" && p.enabled && p.survival.allowed) s.autoReturnAfterDeath = !s.autoReturnAfterDeath;
    else if (key == "show_hud") s.showUltimateHud = !s.showUltimateHud;
    else if (key == "sparkle_guide" && p.enabled && p.sparkleGuide.allowed) s.sparkleGuide = !s.sparkleGuide;
    else if (key == "boss_focus" && p.enabled && p.bossFocus.allowed) s.bossFocus = !s.bossFocus;
    else if (key == "prioritize_rare" && p.enabled && p.targetPriority.allowed) s.prioritizeRareDrops = !s.prioritizeRareDrops;
    else if (key == "auto_deposit_jewels" && p.enabled && p.jewelDeposit.allowed) s.autoDepositJewels = !s.autoDepositJewels;
    else if (key == "patrol_enabled" && p.enabled && p.patrol.allowed) s.patrolEnabled = !s.patrolEnabled;
    s.preset = MUHelper::UltimatePreset::Custom;
}

void CMuHelperConfigWindow::OnHnmoAction(const Rml::String& key)
{
    auto& state = MUHelper::HnmoState();
    const auto& p = state.Policy();
    if (key == "go_town" && p.enabled && p.extrasTown.allowed)
    {
        state.SetOnTrip(true, "Town");
    }
    else if (key == "cycle_target_priority" && p.enabled && p.targetPriority.allowed)
    {
        state.CycleTargetPriority();
    }
    else if (key == "add_spot" && p.enabled && p.patrol.allowed)
    {
        const int x = Hero ? Hero->PositionX : 0;
        const int y = Hero ? Hero->PositionY : 0;
        state.AddPatrolSpot(gMapManager.WorldActive, x, y);
    }
    else if (key == "clear_spots" && p.enabled && p.patrol.allowed)
    {
        state.ClearPatrolSpots();
    }
    else if (key == "reset_stats")
    {
        state.ResetStats();
    }
    else if (key == "autopick_skills")
    {
        for (int i = 0; i < MAX_SKILLS; ++i)
        {
            if (CharacterAttribute && CharacterAttribute->Skill[i] > 0)
            {
                m_aiSelectedSkills[0] = CharacterAttribute->Skill[i];
                UI::MuHelper::StagedConfig().aiSkill[0] = m_aiSelectedSkills[0];
                break;
            }
        }
    }
}

void CMuHelperConfigWindow::OnToggle(const Rml::String& key)
{
    ConfigData& c = UI::MuHelper::StagedConfig();
    auto flip = [](bool& value) { value = !value; };

    if (key == "potion") flip(c.bUseHealPotion);
    else if (key == "long_distance") flip(c.bLongRangeCounterAttack);
    else if (key == "orig_position") flip(c.bReturnToOriginalPosition);
    else if (key == "skill2_delay" || key == "skill3_delay"
             || key == "skill2_condition" || key == "skill3_condition")
    {
        const int index = (key == "skill2_delay" || key == "skill2_condition") ? 1 : 2;
        const bool timer = (key == "skill2_delay" || key == "skill3_delay");
        uint32_t& bits = c.aiSkillCondition[index];
        const bool enable = !(bits & (timer ? ON_TIMER : ON_CONDITION));

        SetConditionMode(bits, timer, enable);

        // Choosing a timer, or dropping the condition, closes the condition's detail page.
        if (timer == enable)
            g_pNewUISystem->Hide(INTERFACE_MUHELPER_EXT);
        // A condition needs both of its groups set or the skill never fires.
        if (!timer && enable)
            UI::MuHelper::EnsureConditionDefaults(bits);
    }
    else if (key == "combo")
    {
        if (!c.bUseCombo && (m_aiSelectedSkills[0] <= 0 || m_aiSelectedSkills[1] <= 0 || m_aiSelectedSkills[2] <= 0))
        {
            g_pSystemLogBox->AddText(I18N::Game::InOrderToUseComboSkill, TYPE_ERROR_MESSAGE);
            return;
        }
        flip(c.bUseCombo);
    }
    else if (key == "fallback") flip(c.bFallbackBasicAttack);
    else if (key == "buff_duration") flip(c.bBuffDuration);
    else if (key == "use_pet") flip(c.bUseDarkRaven);
    else if (key == "party") flip(c.bSupportParty);
    else if (key == "auto_heal") flip(c.bAutoHeal);
    else if (key == "drain_life") flip(c.bUseDrainLife);
    else if (key == "repair") flip(c.bRepairItem);
    // All-items and selected-items exclude each other. Native only unticked the other box on screen
    // and left its setting on, so both could be saved as set; both are cleared here.
    else if (key == "pick_all")
    {
        flip(c.bPickAllItems);
        if (c.bPickAllItems)
            c.bPickSelectItems = false;
    }
    else if (key == "pick_selected")
    {
        flip(c.bPickSelectItems);
        if (c.bPickSelectItems)
            c.bPickAllItems = false;
    }
    else if (key == "pick_jewel") flip(c.bPickJewel);
    else if (key == "pick_ancient") flip(c.bPickAncient);
    else if (key == "pick_zen") flip(c.bPickZen);
    else if (key == "pick_excellent") flip(c.bPickExcellent);
    else if (key == "pick_extra") flip(c.bPickExtraItems);
    else if (key == "auto_friend") flip(c.bAutoAcceptFriend);
    else if (key == "auto_guild") flip(c.bAutoAcceptGuild);
    else if (key == "auto_defend") flip(c.bUseSelfDefense);
}

void CMuHelperConfigWindow::OnButton(const Rml::String& key)
{
    ConfigData& c = UI::MuHelper::StagedConfig();
    const UI::MuHelper::ClassFeatures features = UI::MuHelper::ResolveClassFeatures(BaseClass());

    if (key == "hunt_add") c.iHuntingRange = std::min(c.iHuntingRange + 1, MaxHuntingRange);
    else if (key == "hunt_minus") c.iHuntingRange = std::max(c.iHuntingRange - 1, 0);
    else if (key == "pick_add") c.iObtainingRange = std::min(c.iObtainingRange + 1, MaxObtainingRange);
    else if (key == "pick_minus") c.iObtainingRange = std::max(c.iObtainingRange - 1, 1);
    else if (key == "add_item") AddExtraItem();
    else if (key == "delete_item") RemoveExtraItem();
    else if (key == "skill2_setting" || key == "skill3_setting")
    {
        // Opening a skill's condition page also switches that skill to "on condition".
        const bool second = (key == "skill2_setting");
        SetConditionMode(c.aiSkillCondition[second ? 1 : 2], false, true);
        if (g_pMuHelperDetail)
            g_pMuHelperDetail->Toggle(second ? SUB_PAGE_SKILL2_CONFIG : SUB_PAGE_SKILL3_CONFIG);
    }
    else if (key == "potion_setting")
    {
        if (g_pMuHelperDetail)
            g_pMuHelperDetail->Toggle(features.potionPage);
    }
    else if (key == "party_setting")
    {
        if (g_pMuHelperDetail && features.party)
            g_pMuHelperDetail->Toggle(features.partyPage);
    }
    else if (key == "save")
    {
        SaveConfig();
        g_pNewUISystem->Hide(INTERFACE_MUHELPER);
    }
    else if (key == "init") InitConfig();
    else if (key == "close") g_pNewUISystem->Hide(INTERFACE_MUHELPER);
}

void CMuHelperConfigWindow::OnSlotClick(int slot)
{
    if (slot < 0 || slot >= SkillSlotCount || g_pMuHelperSkillPicker == nullptr)
        return;

    const int prevSlot = m_iSelectedSkillSlot;
    const bool pickerWasOpen = g_pNewUISystem->IsVisible(INTERFACE_MUHELPER_SKILL_LIST);
    m_iSelectedSkillSlot = slot;

    if (slot < 3)
        g_pMuHelperSkillPicker->FilterByAttackSkills();
    else
        g_pMuHelperSkillPicker->FilterByBuffSkills();

    // A second click on the same slot closes the picker.
    if (slot == prevSlot && pickerWasOpen)
        g_pNewUISystem->Hide(INTERFACE_MUHELPER_SKILL_LIST);
    else
        g_pNewUISystem->Show(INTERFACE_MUHELPER_SKILL_LIST);
}

void CMuHelperConfigWindow::OnSlotClear(int slot)
{
    if (slot < 0 || slot >= SkillSlotCount)
        return;

    m_aiSelectedSkills[slot] = -1;
    ClearCombo();
}

void CMuHelperConfigWindow::ClearCombo()
{
    UI::MuHelper::StagedConfig().bUseCombo = false;
}

void CMuHelperConfigWindow::AssignSkill(int iSkill)
{
    if (m_iSelectedSkillSlot < 0 || m_iSelectedSkillSlot >= SkillSlotCount)
        return;

    ConfigData& c = UI::MuHelper::StagedConfig();

    if (!IsSkillAssigned(iSkill))
    {
        m_aiSelectedSkills[m_iSelectedSkillSlot] = iSkill;
        if (m_iSelectedSkillSlot < 3)
            c.aiSkill[m_iSelectedSkillSlot] = iSkill;
        else
            c.aiBuff[m_iSelectedSkillSlot - 3] = iSkill;
    }
    else
    {
        // Already in another slot: move it here.
        m_aiSelectedSkills[GetSkillIndex(iSkill)] = -1;
        m_aiSelectedSkills[m_iSelectedSkillSlot] = iSkill;
        ClearCombo();
    }
}

bool CMuHelperConfigWindow::IsSkillAssigned(int iSkill) const
{
    return std::find(m_aiSelectedSkills.begin(), m_aiSelectedSkills.end(), iSkill) != m_aiSelectedSkills.end();
}

int CMuHelperConfigWindow::GetSkillIndex(int iSkill) const
{
    const auto it = std::find(m_aiSelectedSkills.begin(), m_aiSelectedSkills.end(), iSkill);
    return it != m_aiSelectedSkills.end() ? static_cast<int>(std::distance(m_aiSelectedSkills.begin(), it)) : -1;
}

void CMuHelperConfigWindow::AddExtraItem()
{
    MuHelperConfigRmlModel& model = m_RmlView.GetModel();
    if (model.itemName.empty())
        return;

    const std::wstring name = StringUtils::NarrowToWide(model.itemName);
    UI::MuHelper::StagedConfig().aExtraItems.insert(name);
    m_selectedExtraItem = model.itemName;

    model.itemName.clear();
    m_RmlView.MarkDirty("item_name");
    m_bExtraItemsDirty = true;

    BlurFocusedField();
}

void CMuHelperConfigWindow::RemoveExtraItem()
{
    if (m_selectedExtraItem.empty())
        return;

    ConfigData& c = UI::MuHelper::StagedConfig();
    const std::wstring name = StringUtils::NarrowToWide(m_selectedExtraItem);

    // The entry after it takes the selection, as native's list did.
    auto it = c.aExtraItems.find(name);
    if (it == c.aExtraItems.end())
        return;
    auto next = c.aExtraItems.erase(it);
    m_selectedExtraItem = next != c.aExtraItems.end() ? StringUtils::WideToNarrow(next->c_str()) : Rml::String();

    m_bExtraItemsDirty = true;
}

void CMuHelperConfigWindow::LoadSavedConfig(const ConfigData& config)
{
    UI::MuHelper::StagedConfig() = config;
    ApplyConfig();
}

void CMuHelperConfigWindow::ApplyConfig()
{
    const ConfigData& c = UI::MuHelper::StagedConfig();

    g_MuHelper.Load(c);

    if (g_pMuHelperDetail)
        g_pMuHelperDetail->ApplySavedConfig();

    for (int i = 0; i < 3; ++i)
    {
        m_aiSelectedSkills[i] = c.aiSkill[i] ? c.aiSkill[i] : -1;
        m_aiSelectedSkills[3 + i] = c.aiBuff[i] ? c.aiBuff[i] : -1;
    }

    MuHelperConfigRmlModel& model = m_RmlView.GetModel();
    model.distanceTime = std::to_string(c.iMaxSecondsAway);
    model.skill2Delay = std::to_string(c.aiSkillInterval[1]);
    model.skill3Delay = std::to_string(c.aiSkillInterval[2]);
    m_RmlView.MarkDirty("distance_time");
    m_RmlView.MarkDirty("skill2_delay");
    m_RmlView.MarkDirty("skill3_delay");

    m_bExtraItemsDirty = true;
}

void CMuHelperConfigWindow::Reset()
{
    ConfigData& c = UI::MuHelper::StagedConfig();

    c.iHuntingRange = 6;

    c.iMaxSecondsAway = 10;
    c.bLongRangeCounterAttack = false;
    c.bReturnToOriginalPosition = true;

    c.aiSkill.fill(0);
    c.bUseCombo = false;
    c.aiSkillInterval.fill(0);
    c.aiSkillCondition.fill(0);
    c.aiBuff.fill(0);

    c.bBuffDuration = true;
    c.bBuffDurationParty = true;
    c.iBuffCastInterval = 0;

    c.bAutoHeal = false;
    c.iHealThreshold = 60;
    c.bUseDrainLife = false;
    c.bUseHealPotion = false;
    c.iPotionThreshold = 40;
    c.bSupportParty = false;
    c.bAutoHealParty = false;
    c.iHealPartyThreshold = 60;

    c.bUseDarkRaven = false;
    c.iDarkRavenMode = PET_ATTACK_CEASE;
    c.bRepairItem = false;

    c.iObtainingRange = 8;
    c.bPickAllItems = false;
    c.bPickSelectItems = false;
    c.bPickZen = false;
    c.bPickJewel = false;
    c.bPickExcellent = false;
    c.bPickAncient = false;
    c.bPickExtraItems = false;
    c.aExtraItems.clear();
    m_selectedExtraItem.clear();

    ApplyConfig();
}

// The "Initialization" button.
void CMuHelperConfigWindow::InitConfig()
{
    Reset();

    if (g_pMuHelperDetail)
        g_pMuHelperDetail->InitConfig();
}

void CMuHelperConfigWindow::SaveConfig()
{
    ConfigData& c = UI::MuHelper::StagedConfig();
    const MuHelperConfigRmlModel& model = m_RmlView.GetModel();

    // The fields only accept digits as they are typed, but a paste bypasses that filter.
    auto parse = [](const Rml::String& text)
    {
        const std::wstring digits = StringUtils::NarrowToWide(UI::RmlBridge::KeepDigitsOnly(text));
        return UI::MuHelper::ParseIntInput(digits.c_str());
    };
    c.iMaxSecondsAway = parse(model.distanceTime);
    c.aiSkillInterval[1] = parse(model.skill2Delay);
    c.aiSkillInterval[2] = parse(model.skill3Delay);

    for (int i = 0; i < 3; ++i)
    {
        c.aiSkill[i] = m_aiSelectedSkills[i] > 0 ? m_aiSelectedSkills[i] : 0;
        c.aiBuff[i] = m_aiSelectedSkills[3 + i] > 0 ? m_aiSelectedSkills[3 + i] : 0;
    }

    g_MuHelper.Save(c);
}

void CMuHelperConfigWindow::BindRmlModel(Rml::DataModelConstructor& c, MuHelperConfigRmlModel& model)
{
    c.Bind("text_px", &model.textPx);

    c.Bind("active_tab", &model.activeTab);
    c.Bind("hunt_range", &model.huntRange);
    c.Bind("pick_range", &model.pickRange);
    c.Bind("raven_mode", &model.ravenMode);

    auto features = c.RegisterStruct<MuHelperConfigFeatures>();
    features.RegisterMember("skill3", &MuHelperConfigFeatures::skill3);
    features.RegisterMember("combo", &MuHelperConfigFeatures::combo);
    features.RegisterMember("pet", &MuHelperConfigFeatures::pet);
    features.RegisterMember("party", &MuHelperConfigFeatures::party);
    features.RegisterMember("auto_heal", &MuHelperConfigFeatures::autoHeal);
    features.RegisterMember("drain_life", &MuHelperConfigFeatures::drainLife);
    features.RegisterMember("potion_summoner", &MuHelperConfigFeatures::potionSummoner);
    c.Bind("features", &model.features);

    auto checks = c.RegisterStruct<MuHelperConfigChecks>();
    checks.RegisterMember("potion", &MuHelperConfigChecks::potion);
    checks.RegisterMember("long_distance", &MuHelperConfigChecks::longDistance);
    checks.RegisterMember("orig_position", &MuHelperConfigChecks::origPosition);
    checks.RegisterMember("skill2_delay", &MuHelperConfigChecks::skill2Delay);
    checks.RegisterMember("skill2_condition", &MuHelperConfigChecks::skill2Condition);
    checks.RegisterMember("skill3_delay", &MuHelperConfigChecks::skill3Delay);
    checks.RegisterMember("skill3_condition", &MuHelperConfigChecks::skill3Condition);
    checks.RegisterMember("combo", &MuHelperConfigChecks::combo);
    checks.RegisterMember("fallback", &MuHelperConfigChecks::fallback);
    checks.RegisterMember("buff_duration", &MuHelperConfigChecks::buffDuration);
    checks.RegisterMember("use_pet", &MuHelperConfigChecks::usePet);
    checks.RegisterMember("party", &MuHelperConfigChecks::party);
    checks.RegisterMember("auto_heal", &MuHelperConfigChecks::autoHeal);
    checks.RegisterMember("drain_life", &MuHelperConfigChecks::drainLife);
    checks.RegisterMember("repair", &MuHelperConfigChecks::repair);
    checks.RegisterMember("pick_all", &MuHelperConfigChecks::pickAll);
    checks.RegisterMember("pick_selected", &MuHelperConfigChecks::pickSelected);
    checks.RegisterMember("pick_jewel", &MuHelperConfigChecks::pickJewel);
    checks.RegisterMember("pick_ancient", &MuHelperConfigChecks::pickAncient);
    checks.RegisterMember("pick_zen", &MuHelperConfigChecks::pickZen);
    checks.RegisterMember("pick_excellent", &MuHelperConfigChecks::pickExcellent);
    checks.RegisterMember("pick_extra", &MuHelperConfigChecks::pickExtra);
    checks.RegisterMember("auto_friend", &MuHelperConfigChecks::autoFriend);
    checks.RegisterMember("auto_guild", &MuHelperConfigChecks::autoGuild);
    checks.RegisterMember("auto_defend", &MuHelperConfigChecks::autoDefend);
    c.Bind("checks", &model.checks);

    auto slots = c.RegisterStruct<MuHelperSlotIcons>();
    slots.RegisterMember("s0", &MuHelperSlotIcons::s0);
    slots.RegisterMember("s1", &MuHelperSlotIcons::s1);
    slots.RegisterMember("s2", &MuHelperSlotIcons::s2);
    slots.RegisterMember("s3", &MuHelperSlotIcons::s3);
    slots.RegisterMember("s4", &MuHelperSlotIcons::s4);
    slots.RegisterMember("s5", &MuHelperSlotIcons::s5);
    c.Bind("slots", &model.slots);

    c.Bind("distance_time", &model.distanceTime);
    c.Bind("skill2_delay", &model.skill2Delay);
    c.Bind("skill3_delay", &model.skill3Delay);
    c.Bind("item_name", &model.itemName);

    auto item = c.RegisterStruct<MuHelperExtraItem>();
    item.RegisterMember("name", &MuHelperExtraItem::name);
    item.RegisterMember("selected", &MuHelperExtraItem::selected);
    item.RegisterMember("index", &MuHelperExtraItem::index);
    c.RegisterArray<std::vector<MuHelperExtraItem>>();
    c.Bind("extra_items", &model.extraItems);

    auto hnmo = c.RegisterStruct<MuHelperHnmoModel>();
    hnmo.RegisterMember("tier_label", &MuHelperHnmoModel::tierLabel);
    hnmo.RegisterMember("uap_section", &MuHelperHnmoModel::uapSection);
    hnmo.RegisterMember("preset", &MuHelperHnmoModel::preset);
    hnmo.RegisterMember("extras_town_allowed", &MuHelperHnmoModel::extrasTownAllowed);
    hnmo.RegisterMember("mana_sd_allowed", &MuHelperHnmoModel::manaSdAllowed);
    hnmo.RegisterMember("survival_allowed", &MuHelperHnmoModel::survivalAllowed);
    hnmo.RegisterMember("presets_allowed", &MuHelperHnmoModel::presetsAllowed);
    hnmo.RegisterMember("sparkle_allowed", &MuHelperHnmoModel::sparkleAllowed);
    hnmo.RegisterMember("boss_allowed", &MuHelperHnmoModel::bossAllowed);
    hnmo.RegisterMember("target_allowed", &MuHelperHnmoModel::targetAllowed);
    hnmo.RegisterMember("jewel_allowed", &MuHelperHnmoModel::jewelAllowed);
    hnmo.RegisterMember("patrol_allowed", &MuHelperHnmoModel::patrolAllowed);
    hnmo.RegisterMember("return_bag_full", &MuHelperHnmoModel::returnBagFull);
    hnmo.RegisterMember("return_out_potions", &MuHelperHnmoModel::returnOutPotions);
    hnmo.RegisterMember("potions_to_buy", &MuHelperHnmoModel::potionsToBuy);
    hnmo.RegisterMember("sell_junk", &MuHelperHnmoModel::sellJunk);
    hnmo.RegisterMember("stop_after_minutes", &MuHelperHnmoModel::stopAfterMinutes);
    hnmo.RegisterMember("alert_death", &MuHelperHnmoModel::alertDeath);
    hnmo.RegisterMember("alert_bag_full", &MuHelperHnmoModel::alertBagFull);
    hnmo.RegisterMember("use_mana", &MuHelperHnmoModel::useMana);
    hnmo.RegisterMember("mana_threshold", &MuHelperHnmoModel::manaThreshold);
    hnmo.RegisterMember("mana_to_buy", &MuHelperHnmoModel::manaToBuy);
    hnmo.RegisterMember("use_sd", &MuHelperHnmoModel::useSd);
    hnmo.RegisterMember("sd_threshold", &MuHelperHnmoModel::sdThreshold);
    hnmo.RegisterMember("retreat_hp", &MuHelperHnmoModel::retreatHp);
    hnmo.RegisterMember("auto_return_death", &MuHelperHnmoModel::autoReturnDeath);
    hnmo.RegisterMember("show_hud", &MuHelperHnmoModel::showHud);
    hnmo.RegisterMember("sparkle_guide", &MuHelperHnmoModel::sparkleGuide);
    hnmo.RegisterMember("boss_focus", &MuHelperHnmoModel::bossFocus);
    hnmo.RegisterMember("target_priority_label", &MuHelperHnmoModel::targetPriorityLabel);
    hnmo.RegisterMember("prioritize_rare", &MuHelperHnmoModel::prioritizeRare);
    hnmo.RegisterMember("auto_deposit_jewels", &MuHelperHnmoModel::autoDepositJewels);
    hnmo.RegisterMember("patrol_enabled", &MuHelperHnmoModel::patrolEnabled);
    hnmo.RegisterMember("patrol_idle_seconds", &MuHelperHnmoModel::patrolIdleSeconds);
    hnmo.RegisterMember("stat_time", &MuHelperHnmoModel::statTime);
    hnmo.RegisterMember("stat_kills", &MuHelperHnmoModel::statKills);
    hnmo.RegisterMember("stat_exp", &MuHelperHnmoModel::statExp);
    hnmo.RegisterMember("stat_zen", &MuHelperHnmoModel::statZen);
    hnmo.RegisterMember("stat_trips", &MuHelperHnmoModel::statTrips);
    c.Bind("hnmo", &model.hnmo);

    auto labels = c.RegisterStruct<MuHelperConfigLabels>();
    labels.RegisterMember("title", &MuHelperConfigLabels::title);
    labels.RegisterMember("tab_hunting", &MuHelperConfigLabels::tabHunting);
    labels.RegisterMember("tab_obtaining", &MuHelperConfigLabels::tabObtaining);
    labels.RegisterMember("tab_other", &MuHelperConfigLabels::tabOther);
    labels.RegisterMember("tab_extras", &MuHelperConfigLabels::tabExtras);
    labels.RegisterMember("tab_ultimate", &MuHelperConfigLabels::tabUltimate);
    labels.RegisterMember("range", &MuHelperConfigLabels::range);
    labels.RegisterMember("distance", &MuHelperConfigLabels::distance);
    labels.RegisterMember("basic_skill", &MuHelperConfigLabels::basicSkill);
    labels.RegisterMember("activation_skill1", &MuHelperConfigLabels::activationSkill1);
    labels.RegisterMember("activation_skill2", &MuHelperConfigLabels::activationSkill2);
    labels.RegisterMember("seconds", &MuHelperConfigLabels::seconds);
    labels.RegisterMember("extension_used", &MuHelperConfigLabels::extensionUsed);
    labels.RegisterMember("extension_none", &MuHelperConfigLabels::extensionNone);
    labels.RegisterMember("potion", &MuHelperConfigLabels::potion);
    labels.RegisterMember("long_distance", &MuHelperConfigLabels::longDistance);
    labels.RegisterMember("orig_position", &MuHelperConfigLabels::origPosition);
    labels.RegisterMember("delay", &MuHelperConfigLabels::delay);
    labels.RegisterMember("condition", &MuHelperConfigLabels::condition);
    labels.RegisterMember("combo", &MuHelperConfigLabels::combo);
    labels.RegisterMember("fallback", &MuHelperConfigLabels::fallback);
    labels.RegisterMember("buff_duration", &MuHelperConfigLabels::buffDuration);
    labels.RegisterMember("use_pet", &MuHelperConfigLabels::usePet);
    labels.RegisterMember("party", &MuHelperConfigLabels::party);
    labels.RegisterMember("auto_heal", &MuHelperConfigLabels::autoHeal);
    labels.RegisterMember("drain_life", &MuHelperConfigLabels::drainLife);
    labels.RegisterMember("raven_cease", &MuHelperConfigLabels::ravenCease);
    labels.RegisterMember("raven_auto", &MuHelperConfigLabels::ravenAuto);
    labels.RegisterMember("raven_together", &MuHelperConfigLabels::ravenTogether);
    labels.RegisterMember("repair", &MuHelperConfigLabels::repair);
    labels.RegisterMember("pick_all", &MuHelperConfigLabels::pickAll);
    labels.RegisterMember("pick_selected", &MuHelperConfigLabels::pickSelected);
    labels.RegisterMember("pick_jewel", &MuHelperConfigLabels::pickJewel);
    labels.RegisterMember("pick_ancient", &MuHelperConfigLabels::pickAncient);
    labels.RegisterMember("pick_zen", &MuHelperConfigLabels::pickZen);
    labels.RegisterMember("pick_excellent", &MuHelperConfigLabels::pickExcellent);
    labels.RegisterMember("pick_extra", &MuHelperConfigLabels::pickExtra);
    labels.RegisterMember("auto_friend", &MuHelperConfigLabels::autoFriend);
    labels.RegisterMember("auto_guild", &MuHelperConfigLabels::autoGuild);
    labels.RegisterMember("auto_defend", &MuHelperConfigLabels::autoDefend);
    labels.RegisterMember("setting", &MuHelperConfigLabels::setting);
    labels.RegisterMember("add", &MuHelperConfigLabels::add);
    labels.RegisterMember("remove", &MuHelperConfigLabels::remove);
    labels.RegisterMember("save", &MuHelperConfigLabels::save);
    labels.RegisterMember("init", &MuHelperConfigLabels::init);
    labels.RegisterMember("close_tip", &MuHelperConfigLabels::closeTip);
    labels.RegisterMember("extras_bag_full", &MuHelperConfigLabels::extrasBagFull);
    labels.RegisterMember("extras_out_potions", &MuHelperConfigLabels::extrasOutPotions);
    labels.RegisterMember("extras_potions_buy", &MuHelperConfigLabels::extrasPotionsBuy);
    labels.RegisterMember("extras_sell_junk", &MuHelperConfigLabels::extrasSellJunk);
    labels.RegisterMember("trip_to_town", &MuHelperConfigLabels::tripToTown);
    labels.RegisterMember("extras_stop_minutes", &MuHelperConfigLabels::extrasStopMinutes);
    labels.RegisterMember("extras_alert_death", &MuHelperConfigLabels::extrasAlertDeath);
    labels.RegisterMember("extras_alert_bag_full", &MuHelperConfigLabels::extrasAlertBagFull);
    labels.RegisterMember("extras_hint", &MuHelperConfigLabels::extrasHint);
    labels.RegisterMember("uap_survival", &MuHelperConfigLabels::uapSurvival);
    labels.RegisterMember("uap_combat", &MuHelperConfigLabels::uapCombat);
    labels.RegisterMember("uap_stats", &MuHelperConfigLabels::uapStats);
    labels.RegisterMember("preset_balanced", &MuHelperConfigLabels::presetBalanced);
    labels.RegisterMember("preset_afk", &MuHelperConfigLabels::presetAfk);
    labels.RegisterMember("preset_boss", &MuHelperConfigLabels::presetBoss);
    labels.RegisterMember("uap_use_mana", &MuHelperConfigLabels::uapUseMana);
    labels.RegisterMember("uap_mana_pct", &MuHelperConfigLabels::uapManaPct);
    labels.RegisterMember("uap_mana_buy", &MuHelperConfigLabels::uapManaBuy);
    labels.RegisterMember("uap_use_sd", &MuHelperConfigLabels::uapUseSd);
    labels.RegisterMember("uap_sd_pct", &MuHelperConfigLabels::uapSdPct);
    labels.RegisterMember("uap_retreat_hp", &MuHelperConfigLabels::uapRetreatHp);
    labels.RegisterMember("uap_auto_return", &MuHelperConfigLabels::uapAutoReturn);
    labels.RegisterMember("uap_show_hud", &MuHelperConfigLabels::uapShowHud);
    labels.RegisterMember("uap_sparkle", &MuHelperConfigLabels::uapSparkle);
    labels.RegisterMember("uap_boss_focus", &MuHelperConfigLabels::uapBossFocus);
    labels.RegisterMember("uap_target_priority", &MuHelperConfigLabels::uapTargetPriority);
    labels.RegisterMember("uap_rare_drops", &MuHelperConfigLabels::uapRareDrops);
    labels.RegisterMember("uap_deposit_jewels", &MuHelperConfigLabels::uapDepositJewels);
    labels.RegisterMember("uap_patrol", &MuHelperConfigLabels::uapPatrol);
    labels.RegisterMember("uap_patrol_idle", &MuHelperConfigLabels::uapPatrolIdle);
    labels.RegisterMember("uap_add_spot", &MuHelperConfigLabels::uapAddSpot);
    labels.RegisterMember("uap_clear_spots", &MuHelperConfigLabels::uapClearSpots);
    labels.RegisterMember("stat_time", &MuHelperConfigLabels::statTime);
    labels.RegisterMember("stat_kills", &MuHelperConfigLabels::statKills);
    labels.RegisterMember("stat_exp", &MuHelperConfigLabels::statExp);
    labels.RegisterMember("stat_zen", &MuHelperConfigLabels::statZen);
    labels.RegisterMember("stat_trips", &MuHelperConfigLabels::statTrips);
    labels.RegisterMember("uap_reset_stats", &MuHelperConfigLabels::uapResetStats);
    labels.RegisterMember("uap_autopick", &MuHelperConfigLabels::uapAutopick);
    c.Bind("labels", &model.labels);

    c.BindEventCallback("muhelper_tab",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                SelectTab(args[0].Get<int>(-1));
        });
    c.BindEventCallback("muhelper_hnmo_toggle",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnHnmoToggle(args[0].Get<Rml::String>());
        });
    c.BindEventCallback("muhelper_hnmo_section",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
            {
                const int sec = args[0].Get<int>(0);
                if (sec >= 0 && sec <= 2)
                    m_iUapSection = sec;
            }
        });
    c.BindEventCallback("muhelper_hnmo_preset",
        [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1 && MUHelper::HnmoState().Policy().enabled && MUHelper::HnmoState().Policy().presetsStats.allowed)
                MUHelper::HnmoState().ApplyPreset(static_cast<MUHelper::UltimatePreset>(args[0].Get<int>(0)));
        });
    c.BindEventCallback("muhelper_hnmo_action",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnHnmoAction(args[0].Get<Rml::String>());
        });
    c.BindEventCallback("muhelper_toggle",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnToggle(args[0].Get<Rml::String>());
        });
    c.BindEventCallback("muhelper_raven_mode",
        [](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                UI::MuHelper::StagedConfig().iDarkRavenMode = args[0].Get<int>(PET_ATTACK_CEASE);
        });
    c.BindEventCallback("muhelper_button",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnButton(args[0].Get<Rml::String>());
        });
    c.BindEventCallback("muhelper_slot",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnSlotClick(args[0].Get<int>(-1));
        });
    // Mouseup fires for every button; "button" == 1 is the right one, which clears a slot.
    c.BindEventCallback("muhelper_slot_clear",
        [this](Rml::DataModelHandle, Rml::Event& event, const Rml::VariantList& args)
        {
            if (event.GetParameter<int>("button", -1) != 1 || args.size() != 1)
                return;
            OnSlotClear(args[0].Get<int>(-1));
        });
    c.BindEventCallback("muhelper_extra_select",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() != 1)
                return;
            const int index = args[0].Get<int>(-1);
            const auto& items = m_RmlView.GetModel().extraItems;
            if (index >= 0 && index < static_cast<int>(items.size()))
            {
                m_selectedExtraItem = items[index].name;
                m_bExtraItemsDirty = true;
            }
        });

    MuHelperConfigLabels& l = model.labels;
    l.title = Narrow(I18N::Game::OfficialMUHelper);
    l.tabHunting = Narrow(I18N::Game::Hunting);
    l.tabObtaining = Narrow(I18N::Game::Obtaining);
    l.tabOther = Narrow(I18N::Game::OtherSettings);
    l.tabExtras = Tx("Extras", "Tuy chon them");
    l.tabUltimate = "Ultimate";
    l.range = Narrow(I18N::Game::Range);
    l.distance = Narrow(I18N::Game::Distance);
    l.basicSkill = Narrow(I18N::Game::BasicSkill);
    l.activationSkill1 = Narrow(I18N::Game::ActivationSkill1);
    l.activationSkill2 = Narrow(I18N::Game::ActivationSkill2);
    l.seconds = "s";
    l.extensionUsed = Narrow(I18N::Game::UsedExtensionFunction);
    l.extensionNone = Narrow(I18N::Game::NoExtensionFunctionBeingUsed);
    l.potion = Narrow(I18N::Game::Potion);
    l.longDistance = Narrow(I18N::Game::LongDistanceCounterAttack);
    l.origPosition = Narrow(I18N::Game::OriginalPosition);
    l.delay = Narrow(I18N::Game::Delay);
    l.condition = Narrow(I18N::Game::Con);
    l.combo = Narrow(I18N::Game::Combo);
    l.fallback = Narrow(I18N::Game::BasicAttackFallback);
    l.buffDuration = Narrow(I18N::Game::BuffDuration);
    l.usePet = Narrow(I18N::Game::UseDarkSpirits);
    l.party = Narrow(I18N::Game::Party);
    l.autoHeal = Narrow(I18N::Game::AutoHeal);
    l.drainLife = Narrow(I18N::Game::DrainLife);
    l.ravenCease = Narrow(I18N::Game::CeaseAttack);
    l.ravenAuto = Narrow(I18N::Game::AutoAttack);
    l.ravenTogether = Narrow(I18N::Game::AttackTogether);
    l.repair = Narrow(I18N::Game::RepairItem);
    l.pickAll = Narrow(I18N::Game::PickAllNearItems);
    l.pickSelected = Narrow(I18N::Game::PickSelectedItems);
    l.pickJewel = Narrow(I18N::Game::JewelGem);
    l.pickAncient = Narrow(I18N::Game::SetItem);
    l.pickZen = Narrow(I18N::Game::Zen);
    l.pickExcellent = Narrow(I18N::Game::ExcellentItem);
    l.pickExtra = Narrow(I18N::Game::AddExtraItem);
    l.autoFriend = Narrow(I18N::Game::AutoAcceptFriend);
    l.autoGuild = Narrow(I18N::Game::AutoAcceptGuildMember);
    l.autoDefend = Narrow(I18N::Game::PVPCounterattack);
    l.setting = Narrow(I18N::Game::Setting);
    l.add = Narrow(I18N::Game::Add);
    l.remove = Narrow(I18N::Game::Delete);
    l.save = Narrow(I18N::Game::SaveSetting);
    l.init = Narrow(I18N::Game::Initialization);
    l.closeTip = Narrow(I18N::Game::Close388);
    l.extrasBagFull = Tx("Back to town when bag is full", "Ve thanh khi tui do day");
    l.extrasOutPotions = Tx("Back to town when out of potions", "Ve thanh khi het binh mau");
    l.extrasPotionsBuy = Tx("Healing potions to buy", "So binh mau can mua");
    l.extrasSellJunk = Tx("Sell junk in town", "Ban do rac o thanh");
    l.tripToTown = Tx("Trip to Town Now", "Ve thanh ngay");
    l.extrasStopMinutes = Tx("Stop after (min, 0 = never)", "Tu dung sau (phut, 0 = tat)");
    l.extrasAlertDeath = Tx("Alert when character dies", "Canh bao khi nhan vat chet");
    l.extrasAlertBagFull = Tx("Alert when bag is full", "Canh bao khi tui do day");
    l.extrasHint = Tx("Trips go to Lorencia potion seller and return.", "Chuyen ve thanh gap NPC ban mau o Lorencia roi quay lai.");
    l.uapSurvival = Tx("Survival", "Sinh ton");
    l.uapCombat = Tx("Combat", "Chien dau");
    l.uapStats = Tx("Stats", "Thong ke");
    l.presetBalanced = Tx("Balanced", "Can bang");
    l.presetAfk = Tx("AFK Farm", "Cay AFK");
    l.presetBoss = Tx("Boss Hunt", "San Boss");
    l.uapUseMana = Tx("Auto-drink Mana Potion", "Tu uong binh Mana");
    l.uapManaPct = Tx("Mana threshold MP <= (%)", "Uong Mana khi MP <= (%)");
    l.uapManaBuy = Tx("Mana Potions to buy", "So binh Mana mua");
    l.uapUseSd = Tx("Auto-drink SD Potion", "Tu uong binh SD");
    l.uapSdPct = Tx("SD threshold SD <= (%)", "Uong SD khi SD <= (%)");
    l.uapRetreatHp = Tx("Emergency retreat HP <= %", "Chay ve thanh HP <= %");
    l.uapAutoReturn = Tx("Auto-return after death", "Tu quay lai sau khi chet");
    l.uapShowHud = Tx("Show floating Ultimate HUD bar", "Hien thanh Ultimate noi");
    l.uapSparkle = Tx("3D Sparkle Trail & Ring", "Vet sang 3D & Vong pham vi");
    l.uapBossFocus = Tx("World Boss Sparkle Guide", "Dan duong Boss the gioi");
    l.uapTargetPriority = Tx("Target priority", "Uu tien muc tieu");
    l.uapRareDrops = Tx("Prioritize Rare Drops", "Uu tien nhat do hiem");
    l.uapDepositJewels = Tx("Auto-deposit Jewels (F7)", "Tu gui Ngoc (F7)");
    l.uapPatrol = Tx("Multi-spot patrol", "Tuan tra nhieu diem");
    l.uapPatrolIdle = Tx("Switch spot idle (s)", "Doi diem sau (giay)");
    l.uapAddSpot = Tx("+ Add Current Spot", "+ Luu vi tri hien tai");
    l.uapClearSpots = Tx("Clear Spots", "Xoa diem");
    l.statTime = Tx("Session time", "Thoi gian chay");
    l.statKills = Tx("Kills", "Quai ha");
    l.statExp = Tx("EXP gained", "EXP nhan duoc");
    l.statZen = Tx("Zen gained", "Zen nhan duoc");
    l.statTrips = Tx("Town trips", "So lan ve thanh");
    l.uapResetStats = Tx("Reset Stats", "Dat lai thong ke");
    l.uapAutopick = Tx("Auto-Pick Best Skills", "Tu chon Skill toi uu");
}

void CMuHelperConfigWindow::OnRmlBuilt()
{
    UI::RmlBridge::AttachNumericInputFilter(m_RmlView.Document());
    // Set from code so the limits can't drift per theme.
    for (const char* id : NumberFieldIds)
    {
        if (Rml::Element* field = m_RmlView.Document()->GetElementById(id))
            field->SetAttribute("maxlength", UI::MuHelper::MaxNumberDigits);
    }
    if (Rml::Element* field = m_RmlView.Document()->GetElementById("item_name"))
        field->SetAttribute("maxlength", MAX_ITEM_NAME);

    m_bExtraItemsDirty = true;
}

void CMuHelperConfigWindow::BuildRmlUi()
{
    m_RmlView.Ensure();
}

void CMuHelperConfigWindow::RebuildExtraItems()
{
    MuHelperConfigRmlModel& model = m_RmlView.GetModel();
    const ConfigData& c = UI::MuHelper::StagedConfig();

    model.extraItems.clear();
    model.extraItems.reserve(c.aExtraItems.size());

    // Newest-looking first, the order native's list showed after any reload of the saved set.
    int index = 0;
    for (auto it = c.aExtraItems.rbegin(); it != c.aExtraItems.rend(); ++it)
    {
        MuHelperExtraItem item;
        item.name = StringUtils::WideToNarrow(it->c_str());
        item.selected = (item.name == m_selectedExtraItem);
        item.index = index++;
        model.extraItems.push_back(std::move(item));
    }
    m_RmlView.MarkDirty("extra_items");
}

void CMuHelperConfigWindow::SyncRmlModel()
{
    BuildRmlUi();
    if (!m_RmlView.Document())
        return;

    UI::RmlBridge::SyncDocumentVisibility(m_RmlView.Document(), IsVisible());
    if (!IsVisible())
        return;

    UI::RmlBridge::SyncNativeTextSize(m_RmlView.Binder());

    MuHelperConfigRmlModel& model = m_RmlView.GetModel();
    const ConfigData& c = UI::MuHelper::StagedConfig();

    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::activeTab, "active_tab", m_iCurrentOpenTab);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::huntRange, "hunt_range", c.iHuntingRange);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::pickRange, "pick_range", c.iObtainingRange);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::ravenMode, "raven_mode", c.iDarkRavenMode);

    const UI::MuHelper::ClassFeatures f = UI::MuHelper::ResolveClassFeatures(BaseClass());
    MuHelperConfigFeatures features;
    features.skill3 = f.skill3;
    features.combo = f.combo;
    features.pet = f.pet;
    features.party = f.party;
    features.autoHeal = f.autoHeal;
    features.drainLife = f.drainLife;
    features.potionSummoner = f.potionSummoner;
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::features, "features", features);

    MuHelperConfigChecks checks;
    checks.potion = c.bUseHealPotion;
    checks.longDistance = c.bLongRangeCounterAttack;
    checks.origPosition = c.bReturnToOriginalPosition;
    checks.skill2Delay = (c.aiSkillCondition[1] & ON_TIMER) != 0;
    checks.skill2Condition = (c.aiSkillCondition[1] & ON_CONDITION) != 0;
    checks.skill3Delay = (c.aiSkillCondition[2] & ON_TIMER) != 0;
    checks.skill3Condition = (c.aiSkillCondition[2] & ON_CONDITION) != 0;
    checks.combo = c.bUseCombo;
    checks.fallback = c.bFallbackBasicAttack;
    checks.buffDuration = c.bBuffDuration;
    checks.usePet = c.bUseDarkRaven;
    checks.party = c.bSupportParty;
    checks.autoHeal = c.bAutoHeal;
    checks.drainLife = c.bUseDrainLife;
    checks.repair = c.bRepairItem;
    checks.pickAll = c.bPickAllItems;
    checks.pickSelected = c.bPickSelectItems;
    checks.pickJewel = c.bPickJewel;
    checks.pickAncient = c.bPickAncient;
    checks.pickZen = c.bPickZen;
    checks.pickExcellent = c.bPickExcellent;
    checks.pickExtra = c.bPickExtraItems;
    checks.autoFriend = c.bAutoAcceptFriend;
    checks.autoGuild = c.bAutoAcceptGuild;
    checks.autoDefend = c.bUseSelfDefense;
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::checks, "checks", checks);

    MuHelperSlotIcons slots;
    slots.s0 = UI::MuHelper::SkillIconDecorator(m_aiSelectedSkills[0]);
    slots.s1 = UI::MuHelper::SkillIconDecorator(m_aiSelectedSkills[1]);
    slots.s2 = UI::MuHelper::SkillIconDecorator(m_aiSelectedSkills[2]);
    slots.s3 = UI::MuHelper::SkillIconDecorator(m_aiSelectedSkills[3]);
    slots.s4 = UI::MuHelper::SkillIconDecorator(m_aiSelectedSkills[4]);
    slots.s5 = UI::MuHelper::SkillIconDecorator(m_aiSelectedSkills[5]);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::slots, "slots", slots);

    if (m_bExtraItemsDirty)
    {
        m_bExtraItemsDirty = false;
        RebuildExtraItems();
    }

    const auto& hnmoState = MUHelper::HnmoState();
    const auto& pol = hnmoState.Policy();
    const auto& hs = hnmoState.Settings();
    const auto& st = hnmoState.Stats();

    MuHelperHnmoModel hnmo;
    hnmo.tierLabel = !pol.enabled
        ? Tx("Disabled by server administrator", "Da tat boi quan tri vien")
        : (pol.vipLevel >= 2
            ? Tx("Tier: Higher VIP (All Unlocked)", "Hang: VIP Cao cap (Mo toan bo)")
            : (pol.vipLevel >= 1
                ? Tx("Tier: VIP (Extras open, Ultimate needs VIP 2+)", "Hang: VIP (Mo Extras, Ultimate can VIP 2+)")
                : Tx("Tier: Free (Standard only)", "Hang: Mien phi (Co ban)")));
    hnmo.uapSection = m_iUapSection;
    hnmo.preset = static_cast<int>(hs.preset);
    hnmo.extrasTownAllowed = pol.enabled && pol.extrasTown.allowed;
    hnmo.manaSdAllowed = pol.enabled && pol.manaSdPotions.allowed;
    hnmo.survivalAllowed = pol.enabled && pol.survival.allowed;
    hnmo.presetsAllowed = pol.enabled && pol.presetsStats.allowed;
    hnmo.sparkleAllowed = pol.enabled && pol.sparkleGuide.allowed;
    hnmo.bossAllowed = pol.enabled && pol.bossFocus.allowed;
    hnmo.targetAllowed = pol.enabled && pol.targetPriority.allowed;
    hnmo.jewelAllowed = pol.enabled && pol.jewelDeposit.allowed;
    hnmo.patrolAllowed = pol.enabled && pol.patrol.allowed;
    hnmo.returnBagFull = hs.returnWhenBagFull;
    hnmo.returnOutPotions = hs.returnWhenOutOfPotions;
    hnmo.potionsToBuy = std::to_string(hs.potionsToBuy);
    hnmo.sellJunk = hs.sellJunk;
    hnmo.stopAfterMinutes = std::to_string(hs.stopAfterMinutes);
    hnmo.alertDeath = hs.alertOnDeath;
    hnmo.alertBagFull = hs.alertOnBagFull;
    hnmo.useMana = hs.useManaPotion;
    hnmo.manaThreshold = std::to_string(hs.manaThreshold);
    hnmo.manaToBuy = std::to_string(hs.manaPotionsToBuy);
    hnmo.useSd = hs.useSdPotion;
    hnmo.sdThreshold = std::to_string(hs.sdThreshold);
    hnmo.retreatHp = std::to_string(hs.retreatHpPercent);
    hnmo.autoReturnDeath = hs.autoReturnAfterDeath;
    hnmo.showHud = hs.showUltimateHud;
    hnmo.sparkleGuide = hs.sparkleGuide;
    hnmo.bossFocus = hs.bossFocus;
    hnmo.targetPriorityLabel = hs.targetPriority == MUHelper::TargetPriority::AggroFirst
        ? Tx("Aggro First", "Uu tien quai danh")
        : (hs.targetPriority == MUHelper::TargetPriority::LowestHp
            ? Tx("Lowest HP", "Quai it mau")
            : Tx("Nearest", "Quai gan nhat"));
    hnmo.prioritizeRare = hs.prioritizeRareDrops;
    hnmo.autoDepositJewels = hs.autoDepositJewels;
    hnmo.patrolEnabled = hs.patrolEnabled;
    hnmo.patrolIdleSeconds = std::to_string(hs.patrolIdleSeconds);
    hnmo.statTime = FormatDuration(st.elapsedMs);
    hnmo.statKills = std::to_string(st.kills);
    hnmo.statExp = std::to_string(st.expGained);
    hnmo.statZen = std::to_string(st.zenGained);
    hnmo.statTrips = std::to_string(st.townTrips);
    model.hnmo = std::move(hnmo);
    m_RmlView.MarkDirty("hnmo");
}
