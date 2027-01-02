#pragma once

#include "UI/Core/WindowObject.h"
#include "UI/MuHelper/MuHelperShared.h"
#include "UI/RmlBridge/RmlThemedView.h"

#include <RmlUi/Core/Types.h>

#include <array>
#include <vector>

namespace Rml
{
    class ElementDocument;
}

namespace mu::ui::window
{
    class CManager;

    // The class-specific controls a character sees -- UI::MuHelper::ResolveClassFeatures(), bound.
    struct MuHelperConfigFeatures
    {
        bool skill3 = false;
        bool combo = false;
        bool pet = false;
        bool party = false;
        bool autoHeal = false;
        bool drainLife = false;
        bool potionSummoner = false;

        bool operator==(const MuHelperConfigFeatures&) const = default;
    };

    // Every checkbox / chip state, read live from the staged config.
    struct MuHelperCheckFields
    {
        bool potion = false, longDistance = false, origPosition = false;
        bool skill2Delay = false, skill2Condition = false, skill2PreNear = false, skill2PreAtk = false;
        bool skill3Delay = false, skill3Condition = false, skill3PreNear = false, skill3PreAtk = false;
        bool combo = false, fallback = false, buffDuration = false;
        bool usePet = false, party = false, partyHeal = false, buffDurationParty = false;
        bool autoHeal = false, drainLife = false;
        bool repair = false, pickAll = false, pickSelected = false;
        bool pickJewel = false, pickAncient = false, pickZen = false, pickExcellent = false, pickExtra = false;
        bool autoFriend = false, autoGuild = false, autoDefend = false;

        bool operator==(const MuHelperCheckFields&) const = default;
    };

    struct MuHelperPolicyFlags
    {
        bool comboAllowed = true;
        bool pickAncientAllowed = true;
        bool offlevelAllowed = true;
        bool buffsAllowed = true;
        Rml::String buffsNotice;

        bool operator==(const MuHelperPolicyFlags&) const = default;
    };

    // The six skill slots' icon decorators ("image(skill-icon-...)" or "none").
    struct MuHelperSlotIcons
    {
        Rml::String s0, s1, s2, s3, s4, s5;

        bool operator==(const MuHelperSlotIcons&) const = default;
    };

    struct MuHelperExtraItem
    {
        Rml::String name;
        bool selected = false;
        int index = 0;
    };

    // Static strings, set once when the model is created.
    struct MuHelperConfigLabels
    {
        Rml::String title;
        Rml::String tabHunting, tabRecovery, tabObtain, tabUltimate, tabPresets;
        Rml::String secCombat, secBuffs, secRecovery, secLoot, secPatrol, secSafety, secHud;
        Rml::String presetBalanced, presetAfk, presetBoss, presetTrainSolo, presetPartyBuff, presetResetOff;
        Rml::String extraFilterCount;
        Rml::String policyDisabledNotice, offlevelButton, offlevelHint, offlevelStatus;
        Rml::String range, distance, basicSkill, activationSkill1, activationSkill2, seconds;
        Rml::String potion, potionPct, healPct, longDistance, origPosition, delay, condition;
        Rml::String condNear, condAtk, cond2, cond3, cond4, cond5;
        Rml::String combo, fallback, buffDuration, usePet, party, partyHeal, partyHealPct, partyBuffAll, buffInterval;
        Rml::String autoHeal, drainLife, ravenCease, ravenAuto, ravenTogether;
        Rml::String repair, pickAll, pickSelected, pickJewel, pickAncient, pickZen, pickExcellent, pickExtra;
        Rml::String autoFriend, autoGuild, autoDefend;
        Rml::String add, remove, save, init, closeTip;
        Rml::String extrasBagFull, extrasOutPotions, extrasPotionsBuy, extrasSellJunk, tripToTown;
        Rml::String extrasTownAuto, extrasTownNote;
        Rml::String extrasStopMinutes, extrasAlertDeath, extrasAlertBagFull, extrasHint;
        Rml::String uapUseMana, uapManaPct, uapManaBuy, uapUseSd, uapSdPct, uapRetreatHp, uapAutoReturn;
        Rml::String uapSparkle, uapBossFocus, uapTargetPriority, uapRareDrops, uapDepositJewels;
        Rml::String uapPatrol, uapPatrolIdle, uapAddSpot, uapClearSpots;
        Rml::String uapAutoReset, uapAutoResetStopAt, uapAfkSummary, uapAutoStat, uapAntiPkRetreat, uapAutoMapProgression, uapAutoJoinEvents;
        Rml::String statTime, statKills, statExp, statZen, statTrips, uapResetStats, uapAutopick;
        Rml::String appliesChar, secSkills, secRange, skillMain, skill1, skill2, skillSupport;
        Rml::String attackRange, rangeUnit, origPosDesc, distanceDesc, counterRanged, usePetDesc;
    };

    struct MuHelperHnmoModel
    {
        bool enabled = false;
        Rml::String tierLabel;
        int preset = 3;
        bool extrasTownAllowed = false;
        bool manaSdAllowed = false;
        bool survivalAllowed = false;
        bool presetsAllowed = false;
        bool sparkleAllowed = false;
        bool bossAllowed = false;
        bool targetAllowed = false;
        bool jewelAllowed = false;
        bool patrolAllowed = false;
        bool autoReset = false;
        Rml::String autoResetStopAt = "0";
        bool afkSummary = false;
        bool allowAutoReset = false;
        bool allowAfkSummary = false;
        bool autoStatEnabled = false;
        Rml::String statStrPct = "0";
        Rml::String statAgiPct = "0";
        Rml::String statVitPct = "0";
        Rml::String statEnePct = "0";
        Rml::String statCmdPct = "0";
        bool antiPkRetreat = false;
        bool allowAutoMapProgression = false;
        bool allowAutoJoinEvents = false;
        bool autoMapProgression = false;
        bool autoJoinEvents = false;
        Rml::String prefsSaveError;
        bool returnBagFull = false;
        bool returnOutPotions = false;
        bool townTripAuto = false;
        Rml::String autoResetDesc;
        Rml::String autoStatDesc;
        Rml::String antiPkDesc;
        Rml::String autoJoinEventsDesc;
        Rml::String afkSummaryDesc;
        Rml::String potionsToBuy = "0";
        bool sellJunk = false;
        Rml::String stopAfterMinutes = "0";
        bool alertDeath = false;
        bool alertBagFull = false;
        bool useMana = false;
        Rml::String manaThreshold = "0";
        Rml::String manaToBuy = "0";
        bool useSd = false;
        Rml::String sdThreshold = "0";
        Rml::String retreatHp = "0";
        bool autoReturnDeath = false;
        bool sparkleGuide = false;
        bool bossFocus = false;
        Rml::String targetPriorityLabel;
        bool prioritizeRare = false;
        bool autoDepositJewels = false;
        bool patrolEnabled = false;
        Rml::String patrolIdleSeconds = "0";
        Rml::String spotsText = "0 / 8";
        Rml::String statTime = "00:00:00";
        Rml::String statKills = "0";
        Rml::String statExp = "0";
        Rml::String statZen = "0";
        Rml::String statTrips = "0";
    };

    struct MuHelperConfigRmlModel
    {
        float textPx = 0.f; // native text size in physical px (RmlNativeTextSize.h)

        bool helperActive = false;
        int activeTab = 0;
        Rml::String statusText;
        Rml::String toggleHelperLabel;
        MuHelperPolicyFlags policyFlags;

        int huntRange = 0;
        int pickRange = 0;
        int ravenMode = 0;
        int skill2SubCon = 0;
        int skill3SubCon = 0;

        MuHelperConfigFeatures features;
        MuHelperCheckFields checks;
        MuHelperSlotIcons slots;

        bool hasSkill2 = false;
        bool hasSkill3 = false;
        Rml::String skill2Name;
        Rml::String skill3Name;

        Rml::String distanceTime = "0";
        Rml::String skill2Delay = "0";
        Rml::String skill3Delay = "0";
        Rml::String potionPct = "0";
        Rml::String healPct = "0";
        Rml::String partyHealPct = "0";
        Rml::String buffInterval = "0";
        Rml::String itemName;
        std::vector<MuHelperExtraItem> extraItems;

        MuHelperHnmoModel hnmo;
        MuHelperConfigLabels labels;
    };

    // The MU Helper's unified 5-tab configuration window (Combat, Recovery & Buffs, Obtain,
    // Ultimate & Off-Level, Party & Presets) over one staged copy of settings pushed by Save.
    class CMuHelperConfigWindow : public CObject
    {
    public:
        static constexpr int WindowWidth = 190;
        static constexpr int WindowHeight = 429;
        static constexpr int SkillSlotCount = 6;
        static constexpr int TabCount = 5;
        static constexpr std::size_t MaxExtraItemTags = 12;

        static std::string SanitizeExtraItemTag(std::string_view raw, std::size_t maxLen = 64);

        CMuHelperConfigWindow();
        ~CMuHelperConfigWindow() override;

        bool Create(CManager* pNewUIMng);
        Rml::ElementDocument* GetFillDocument() const override { return m_RmlView.Document(); }
        Rml::ElementDocument* GetPlacedDocument() const override { return m_RmlView.Document(); }
        void Release();

        bool UpdateMouseEvent() override;
        bool UpdateKeyEvent() override;
        bool Update() override;
        // So Escape still closes the window while one of its fields has the keyboard.
        bool TakesTypingFrom(const Rml::ElementDocument* document) const override
        {
            return document == m_RmlView.Document();
        }
        bool Render() override;
        float GetLayerDepth() override;
        float GetKeyEventOrder() override;
        void Show(bool bShow) override;

        // The settings the server sent, or the defaults (MainScene, on entering the game).
        void LoadSavedConfig(const MUHelper::ConfigData& config);
        void Reset();
        void OnHnmoToggle(const Rml::String& key);
        void RefreshHnmoInputs() { m_bHnmoInputsDirty = true; }
        void OnRavenMode(int mode);
        void OnSkillSubCon(int skillIndex, int subIdx);
        void SelectTab(int tabIndex);
        int ActiveTab() const { return m_activeTab; }
        void ApplyQuickPreset(int presetIndex);

        // The skill picker's choice for the slot that opened it.
        void AssignSkill(int iSkill);

    private:
        void ApplyConfig();
        void ResetConfig(bool allOff);
        void InitConfig();
        void SaveConfig();
        void TriggerOfflineLeveling();

        void OnToggle(const Rml::String& key);
        void OnButton(const Rml::String& key);
        void OnHnmoAction(const Rml::String& key);
        void OnSlotClick(int slot);
        void OnSlotClear(int slot);
        void AddExtraItem();
        void RemoveExtraItem();

        bool IsSkillAssigned(int iSkill) const;
        int GetSkillIndex(int iSkill) const;
        void ClearCombo();

        void BuildRmlUi();
        void SyncNumericFieldsFromStagedConfig();
        void SyncRmlModel();
        void RebuildExtraItems();
        void BlurFocusedField();

        CManager* m_pNewUIMng = nullptr;

        int m_activeTab = 0;
        Rml::String m_offlevelStatus;
        int m_iSelectedSkillSlot = 0;
        std::array<int, SkillSlotCount> m_aiSelectedSkills{};
        Rml::String m_selectedExtraItem;
        bool m_bExtraItemsDirty = true;
        bool m_bHnmoInputsDirty = true;

        void BindRmlModel(Rml::DataModelConstructor& c, MuHelperConfigRmlModel& model);
        // After every build: the field filters and limits the theme cannot set.
        void OnRmlBuilt();

        UI::RmlBridge::ThemedView<MuHelperConfigRmlModel> m_RmlView{"mu_helper_config",
            [this](Rml::DataModelConstructor& c, MuHelperConfigRmlModel& model) { BindRmlModel(c, model); },
            {{"Data/Interface/RmlUi/mu_helper_config.rml"}},
            {.afterBuild = [this] { OnRmlBuilt(); }}};
    };
}
