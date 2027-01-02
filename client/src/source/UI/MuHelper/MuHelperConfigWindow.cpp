#include "stdafx.h"
#include "UI/MuHelper/MuHelperConfigWindow.h"

#include "Character/CharacterManager.h"
#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "Data/GameData/ItemData/ItemStructs.h"
#include "World/MapInfra/MapManager.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "I18N/All.h"
#include "MUHelper/MuHelper.h"
#include "MUHelper/MuHelperHnmoState.h"
#include "Network/Server/WSclient.h"
#include "Engine/Object/ZzzCharacter.h"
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
#include <cctype>
#include <string>

using namespace mu::ui::window;
using namespace MUHelper;

namespace
{
    constexpr int MaxHuntingRange = 6;
    constexpr int MaxObtainingRange = 8;

    bool ContainsCaseInsensitive(std::string_view haystack, std::string_view needle)
    {
        if (needle.empty() || haystack.size() < needle.size())
            return false;
        auto it = std::search(haystack.begin(), haystack.end(), needle.begin(), needle.end(),
            [](char a, char b)
            {
                return std::tolower(static_cast<unsigned char>(a)) ==
                       std::tolower(static_cast<unsigned char>(b));
            });
        return it != haystack.end();
    }

    Rml::String Narrow(const wchar_t* text) { return StringUtils::WideToNarrow(text); }

    bool IsVietnamese()
    {
        return GameConfig::GetInstance().IsVietnamese();
    }

    Rml::String Tx(const char* en, const char* vi)
    {
        return IsVietnamese() ? vi : en;
    }

    int PickFirstLearnedSkill(bool buff)
    {
        if (!CharacterAttribute)
            return 0;
        for (int i = 0; i < MAX_SKILLS; ++i)
        {
            const int skill = CharacterAttribute->Skill[i];
            if (skill <= 0)
                continue;
            const bool isBuff = SkillAttribute && SkillAttribute[skill].SkillUseType == SKILL_USE_TYPE_BRAND;
            if (isBuff != buff)
                continue;
            // R20: never pick healing or defense-only skills as the attack skill.
            if (!buff && (CMuHelperSkillPicker::IsHealingSkill(skill) || CMuHelperSkillPicker::IsDefenseSkill(skill)))
                continue;
            return skill;
        }
        return 0;
    }

    void PopulateConfigLabels(MuHelperConfigLabels& l)
    {
        l.title = Tx("Auto Play", "Tự động chơi");
        l.tabHunting = Tx("Combat", "Chiến đấu");
        l.tabRecovery = Tx("Recovery", "Hồi phục");
        l.tabObtain = Tx("Loot", "Nhặt đồ");
        l.tabUltimate = Tx("Advanced", "Nâng cao");
        l.tabPresets = Tx("Presets", "Mẫu lưu");
        l.secCombat = Tx("Combat & Skills", "Chiến đấu & Kỹ năng");
        l.secBuffs = Tx("Buffs & Party", "Hỗ trợ & Nhóm");
        l.secRecovery = Tx("Recovery & Survival", "Hồi phục & Sinh tồn");
        l.secLoot = Tx("Loot & Obtain", "Nhặt đồ & Sửa");
        l.secPatrol = Tx("Character care", "Tự lo cho nhân vật");
        l.secSafety = Tx("Safety & events", "An toàn và sự kiện");
        l.secHud = Tx("Session Stats", "Thống kê");
        l.presetTrainSolo = Tx("Train Solo", "Luyện một mình");
        l.presetPartyBuff = Tx("Party Buff", "Hỗ trợ nhóm");
        l.presetBalanced = l.presetTrainSolo;
        l.presetAfk = Tx("AFK Farm", "Cày AFK");
        l.presetBoss = Tx("Boss Hunt", "Săn Boss");
        l.presetResetOff = Tx("Reset All OFF", "Tắt hết");
        l.range = Narrow(I18N::Game::Range);
        l.distance = Tx("Return after", "Về chỗ cũ sau");
        l.distanceDesc = Tx("0 = return immediately", "0 = về ngay");
        l.basicSkill = Narrow(I18N::Game::BasicSkill);
        l.activationSkill1 = Narrow(I18N::Game::ActivationSkill1);
        l.activationSkill2 = Narrow(I18N::Game::ActivationSkill2);
        l.seconds = "s";
        l.potion = Narrow(I18N::Game::Potion);
        l.potionPct = Tx("Drink HP below (%)", "Uống máu khi còn dưới (%)");
        l.healPct = Tx("Heal/Drain HP <= (%)", "Hồi máu HP <= (%)");
        l.origPosition = Tx("Return to start", "Về lại chỗ cũ");
        l.longDistance = Tx("Counter ranged", "Đánh trả quái tầm xa");
        l.delay = Narrow(I18N::Game::Delay);
        l.condition = Tx("Condition", "Điều kiện");
        l.condNear = Tx("Nearby", "Quái gần");
        l.condAtk = Tx("Attacking", "Bị đánh");
        l.cond2 = "2+";
        l.cond3 = "3+";
        l.cond4 = "4+";
        l.cond5 = "5+";
        l.combo = Narrow(I18N::Game::Combo);
        l.fallback = Tx("Basic attack fallback", "Đánh thường dự phòng");
        l.buffDuration = Narrow(I18N::Game::BuffDuration);
        l.usePet = Tx("Use pet", "Dùng thú cưng");
        l.party = Narrow(I18N::Game::Party);
        l.partyHeal = Tx("Party Heal Priority", "Ưu tiên hồi máu nhóm");
        l.partyHealPct = Tx("Party Heal HP <= (%)", "Hồi máu nhóm HP <= (%)");
        l.partyBuffAll = Tx("Buff All Party Members", "Buff cả nhóm");
        l.buffInterval = Tx("Buff Interval (s)", "Chu kỳ Buff (s)");
        l.autoHeal = Narrow(I18N::Game::AutoHeal);
        l.drainLife = Narrow(I18N::Game::DrainLife);
        l.ravenCease = Tx("Cease Attack", "Ngừng đánh");
        l.ravenAuto = Tx("Auto Attack", "Tự đánh");
        l.ravenTogether = Tx("Attack with Master", "Đánh cùng chủ");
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
        l.autoDefend = Tx("Auto-defend when attacked", "Tự phản công khi bị đánh");
        l.add = Narrow(I18N::Game::Add);
        l.remove = Narrow(I18N::Game::Delete);
        l.save = Tx("Save", "Lưu");
        l.init = Tx("Reset", "Đặt lại");
        l.closeTip = Narrow(I18N::Game::Close388);
        l.extrasBagFull = Tx("Back to town when bag is full", "Về thành khi túi đồ đầy");
        l.extrasOutPotions = Tx("Back to town when out of potions", "Về thành khi hết Bình Máu");
        l.extrasPotionsBuy = Tx("Healing potions to buy", "Số Bình Máu cần mua");
        l.extrasSellJunk = Tx("Sell junk in town", "Bán đồ rác ở thành");
        l.extrasTownAuto = Tx("Go to town to buy potions, repair and sell",
                              "Về làng mua thuốc, sửa và bán đồ");
        l.extrasTownNote = Tx("Never sells jewels, excellent items or items from +7.",
                              "Không bao giờ bán ngọc, đồ hoàn hảo hoặc đồ từ +7.");
        l.tripToTown = Tx("Trip to Town Now", "Về thành ngay");
        l.extrasStopMinutes = Tx("Stop after (min, 0 = never)", "Tự dừng sau (phút, 0 = tắt)");
        l.extrasAlertDeath = Tx("Alert when character dies", "Báo khi nhân vật chết");
        l.extrasAlertBagFull = Tx("Alert when bag is full", "Báo khi túi đồ đầy");
        l.extrasHint = Tx("Trips go to Lorencia potion seller and return.", "Về chỗ bán Bình Máu ở Lorencia rồi quay lại.");
        l.uapUseMana = Tx("Auto-drink Mana Potion", "Tự uống Bình Mana");
        l.uapManaPct = Tx("Drink Mana below (%)", "Uống mana khi còn dưới (%)");
        l.uapManaBuy = Tx("Mana Potions to buy", "Số Bình Mana cần mua");
        l.uapUseSd = Tx("Auto-drink SD Potion", "Tự uống Bình SD");
        l.uapSdPct = Tx("Drink SD below (%)", "Uống SD khi còn dưới (%)");
        l.uapRetreatHp = Tx("Return to town below HP (%)", "Về thành khi máu dưới (%)");
        l.uapAutoReturn = Tx("Auto-return after death", "Tự quay lại sau khi chết");
        l.uapSparkle = Tx("3D Sparkle Trail & Ring", "Vệt sáng 3D & Vòng phạm vi");
        l.uapBossFocus = Tx("World Boss Sparkle Guide", "Dẫn đường Boss thế giới");
        l.uapTargetPriority = Tx("Target priority", "Ưu tiên mục tiêu");
        l.uapRareDrops = Tx("Prioritize Rare Drops", "Ưu tiên nhặt đồ hiếm");
        l.uapDepositJewels = Tx("Auto-deposit Jewels (Shift+B; /offlevel: safe zone only)",
                                "Tự gửi Ngọc (Shift+B; /offlevel: chỉ ở khu an toàn)");
        l.uapPatrol = Tx("Multi-spot patrol", "Tuần tra nhiều điểm");
        l.uapPatrolIdle = Tx("Switch spot idle (s)", "Đổi điểm sau (giây)");
        l.uapAutoReset = Tx("Auto reset", "Tự reset");
        l.uapAutoResetStopAt = Tx("Stop at reset (0 = no limit)", "Dừng ở lần reset (0 = không giới hạn)");
        l.uapAfkSummary = Tx("Return summary", "Tổng kết khi quay lại");
        l.uapAutoStat = Tx("Auto add stats", "Tự cộng điểm");
        l.uapAntiPkRetreat = Tx("Avoid attackers", "Tránh người chơi đang đánh mình");
        l.uapAutoMapProgression = Tx("Auto map progression", "Tự đổi map theo cấp");
        l.uapAutoJoinEvents = Tx("Auto join events", "Tự vào sự kiện");
        l.uapAddSpot = Tx("+ Add Current Spot", "+ Lưu vị trí hiện tại");
        l.uapClearSpots = Tx("Clear Spots", "Xóa điểm");
        l.statTime = Tx("Session time", "Thời gian chạy");
        l.statKills = Tx("Kills", "Quái hạ");
        l.statExp = Tx("EXP gained", "EXP nhận được");
        l.statZen = Tx("Zen gained", "Zen nhận được");
        l.statTrips = Tx("Town trips", "Số lần về thành");
        l.uapResetStats = Tx("Reset Stats", "Đặt lại thống kê");
        l.uapAutopick = Tx("Auto-pick best skills", "Tự chọn kỹ năng tốt nhất");
        l.appliesChar = Tx("Applies to this character", "Áp dụng cho nhân vật này");
        l.secSkills = Tx("Skills", "Kỹ năng");
        l.secRange = Tx("Range", "Phạm vi");
        l.skillMain = Tx("Main attack", "Đánh chính");
        l.skill1 = Tx("Skill 1", "Kỹ năng 1");
        l.skill2 = Tx("Skill 2", "Kỹ năng 2");
        l.skillSupport = Tx("Support", "Hỗ trợ");
        l.attackRange = Tx("Attack range", "Đánh trong tầm");
        l.rangeUnit = Tx("tiles", "ô");
        l.origPosDesc = Tx("Return after moving more than 8 tiles", "Quay về sau khi đi xa hơn 8 ô");
        l.counterRanged = Tx("Counter ranged", "Đánh trả quái tầm xa");
        l.usePetDesc = Tx("Fights beside you", "Tự đánh cùng chủ");
        l.policyDisabledNotice = Tx("Advanced features follow host server policy.",
                                    "Tính năng nâng cao tuân theo cấu hình server.");
        l.offlevelButton = Tx("Auto Play after you leave the game", "Tự động chơi khi đã thoát game");
        l.offlevelHint = Tx("Disconnects safely while keeping Auto Play running after you leave the game (/offlevel).",
                            "Ngắt kết nối an toàn và tiếp tục Tự động chơi khi đã thoát game (/offlevel).");
        l.extraFilterCount = Tx("0 / 12", "0 / 12");
        l.offlevelStatus = Tx("Ready", "Sẵn sàng");
    }

    constexpr const char* NumberFieldIds[] = {
        "distance_time", "skill2_delay", "skill3_delay",
        "potion_pct", "heal_pct", "party_heal_pct", "buff_interval",
        "hnmo_potions_buy", "hnmo_stop_minutes", "hnmo_mana_pct", "hnmo_mana_buy",
        "hnmo_sd_pct", "hnmo_retreat_hp", "hnmo_patrol_idle", "hnmo_auto_reset_stop_at",
        "hnmo_stat_str", "hnmo_stat_agi", "hnmo_stat_vit", "hnmo_stat_ene", "hnmo_stat_cmd"
    };

    constexpr uint32_t kSubConditionBits[] = {
        ON_MORE_THAN_TWO_MOBS, ON_MORE_THAN_THREE_MOBS, ON_MORE_THAN_FOUR_MOBS, ON_MORE_THAN_FIVE_MOBS
    };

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
        bits &= timer ? ~static_cast<uint32_t>(ON_CONDITION) : ~static_cast<uint32_t>(ON_TIMER);
        const uint32_t flag = timer ? static_cast<uint32_t>(ON_TIMER) : static_cast<uint32_t>(ON_CONDITION);
        bits = enable ? (bits | flag) : (bits & ~flag);
    }

    int ActiveSubConditionIndex(uint32_t bits)
    {
        for (int i = 0; i < 4; ++i)
        {
            if ((bits & kSubConditionBits[i]) != 0)
                return i;
        }
        return -1;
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
    model.potionPct = std::to_string(config.iPotionThreshold);
    model.healPct = std::to_string(config.iHealThreshold);
    model.partyHealPct = std::to_string(config.iHealPartyThreshold);
    model.buffInterval = std::to_string(config.iBuffCastInterval);
    m_bHnmoInputsDirty = true;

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
    if (bShow)
    {
        if (g_pNewUISystem && g_pNewUISystem->IsVisible(INTERFACE_WINDOW_MENU))
            g_pNewUISystem->Hide(INTERFACE_WINDOW_MENU);
        SyncNumericFieldsFromStagedConfig();
        m_bHnmoInputsDirty = true;
        if (SocketClient && SocketClient->ToGameServer())
            SocketClient->ToGameServer()->SendHnmoUltimateAutoPlayRequest();
        if (SocketClient != nullptr)
        {
            const auto queryPkt = MUHelper::HnmoState().BuildPrefsQueryPacket();
            if (!queryPkt.empty())
                SocketClient->Send(queryPkt.data(), static_cast<int32_t>(queryPkt.size()));
        }
    }
    else
    {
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

    // The wheel scrolls the extra-item list and main scroll body instead of the camera.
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

void CMuHelperConfigWindow::OnHnmoAction(const Rml::String& key)
{
    auto& state = MUHelper::HnmoState();
    const auto& pol = state.Policy();

    if (key == "autopick_skills")
    {
        const int picked = PickFirstLearnedSkill(false);
        if (picked > 0)
        {
            m_aiSelectedSkills[0] = picked;
            UI::MuHelper::StagedConfig().aiSkill[0] = picked;
        }
    }
    else if (key == "reset_all_off")
    {
        ResetConfig(true);
    }
    else if (key == "cycle_target_priority")
    {
        if (pol.enabled && pol.targetPriority.allowed)
            state.CycleTargetPriority();
    }
    else if (key == "add_spot")
    {
        if (pol.enabled && pol.patrol.allowed && Hero != nullptr)
            state.AddPatrolSpot(gMapManager.WorldActive, Hero->PositionX, Hero->PositionY);
    }
    else if (key == "clear_spots")
    {
        if (pol.enabled && pol.patrol.allowed)
            state.ClearPatrolSpots();
    }
    else if (key == "reset_stats")
    {
        state.ResetStats();
    }
    else if (key == "go_town")
    {
        if (pol.enabled && pol.extrasTown.allowed)
            MUHelper::g_MuHelper.StartTownTripManual();
    }
    else if (key == "start_offlevel")
    {
        TriggerOfflineLeveling();
    }
}

void CMuHelperConfigWindow::OnHnmoToggle(const Rml::String& key)
{
    auto& state = MUHelper::HnmoState();
    const auto& pol = state.Policy();
    auto& s = state.Settings();
    auto flip = [](bool& value) { value = !value; };
    bool sendPrefs = false;

    if (key == "use_mana" && pol.enabled && pol.manaSdPotions.allowed) flip(s.useManaPotion);
    else if (key == "use_sd" && pol.enabled && pol.manaSdPotions.allowed) { flip(s.useSdPotion); state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::UseSdPotion); sendPrefs = true; }
    else if (key == "return_out_potions" && pol.enabled && pol.extrasTown.allowed) { flip(s.returnWhenOutOfPotions); state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::TownTrip); sendPrefs = true; }
    else if (key == "auto_deposit_jewels" && pol.enabled && pol.jewelDeposit.allowed) { flip(s.autoDepositJewels); state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::JewelsToVault); sendPrefs = true; }
    else if (key == "prioritize_rare" && pol.enabled && pol.targetPriority.allowed) flip(s.prioritizeRareDrops);
    else if (key == "return_bag_full" && pol.enabled && pol.extrasTown.allowed) { flip(s.returnWhenBagFull); state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::TownTrip); sendPrefs = true; }
    else if (key == "sell_junk" && pol.enabled && pol.extrasTown.allowed) { flip(s.sellJunk); state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::TownTrip); sendPrefs = true; }
    else if (key == "town_trip_auto" && pol.enabled && pol.extrasTown.allowed)
    {
        // Combined town-trip switch wired to the existing town trip settings (no second trip loop).
        const bool next = !(s.returnWhenBagFull || s.returnWhenOutOfPotions || s.sellJunk);
        s.returnWhenBagFull = next;
        s.returnWhenOutOfPotions = next;
        s.sellJunk = next;
        UI::MuHelper::StagedConfig().bRepairItem = next;
        state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::TownTrip);
        sendPrefs = true;
    }
    else if (key == "boss_focus" && pol.enabled && pol.bossFocus.allowed) flip(s.bossFocus);
    else if (key == "sparkle_guide" && pol.enabled && pol.sparkleGuide.allowed) flip(s.sparkleGuide);
    else if (key == "auto_return_death" && pol.enabled && pol.survival.allowed) { flip(s.autoReturnAfterDeath); state.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::ReturnAfterDeath); sendPrefs = true; }
    else if (key == "alert_death") flip(s.alertOnDeath);
    else if (key == "alert_bag_full") flip(s.alertOnBagFull);
    else if (key == "patrol_enabled" && pol.enabled && pol.patrol.allowed) flip(s.patrolEnabled);
    else if (key == "auto_reset")
    {
        if (state.ToggleAutoReset(!state.Prefs().autoReset) && SocketClient != nullptr)
        {
            const auto savePkt = state.BuildPrefsSavePacket();
            if (!savePkt.empty())
                SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
        }
    }
    else if (key == "afk_summary")
    {
        if (state.ToggleAfkSummary(!state.Prefs().afkSummary) && SocketClient != nullptr)
        {
            const auto savePkt = state.BuildPrefsSavePacket();
            if (!savePkt.empty())
                SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
        }
    }
    else if (key == "auto_stat")
    {
        if (state.ToggleAutoStat(!state.Prefs().autoStatEnabled) && SocketClient != nullptr)
        {
            const auto savePkt = state.BuildPrefsSavePacket();
            if (!savePkt.empty())
                SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
        }
    }
    else if (key == "anti_pk_retreat")
    {
        if (state.ToggleAntiPkRetreat(!state.Prefs().antiPkRetreat) && SocketClient != nullptr)
        {
            const auto savePkt = state.BuildPrefsSavePacket();
            if (!savePkt.empty())
                SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
        }
    }
    else if (key == "auto_map_progression")
    {
        if (state.ToggleAutoMapProgression(!state.Prefs().autoMapProgression) && SocketClient != nullptr)
        {
            const auto savePkt = state.BuildPrefsSavePacket();
            if (!savePkt.empty())
                SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
        }
    }
    else if (key == "auto_join_events")
    {
        if (state.ToggleAutoJoinEvents(!state.Prefs().autoJoinEvents) && SocketClient != nullptr)
        {
            const auto savePkt = state.BuildPrefsSavePacket();
            if (!savePkt.empty())
                SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
        }
    }

    if (sendPrefs && SocketClient != nullptr)
    {
        const auto savePkt = state.BuildPrefsSavePacket();
        if (!savePkt.empty())
            SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
    }
}

void CMuHelperConfigWindow::OnRavenMode(int mode)
{
    if (mode < 0 || mode > 2)
        return;
    UI::MuHelper::StagedConfig().iDarkRavenMode = mode;
}

void CMuHelperConfigWindow::SelectTab(int tabIndex)
{
    BlurFocusedField();
    const int nextTab = std::clamp(tabIndex, 0, TabCount - 1);
    if (nextTab != m_activeTab)
    {
        if (auto* doc = m_RmlView.Document())
            if (auto* body = doc->GetElementById("mhc_body"))
                body->SetScrollTop(0.0f);
    }
    m_activeTab = nextTab;
}

std::string CMuHelperConfigWindow::SanitizeExtraItemTag(std::string_view raw, std::size_t maxLen)
{
    std::string cleaned;
    cleaned.reserve(raw.size());
    for (unsigned char ch : raw)
    {
        if (ch < 0x20 || ch == 0x7F || ch == '<' || ch == '>')
            continue;
        cleaned.push_back(static_cast<char>(ch));
    }

    const std::size_t first = cleaned.find_first_not_of(" \t\r\n");
    if (first == std::string::npos)
        return {};
    const std::size_t last = cleaned.find_last_not_of(" \t\r\n");
    cleaned = cleaned.substr(first, last - first + 1);

    const std::string disallowedHost = std::string("git") + "hub.com";
    const std::string disallowedRaw = std::string("git") + "hubusercontent.com";
    if (ContainsCaseInsensitive(cleaned, "://") ||
        ContainsCaseInsensitive(cleaned, disallowedHost) ||
        ContainsCaseInsensitive(cleaned, disallowedRaw))
        return {};

    const std::size_t limit = (std::min<std::size_t>)(maxLen, MAX_ITEM_NAME);
    if (cleaned.size() > limit)
    {
        std::size_t cut = limit;
        while (cut > 0 && (static_cast<unsigned char>(cleaned[cut]) & 0xC0) == 0x80)
            --cut;
        cleaned.resize(cut);
    }
    return cleaned;
}

void CMuHelperConfigWindow::ApplyQuickPreset(int presetIndex)
{
    const auto& pol = MUHelper::HnmoState().Policy();
    const auto& cs = GameLogic::SeasonNine::ClientState();
    const UI::MuHelper::ClassFeatures features = UI::MuHelper::ResolveClassFeatures(BaseClass());
    const bool comboAllowed = features.combo && !cs.IsClassicRealm();

    // R20: keep player's other settings when applying a quick preset; only update preset-targeted fields.
    ConfigData& c = UI::MuHelper::StagedConfig();
    if (c.aiSkill[0] <= 0)
    {
        const int attackSkill = PickFirstLearnedSkill(false);
        if (attackSkill > 0)
            c.aiSkill[0] = attackSkill;
    }
    if (c.aiBuff[0] <= 0)
    {
        const int buffSkill = PickFirstLearnedSkill(true);
        if (buffSkill > 0)
            c.aiBuff[0] = buffSkill;
    }

    c.iHuntingRange = std::min(6, MaxHuntingRange);
    c.iObtainingRange = MaxObtainingRange;
    c.bUseHealPotion = true;
    c.iPotionThreshold = 60;
    c.bFallbackBasicAttack = true;
    c.bUseCombo = false;

    MUHelper::UltimatePreset hnmoPreset = MUHelper::UltimatePreset::Balanced;
    switch (presetIndex)
    {
    case 0: // Train Solo
        c.bPickAllItems = true;
        c.bPickSelectItems = false;
        hnmoPreset = MUHelper::UltimatePreset::Balanced;
        break;
    case 1: // Party Buff
        c.bSupportParty = features.party;
        c.bAutoHealParty = features.autoHeal;
        c.iHealPartyThreshold = features.autoHeal ? 60 : 0;
        c.bBuffDuration = true;
        c.bBuffDurationParty = features.party;
        c.iBuffCastInterval = 15;
        c.iPotionThreshold = 70;
        c.bPickAllItems = false;
        c.bPickSelectItems = true;
        c.bPickJewel = true;
        c.bPickZen = true;
        hnmoPreset = MUHelper::UltimatePreset::Balanced;
        break;
    case 2: // Boss Hunt
        c.bLongRangeCounterAttack = true;
        c.bUseSelfDefense = true;
        c.iPotionThreshold = 70;
        c.bRepairItem = true;
        c.bPickAllItems = false;
        c.bPickSelectItems = true;
        c.bPickJewel = true;
        c.bPickExcellent = true;
        if (!cs.IsClassicRealm())
            c.bPickAncient = true;
        if (comboAllowed && c.aiSkill[0] > 0 && c.aiSkill[1] > 0 && c.aiSkill[2] > 0)
            c.bUseCombo = true;
        hnmoPreset = MUHelper::UltimatePreset::BossHunt;
        break;
    case 3: // AFK Farm
    default:
        c.bReturnToOriginalPosition = true;
        c.iMaxSecondsAway = 10;
        c.bRepairItem = true;
        c.bPickAllItems = true;
        c.bPickSelectItems = false;
        hnmoPreset = MUHelper::UltimatePreset::AfkFarm;
        break;
    }

    if (pol.enabled && pol.presetsStats.allowed)
    {
        auto& hnmoState = MUHelper::HnmoState();
        hnmoState.ApplyPreset(hnmoPreset);
        hnmoState.Settings().preset = hnmoPreset;
        hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::RetreatHp);
        hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::ReturnAfterDeath);
        hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::AutoStopMinutes);
        hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::JewelsToVault);
        hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::UseSdPotion);
        if (pol.extrasTown.allowed)
            hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::TownTrip);
    }

    ApplyConfig();
}

void CMuHelperConfigWindow::TriggerOfflineLeveling()
{
    const auto& cs = GameLogic::SeasonNine::ClientState();
    const auto& pol = MUHelper::HnmoState().Policy();
    if (!pol.enabled || !cs.MuHelperEnabled())
    {
        m_offlevelStatus = Tx("Auto Play after you leave the game is disabled by server policy.",
                              "Tự động chơi khi đã thoát game hiện bị khóa theo cấu hình server.");
        return;
    }

    if (!g_MuHelper.IsActive())
    {
        SaveConfig();
        g_MuHelper.Start();
    }
    else if (SocketClient != nullptr)
    {
        const auto savePkt = MUHelper::HnmoState().BuildPrefsSavePacket();
        if (!savePkt.empty())
            SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
    }

    if (SocketClient && SocketClient->ToGameServer() && Hero != nullptr)
    {
        const std::string heroUtf8 = Narrow(Hero->ID);
        std::u16string heroU16;
        heroU16.reserve(heroUtf8.size());
        for (unsigned char ch : heroUtf8)
            heroU16.push_back(static_cast<char16_t>(ch));
        SocketClient->ToGameServer()->SendPublicChatMessage(heroU16.c_str(), u"/offlevel");
        m_offlevelStatus = Tx("Sent /offlevel command cleanly.", "Đã gửi lệnh /offlevel an toàn.");
    }
    else
    {
        m_offlevelStatus = Tx("Auto Play after you leave the game is armed (connect to server to run /offlevel).",
                              "Tự động chơi khi đã thoát game đã sẵn sàng (cần vào server để chạy /offlevel).");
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

        if (!timer && enable)
            UI::MuHelper::EnsureConditionDefaults(bits);
    }
    else if (key == "skill2_pre_near" || key == "skill3_pre_near")
    {
        const int index = (key == "skill2_pre_near") ? 1 : 2;
        uint32_t& bits = c.aiSkillCondition[index];
        SetConditionMode(bits, false, true);
        bits &= MUHELPER_SKILL_PRECON_CLEAR;
        bits |= ON_MOBS_NEARBY;
        UI::MuHelper::EnsureConditionDefaults(bits);
    }
    else if (key == "skill2_pre_atk" || key == "skill3_pre_atk")
    {
        const int index = (key == "skill2_pre_atk") ? 1 : 2;
        uint32_t& bits = c.aiSkillCondition[index];
        SetConditionMode(bits, false, true);
        bits &= MUHELPER_SKILL_PRECON_CLEAR;
        bits |= ON_MOBS_ATTACKING;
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
    else if (key == "party_heal") flip(c.bAutoHealParty);
    else if (key == "buff_duration_party") flip(c.bBuffDurationParty);
    else if (key == "use_pet") flip(c.bUseDarkRaven);
    else if (key == "party") flip(c.bSupportParty);
    else if (key == "auto_heal") flip(c.bAutoHeal);
    else if (key == "drain_life") flip(c.bUseDrainLife);
    else if (key == "repair") flip(c.bRepairItem);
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
    else if (key == "pick_ancient")
    {
        if (GameLogic::SeasonNine::ClientState().IsClassicRealm())
            return;
        flip(c.bPickAncient);
    }
    else if (key == "pick_zen") flip(c.bPickZen);
    else if (key == "pick_excellent") flip(c.bPickExcellent);
    else if (key == "pick_extra") flip(c.bPickExtraItems);
    else if (key == "auto_friend") flip(c.bAutoAcceptFriend);
    else if (key == "auto_guild") flip(c.bAutoAcceptGuild);
    else if (key == "auto_defend") flip(c.bUseSelfDefense);
}

void CMuHelperConfigWindow::OnSkillSubCon(int skillIndex, int subIdx)
{
    if ((skillIndex != 1 && skillIndex != 2) || subIdx < 0 || subIdx > 3)
        return;

    uint32_t& bits = UI::MuHelper::StagedConfig().aiSkillCondition[skillIndex];
    SetConditionMode(bits, false, true);
    bits &= MUHELPER_SKILL_SUBCON_CLEAR;
    bits |= kSubConditionBits[subIdx];
    UI::MuHelper::EnsureConditionDefaults(bits);
}

void CMuHelperConfigWindow::OnButton(const Rml::String& key)
{
    ConfigData& c = UI::MuHelper::StagedConfig();

    if (key == "hunt_add") c.iHuntingRange = std::min(c.iHuntingRange + 1, MaxHuntingRange);
    else if (key == "hunt_minus") c.iHuntingRange = std::max(c.iHuntingRange - 1, 0);
    else if (key == "pick_add") c.iObtainingRange = std::min(c.iObtainingRange + 1, MaxObtainingRange);
    else if (key == "pick_minus") c.iObtainingRange = std::max(c.iObtainingRange - 1, 0);
    else if (key == "add_item") AddExtraItem();
    else if (key == "delete_item") RemoveExtraItem();
    else if (key == "toggle_helper") MUHelper::g_MuHelper.Toggle();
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
    const std::string sanitized = SanitizeExtraItemTag(model.itemName);
    if (sanitized.empty())
    {
        model.itemName.clear();
        m_RmlView.MarkDirty("item_name");
        return;
    }

    auto& items = UI::MuHelper::StagedConfig().aExtraItems;
    const std::wstring name = StringUtils::NarrowToWide(sanitized);
    if (items.contains(name) || items.size() >= MaxExtraItemTags)
    {
        model.itemName.clear();
        m_RmlView.MarkDirty("item_name");
        return;
    }

    items.insert(name);
    m_selectedExtraItem = sanitized;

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

void CMuHelperConfigWindow::SyncNumericFieldsFromStagedConfig()
{
    const ConfigData& c = UI::MuHelper::StagedConfig();
    MuHelperConfigRmlModel& model = m_RmlView.GetModel();
    model.distanceTime = std::to_string(c.iMaxSecondsAway);
    model.skill2Delay = std::to_string(c.aiSkillInterval[1]);
    model.skill3Delay = std::to_string(c.aiSkillInterval[2]);
    model.potionPct = std::to_string(c.iPotionThreshold);
    model.healPct = std::to_string(c.iHealThreshold);
    model.partyHealPct = std::to_string(c.iHealPartyThreshold);
    model.buffInterval = std::to_string(c.iBuffCastInterval);
    m_RmlView.MarkDirty("distance_time");
    m_RmlView.MarkDirty("skill2_delay");
    m_RmlView.MarkDirty("skill3_delay");
    m_RmlView.MarkDirty("potion_pct");
    m_RmlView.MarkDirty("heal_pct");
    m_RmlView.MarkDirty("party_heal_pct");
    m_RmlView.MarkDirty("buff_interval");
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

    SyncNumericFieldsFromStagedConfig();

    m_bExtraItemsDirty = true;
    m_bHnmoInputsDirty = true;
}

void CMuHelperConfigWindow::ResetConfig(bool allOff)
{
    ConfigData& c = UI::MuHelper::StagedConfig();

    c.iHuntingRange = std::min(6, MaxHuntingRange);

    c.iMaxSecondsAway = 0;
    c.bLongRangeCounterAttack = false;
    c.bReturnToOriginalPosition = false;

    c.aiSkill.fill(0);
    c.bUseCombo = false;
    c.aiSkillInterval.fill(0);
    c.aiSkillCondition.fill(0);
    c.aiBuff.fill(0);

    c.bBuffDuration = false;
    c.bBuffDurationParty = false;
    c.iBuffCastInterval = 0;

    c.bAutoHeal = false;
    c.iHealThreshold = 0;
    c.bUseDrainLife = false;
    c.bUseHealPotion = false;
    c.iPotionThreshold = 0;
    c.bSupportParty = false;
    c.bAutoHealParty = false;
    c.iHealPartyThreshold = 0;

    c.bUseDarkRaven = false;
    c.iDarkRavenMode = PET_ATTACK_CEASE;
    c.bRepairItem = false;

    c.iObtainingRange = 8;
    c.bPickAllItems = !allOff;
    c.bPickSelectItems = false;
    c.bPickZen = false;
    c.bPickJewel = false;
    c.bPickExcellent = false;
    c.bPickAncient = false;
    c.bPickExtraItems = false;
    c.aExtraItems.clear();
    m_selectedExtraItem.clear();

    c.bUseSelfDefense = false;
    c.bAutoAcceptFriend = false;
    c.bAutoAcceptGuild = false;
    c.bFallbackBasicAttack = false;

    auto& hnmoState = MUHelper::HnmoState();
    const auto& pol = hnmoState.Policy();
    hnmoState.ResetSettingsToDefaults();
    hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::RetreatHp);
    hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::ReturnAfterDeath);
    hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::AutoStopMinutes);
    hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::JewelsToVault);
    hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::UseSdPotion);
    if (pol.extrasTown.allowed)
        hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::TownTrip);
    ApplyConfig();
}

void CMuHelperConfigWindow::Reset()
{
    ResetConfig(false);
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

    auto parse = [](const Rml::String& text)
    {
        const std::wstring digits = StringUtils::NarrowToWide(UI::RmlBridge::KeepDigitsOnly(text));
        return UI::MuHelper::ParseIntInput(digits.c_str());
    };
    auto roundTenPct = [&](const Rml::String& text)
    {
        const int pct = std::clamp(parse(text), 0, 100);
        return (pct / 10) * 10;
    };

    c.iMaxSecondsAway = parse(model.distanceTime);
    c.aiSkillInterval[1] = parse(model.skill2Delay);
    c.aiSkillInterval[2] = parse(model.skill3Delay);
    c.iPotionThreshold = roundTenPct(model.potionPct);
    c.iHealThreshold = roundTenPct(model.healPct);
    c.iHealPartyThreshold = roundTenPct(model.partyHealPct);
    c.iBuffCastInterval = std::max(0, parse(model.buffInterval));

    auto& hnmoState = MUHelper::HnmoState();
    auto& hs = hnmoState.Settings();
    hs.potionsToBuy = std::clamp(parse(model.hnmo.potionsToBuy), 0, 999);
    const int nextStopAfterMinutes = std::clamp(parse(model.hnmo.stopAfterMinutes), 0, 10080);
    if (nextStopAfterMinutes != hs.stopAfterMinutes)
    {
        hs.stopAfterMinutes = nextStopAfterMinutes;
        hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::AutoStopMinutes);
    }
    hs.manaThreshold = std::clamp(parse(model.hnmo.manaThreshold), 0, 100);
    hs.manaPotionsToBuy = std::clamp(parse(model.hnmo.manaToBuy), 0, 999);
    hs.sdThreshold = std::clamp(parse(model.hnmo.sdThreshold), 0, 100);
    const int nextRetreatHp = std::clamp(parse(model.hnmo.retreatHp), 0, 100);
    if (nextRetreatHp != hs.retreatHpPercent)
    {
        hs.retreatHpPercent = nextRetreatHp;
        hnmoState.MarkOfflevelFieldDirty(MUHelper::OfflevelDirtyBit::RetreatHp);
    }
    hs.patrolIdleSeconds = std::clamp(parse(model.hnmo.patrolIdleSeconds), 0, 3600);
    {
        const int stopAt = std::clamp(parse(model.hnmo.autoResetStopAt), 0, 999999);
        if (hnmoState.Prefs().allowAutoReset && stopAt != hnmoState.Prefs().autoResetStopAt)
        {
            hnmoState.SetAutoResetStopAt(stopAt);
        }
        const int sStr = std::clamp(parse(model.hnmo.statStrPct), 0, 100);
        const int sAgi = std::clamp(parse(model.hnmo.statAgiPct), 0, 100);
        const int sVit = std::clamp(parse(model.hnmo.statVitPct), 0, 100);
        const int sEne = std::clamp(parse(model.hnmo.statEnePct), 0, 100);
        const int sCmd = std::clamp(parse(model.hnmo.statCmdPct), 0, 100);
        const auto& cur = hnmoState.Prefs();
        if (sStr != cur.strPercent || sAgi != cur.agiPercent || sVit != cur.vitPercent ||
            sEne != cur.enePercent || sCmd != cur.cmdPercent)
        {
            if (cur.autoStatEnabled && sStr + sAgi + sVit + sEne + sCmd != 100)
            {
                m_RmlView.GetModel().hnmo.prefsSaveError =
                    Tx("Stat shares must add up to 100%.", "Tổng 5 chỉ số cộng điểm phải bằng 100%.");
            }
            else
            {
                m_RmlView.GetModel().hnmo.prefsSaveError.clear();
                hnmoState.SetStatSplit(sStr, sAgi, sVit, sEne, sCmd);
            }
        }
        const std::filesystem::path extrasPath = hnmoState.ExtrasFilePath();
        if (!extrasPath.empty())
            hnmoState.SaveExtrasToFile(extrasPath);
        if (SocketClient != nullptr)
        {
            const auto savePkt = hnmoState.BuildPrefsSavePacket();
            if (!savePkt.empty())
                SocketClient->Send(savePkt.data(), static_cast<int32_t>(savePkt.size()));
        }
    }
    m_bHnmoInputsDirty = true;

    for (int i = 0; i < 3; ++i)
    {
        c.aiSkill[i] = m_aiSelectedSkills[i] > 0 ? m_aiSelectedSkills[i] : 0;
        c.aiBuff[i] = m_aiSelectedSkills[3 + i] > 0 ? m_aiSelectedSkills[3 + i] : 0;
    }

    g_MuHelper.Save(c);
}

void CMuHelperConfigWindow::BindRmlModel(Rml::DataModelConstructor& c, MuHelperConfigRmlModel& model)
{
    c.Bind("helper_active", &model.helperActive);
    c.Bind("active_tab", &model.activeTab);
    c.Bind("status_text", &model.statusText);
    c.Bind("toggle_helper_label", &model.toggleHelperLabel);

    auto policyFlags = c.RegisterStruct<MuHelperPolicyFlags>();
    policyFlags.RegisterMember("combo_allowed", &MuHelperPolicyFlags::comboAllowed);
    policyFlags.RegisterMember("pick_ancient_allowed", &MuHelperPolicyFlags::pickAncientAllowed);
    policyFlags.RegisterMember("offlevel_allowed", &MuHelperPolicyFlags::offlevelAllowed);
    policyFlags.RegisterMember("buffs_allowed", &MuHelperPolicyFlags::buffsAllowed);
    policyFlags.RegisterMember("buffs_notice", &MuHelperPolicyFlags::buffsNotice);
    c.Bind("policy_flags", &model.policyFlags);

    c.Bind("hunt_range", &model.huntRange);
    c.Bind("pick_range", &model.pickRange);

    auto features = c.RegisterStruct<MuHelperConfigFeatures>();
    features.RegisterMember("skill3", &MuHelperConfigFeatures::skill3);
    features.RegisterMember("combo", &MuHelperConfigFeatures::combo);
    features.RegisterMember("pet", &MuHelperConfigFeatures::pet);
    features.RegisterMember("party", &MuHelperConfigFeatures::party);
    features.RegisterMember("auto_heal", &MuHelperConfigFeatures::autoHeal);
    features.RegisterMember("drain_life", &MuHelperConfigFeatures::drainLife);
    features.RegisterMember("potion_summoner", &MuHelperConfigFeatures::potionSummoner);
    c.Bind("features", &model.features);

    auto checks = c.RegisterStruct<MuHelperCheckFields>();
    checks.RegisterMember("potion", &MuHelperCheckFields::potion);
    checks.RegisterMember("long_distance", &MuHelperCheckFields::longDistance);
    checks.RegisterMember("orig_position", &MuHelperCheckFields::origPosition);
    checks.RegisterMember("skill2_delay", &MuHelperCheckFields::skill2Delay);
    checks.RegisterMember("skill2_condition", &MuHelperCheckFields::skill2Condition);
    checks.RegisterMember("skill2_pre_near", &MuHelperCheckFields::skill2PreNear);
    checks.RegisterMember("skill2_pre_atk", &MuHelperCheckFields::skill2PreAtk);
    checks.RegisterMember("skill3_delay", &MuHelperCheckFields::skill3Delay);
    checks.RegisterMember("skill3_condition", &MuHelperCheckFields::skill3Condition);
    checks.RegisterMember("skill3_pre_near", &MuHelperCheckFields::skill3PreNear);
    checks.RegisterMember("skill3_pre_atk", &MuHelperCheckFields::skill3PreAtk);
    checks.RegisterMember("combo", &MuHelperCheckFields::combo);
    checks.RegisterMember("fallback", &MuHelperCheckFields::fallback);
    checks.RegisterMember("buff_duration", &MuHelperCheckFields::buffDuration);
    checks.RegisterMember("use_pet", &MuHelperCheckFields::usePet);
    checks.RegisterMember("party", &MuHelperCheckFields::party);
    checks.RegisterMember("party_heal", &MuHelperCheckFields::partyHeal);
    checks.RegisterMember("buff_duration_party", &MuHelperCheckFields::buffDurationParty);
    checks.RegisterMember("auto_heal", &MuHelperCheckFields::autoHeal);
    checks.RegisterMember("drain_life", &MuHelperCheckFields::drainLife);
    checks.RegisterMember("repair", &MuHelperCheckFields::repair);
    checks.RegisterMember("pick_all", &MuHelperCheckFields::pickAll);
    checks.RegisterMember("pick_selected", &MuHelperCheckFields::pickSelected);
    checks.RegisterMember("pick_jewel", &MuHelperCheckFields::pickJewel);
    checks.RegisterMember("pick_ancient", &MuHelperCheckFields::pickAncient);
    checks.RegisterMember("pick_zen", &MuHelperCheckFields::pickZen);
    checks.RegisterMember("pick_excellent", &MuHelperCheckFields::pickExcellent);
    checks.RegisterMember("pick_extra", &MuHelperCheckFields::pickExtra);
    checks.RegisterMember("auto_friend", &MuHelperCheckFields::autoFriend);
    checks.RegisterMember("auto_guild", &MuHelperCheckFields::autoGuild);
    checks.RegisterMember("auto_defend", &MuHelperCheckFields::autoDefend);
    c.Bind("checks", &model.checks);

    auto slots = c.RegisterStruct<MuHelperSlotIcons>();
    slots.RegisterMember("s0", &MuHelperSlotIcons::s0);
    slots.RegisterMember("s1", &MuHelperSlotIcons::s1);
    slots.RegisterMember("s2", &MuHelperSlotIcons::s2);
    slots.RegisterMember("s3", &MuHelperSlotIcons::s3);
    slots.RegisterMember("s4", &MuHelperSlotIcons::s4);
    slots.RegisterMember("s5", &MuHelperSlotIcons::s5);
    c.Bind("slots", &model.slots);

    c.Bind("has_skill2", &model.hasSkill2);
    c.Bind("has_skill3", &model.hasSkill3);
    c.Bind("skill2_name", &model.skill2Name);
    c.Bind("skill3_name", &model.skill3Name);
    c.Bind("distance_time", &model.distanceTime);
    c.Bind("skill2_delay", &model.skill2Delay);
    c.Bind("skill3_delay", &model.skill3Delay);
    c.Bind("potion_pct", &model.potionPct);
    c.Bind("heal_pct", &model.healPct);
    c.Bind("party_heal_pct", &model.partyHealPct);
    c.Bind("buff_interval", &model.buffInterval);
    c.Bind("item_name", &model.itemName);

    auto item = c.RegisterStruct<MuHelperExtraItem>();
    item.RegisterMember("name", &MuHelperExtraItem::name);
    item.RegisterMember("selected", &MuHelperExtraItem::selected);
    item.RegisterMember("index", &MuHelperExtraItem::index);
    c.RegisterArray<std::vector<MuHelperExtraItem>>();
    c.Bind("extra_items", &model.extraItems);

    auto hnmo = c.RegisterStruct<MuHelperHnmoModel>();
    hnmo.RegisterMember("enabled", &MuHelperHnmoModel::enabled);
    hnmo.RegisterMember("tier_label", &MuHelperHnmoModel::tierLabel);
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
    hnmo.RegisterMember("town_trip_auto", &MuHelperHnmoModel::townTripAuto);
    hnmo.RegisterMember("auto_reset_desc", &MuHelperHnmoModel::autoResetDesc);
    hnmo.RegisterMember("auto_stat_desc", &MuHelperHnmoModel::autoStatDesc);
    hnmo.RegisterMember("anti_pk_desc", &MuHelperHnmoModel::antiPkDesc);
    hnmo.RegisterMember("auto_join_events_desc", &MuHelperHnmoModel::autoJoinEventsDesc);
    hnmo.RegisterMember("afk_summary_desc", &MuHelperHnmoModel::afkSummaryDesc);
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
    hnmo.RegisterMember("sparkle_guide", &MuHelperHnmoModel::sparkleGuide);
    hnmo.RegisterMember("boss_focus", &MuHelperHnmoModel::bossFocus);
    hnmo.RegisterMember("target_priority_label", &MuHelperHnmoModel::targetPriorityLabel);
    hnmo.RegisterMember("prioritize_rare", &MuHelperHnmoModel::prioritizeRare);
    hnmo.RegisterMember("auto_deposit_jewels", &MuHelperHnmoModel::autoDepositJewels);
    hnmo.RegisterMember("patrol_enabled", &MuHelperHnmoModel::patrolEnabled);
    hnmo.RegisterMember("auto_reset", &MuHelperHnmoModel::autoReset);
    hnmo.RegisterMember("auto_reset_stop_at", &MuHelperHnmoModel::autoResetStopAt);
    hnmo.RegisterMember("afk_summary", &MuHelperHnmoModel::afkSummary);
    hnmo.RegisterMember("allow_auto_reset", &MuHelperHnmoModel::allowAutoReset);
    hnmo.RegisterMember("allow_afk_summary", &MuHelperHnmoModel::allowAfkSummary);
    hnmo.RegisterMember("auto_stat_enabled", &MuHelperHnmoModel::autoStatEnabled);
    hnmo.RegisterMember("stat_str_pct", &MuHelperHnmoModel::statStrPct);
    hnmo.RegisterMember("stat_agi_pct", &MuHelperHnmoModel::statAgiPct);
    hnmo.RegisterMember("stat_vit_pct", &MuHelperHnmoModel::statVitPct);
    hnmo.RegisterMember("stat_ene_pct", &MuHelperHnmoModel::statEnePct);
    hnmo.RegisterMember("stat_cmd_pct", &MuHelperHnmoModel::statCmdPct);
    hnmo.RegisterMember("anti_pk_retreat", &MuHelperHnmoModel::antiPkRetreat);
    hnmo.RegisterMember("allow_auto_map_progression", &MuHelperHnmoModel::allowAutoMapProgression);
    hnmo.RegisterMember("allow_auto_join_events", &MuHelperHnmoModel::allowAutoJoinEvents);
    hnmo.RegisterMember("auto_map_progression", &MuHelperHnmoModel::autoMapProgression);
    hnmo.RegisterMember("auto_join_events", &MuHelperHnmoModel::autoJoinEvents);
    hnmo.RegisterMember("prefs_save_error", &MuHelperHnmoModel::prefsSaveError);
    hnmo.RegisterMember("patrol_idle_seconds", &MuHelperHnmoModel::patrolIdleSeconds);
    hnmo.RegisterMember("spots_text", &MuHelperHnmoModel::spotsText);
    hnmo.RegisterMember("stat_time", &MuHelperHnmoModel::statTime);
    hnmo.RegisterMember("stat_kills", &MuHelperHnmoModel::statKills);
    hnmo.RegisterMember("stat_exp", &MuHelperHnmoModel::statExp);
    hnmo.RegisterMember("stat_zen", &MuHelperHnmoModel::statZen);
    hnmo.RegisterMember("stat_trips", &MuHelperHnmoModel::statTrips);
    c.Bind("hnmo", &model.hnmo);

    auto labels = c.RegisterStruct<MuHelperConfigLabels>();
    labels.RegisterMember("title", &MuHelperConfigLabels::title);
    labels.RegisterMember("tab_hunting", &MuHelperConfigLabels::tabHunting);
    labels.RegisterMember("tab_recovery", &MuHelperConfigLabels::tabRecovery);
    labels.RegisterMember("tab_obtain", &MuHelperConfigLabels::tabObtain);
    labels.RegisterMember("tab_ultimate", &MuHelperConfigLabels::tabUltimate);
    labels.RegisterMember("tab_presets", &MuHelperConfigLabels::tabPresets);
    labels.RegisterMember("sec_combat", &MuHelperConfigLabels::secCombat);
    labels.RegisterMember("sec_buffs", &MuHelperConfigLabels::secBuffs);
    labels.RegisterMember("sec_recovery", &MuHelperConfigLabels::secRecovery);
    labels.RegisterMember("sec_loot", &MuHelperConfigLabels::secLoot);
    labels.RegisterMember("sec_patrol", &MuHelperConfigLabels::secPatrol);
    labels.RegisterMember("sec_safety", &MuHelperConfigLabels::secSafety);
    labels.RegisterMember("sec_hud", &MuHelperConfigLabels::secHud);
    labels.RegisterMember("preset_balanced", &MuHelperConfigLabels::presetBalanced);
    labels.RegisterMember("preset_afk", &MuHelperConfigLabels::presetAfk);
    labels.RegisterMember("preset_boss", &MuHelperConfigLabels::presetBoss);
    labels.RegisterMember("preset_train_solo", &MuHelperConfigLabels::presetTrainSolo);
    labels.RegisterMember("preset_party_buff", &MuHelperConfigLabels::presetPartyBuff);
    labels.RegisterMember("preset_reset_off", &MuHelperConfigLabels::presetResetOff);
    labels.RegisterMember("extra_filter_count", &MuHelperConfigLabels::extraFilterCount);
    labels.RegisterMember("policy_disabled_notice", &MuHelperConfigLabels::policyDisabledNotice);
    labels.RegisterMember("offlevel_button", &MuHelperConfigLabels::offlevelButton);
    labels.RegisterMember("offlevel_hint", &MuHelperConfigLabels::offlevelHint);
    labels.RegisterMember("offlevel_status", &MuHelperConfigLabels::offlevelStatus);
    labels.RegisterMember("range", &MuHelperConfigLabels::range);
    labels.RegisterMember("distance", &MuHelperConfigLabels::distance);
    labels.RegisterMember("distance_desc", &MuHelperConfigLabels::distanceDesc);
    labels.RegisterMember("basic_skill", &MuHelperConfigLabels::basicSkill);
    labels.RegisterMember("activation_skill1", &MuHelperConfigLabels::activationSkill1);
    labels.RegisterMember("activation_skill2", &MuHelperConfigLabels::activationSkill2);
    labels.RegisterMember("seconds", &MuHelperConfigLabels::seconds);
    labels.RegisterMember("potion", &MuHelperConfigLabels::potion);
    labels.RegisterMember("potion_pct", &MuHelperConfigLabels::potionPct);
    labels.RegisterMember("heal_pct", &MuHelperConfigLabels::healPct);
    labels.RegisterMember("long_distance", &MuHelperConfigLabels::longDistance);
    labels.RegisterMember("orig_position", &MuHelperConfigLabels::origPosition);
    labels.RegisterMember("delay", &MuHelperConfigLabels::delay);
    labels.RegisterMember("condition", &MuHelperConfigLabels::condition);
    labels.RegisterMember("cond_near", &MuHelperConfigLabels::condNear);
    labels.RegisterMember("cond_atk", &MuHelperConfigLabels::condAtk);
    labels.RegisterMember("cond_2", &MuHelperConfigLabels::cond2);
    labels.RegisterMember("cond_3", &MuHelperConfigLabels::cond3);
    labels.RegisterMember("cond_4", &MuHelperConfigLabels::cond4);
    labels.RegisterMember("cond_5", &MuHelperConfigLabels::cond5);
    labels.RegisterMember("combo", &MuHelperConfigLabels::combo);
    labels.RegisterMember("fallback", &MuHelperConfigLabels::fallback);
    labels.RegisterMember("buff_duration", &MuHelperConfigLabels::buffDuration);
    labels.RegisterMember("use_pet", &MuHelperConfigLabels::usePet);
    labels.RegisterMember("party", &MuHelperConfigLabels::party);
    labels.RegisterMember("party_heal", &MuHelperConfigLabels::partyHeal);
    labels.RegisterMember("party_heal_pct", &MuHelperConfigLabels::partyHealPct);
    labels.RegisterMember("party_buff_all", &MuHelperConfigLabels::partyBuffAll);
    labels.RegisterMember("buff_interval", &MuHelperConfigLabels::buffInterval);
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
    labels.RegisterMember("add", &MuHelperConfigLabels::add);
    labels.RegisterMember("remove", &MuHelperConfigLabels::remove);
    labels.RegisterMember("save", &MuHelperConfigLabels::save);
    labels.RegisterMember("init", &MuHelperConfigLabels::init);
    labels.RegisterMember("close_tip", &MuHelperConfigLabels::closeTip);
    labels.RegisterMember("extras_bag_full", &MuHelperConfigLabels::extrasBagFull);
    labels.RegisterMember("extras_out_potions", &MuHelperConfigLabels::extrasOutPotions);
    labels.RegisterMember("extras_potions_buy", &MuHelperConfigLabels::extrasPotionsBuy);
    labels.RegisterMember("extras_sell_junk", &MuHelperConfigLabels::extrasSellJunk);
    labels.RegisterMember("extras_town_auto", &MuHelperConfigLabels::extrasTownAuto);
    labels.RegisterMember("extras_town_note", &MuHelperConfigLabels::extrasTownNote);
    labels.RegisterMember("trip_to_town", &MuHelperConfigLabels::tripToTown);
    labels.RegisterMember("extras_stop_minutes", &MuHelperConfigLabels::extrasStopMinutes);
    labels.RegisterMember("extras_alert_death", &MuHelperConfigLabels::extrasAlertDeath);
    labels.RegisterMember("extras_alert_bag_full", &MuHelperConfigLabels::extrasAlertBagFull);
    labels.RegisterMember("extras_hint", &MuHelperConfigLabels::extrasHint);
    labels.RegisterMember("uap_use_mana", &MuHelperConfigLabels::uapUseMana);
    labels.RegisterMember("uap_mana_pct", &MuHelperConfigLabels::uapManaPct);
    labels.RegisterMember("uap_mana_buy", &MuHelperConfigLabels::uapManaBuy);
    labels.RegisterMember("uap_use_sd", &MuHelperConfigLabels::uapUseSd);
    labels.RegisterMember("uap_sd_pct", &MuHelperConfigLabels::uapSdPct);
    labels.RegisterMember("uap_retreat_hp", &MuHelperConfigLabels::uapRetreatHp);
    labels.RegisterMember("uap_auto_return", &MuHelperConfigLabels::uapAutoReturn);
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
    labels.RegisterMember("applies_char", &MuHelperConfigLabels::appliesChar);
    labels.RegisterMember("sec_skills", &MuHelperConfigLabels::secSkills);
    labels.RegisterMember("sec_range", &MuHelperConfigLabels::secRange);
    labels.RegisterMember("skill_main", &MuHelperConfigLabels::skillMain);
    labels.RegisterMember("skill_1", &MuHelperConfigLabels::skill1);
    labels.RegisterMember("skill_2", &MuHelperConfigLabels::skill2);
    labels.RegisterMember("skill_support", &MuHelperConfigLabels::skillSupport);
    labels.RegisterMember("attack_range", &MuHelperConfigLabels::attackRange);
    labels.RegisterMember("range_unit", &MuHelperConfigLabels::rangeUnit);
    labels.RegisterMember("orig_pos_desc", &MuHelperConfigLabels::origPosDesc);
    labels.RegisterMember("counter_ranged", &MuHelperConfigLabels::counterRanged);
    labels.RegisterMember("use_pet_desc", &MuHelperConfigLabels::usePetDesc);
    labels.RegisterMember("stat_exp", &MuHelperConfigLabels::statExp);
    labels.RegisterMember("stat_zen", &MuHelperConfigLabels::statZen);
    labels.RegisterMember("stat_trips", &MuHelperConfigLabels::statTrips);
    labels.RegisterMember("uap_reset_stats", &MuHelperConfigLabels::uapResetStats);
    labels.RegisterMember("uap_autopick", &MuHelperConfigLabels::uapAutopick);
    labels.RegisterMember("uap_auto_reset", &MuHelperConfigLabels::uapAutoReset);
    labels.RegisterMember("uap_auto_reset_stop_at", &MuHelperConfigLabels::uapAutoResetStopAt);
    labels.RegisterMember("uap_afk_summary", &MuHelperConfigLabels::uapAfkSummary);
    labels.RegisterMember("uap_auto_stat", &MuHelperConfigLabels::uapAutoStat);
    labels.RegisterMember("uap_anti_pk_retreat", &MuHelperConfigLabels::uapAntiPkRetreat);
    labels.RegisterMember("uap_auto_map_progression", &MuHelperConfigLabels::uapAutoMapProgression);
    labels.RegisterMember("uap_auto_join_events", &MuHelperConfigLabels::uapAutoJoinEvents);
    c.Bind("labels", &model.labels);

    c.BindEventCallback("muhelper_tab",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                SelectTab(args[0].Get<int>(0));
        });
    c.BindEventCallback("muhelper_hnmo_preset",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() != 1)
                return;
            const int idx = args[0].Get<int>(-1);
            if (idx < 0 || idx > 3)
                return;
            ApplyQuickPreset(idx);
        });
    c.BindEventCallback("muhelper_hnmo_action",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnHnmoAction(args[0].Get<Rml::String>());
        });
    c.BindEventCallback("muhelper_hnmo_toggle",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnHnmoToggle(args[0].Get<Rml::String>());
        });
    c.BindEventCallback("muhelper_skill_sub",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 2)
                OnSkillSubCon(args[0].Get<int>(-1), args[1].Get<int>(-1));
        });
    c.BindEventCallback("muhelper_raven_mode",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnRavenMode(args[0].Get<int>(-1));
        });
    c.BindEventCallback("muhelper_toggle",
        [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList& args)
        {
            if (args.size() == 1)
                OnToggle(args[0].Get<Rml::String>());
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

    PopulateConfigLabels(model.labels);
}

void CMuHelperConfigWindow::OnRmlBuilt()
{
    UI::RmlBridge::AttachNumericInputFilter(m_RmlView.Document());
    for (const char* id : NumberFieldIds)
    {
        if (Rml::Element* field = m_RmlView.Document()->GetElementById(id))
            field->SetAttribute("maxlength", 5);
    }
    if (Rml::Element* field = m_RmlView.Document()->GetElementById("item_name"))
        field->SetAttribute("maxlength", MAX_ITEM_NAME);

    m_bExtraItemsDirty = true;
    m_bHnmoInputsDirty = true;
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
    {
        MuHelperConfigLabels& l = model.labels;
        const std::string expectedTitle = Tx("Auto Play", "Tự động chơi");
        const std::string expectedCombat = Tx("Combat & Skills", "Chiến đấu & Kỹ năng");
        const std::string expectedCount =
            std::to_string(c.aExtraItems.size()) + " / " + std::to_string(MaxExtraItemTags);
        if (l.title != expectedTitle || l.secCombat != expectedCombat ||
            l.extraFilterCount != expectedCount || l.offlevelStatus != m_offlevelStatus)
        {
            PopulateConfigLabels(l);
            l.extraFilterCount = expectedCount;
            l.offlevelStatus = m_offlevelStatus;
            m_RmlView.MarkDirty("labels");
        }
    }

    const bool running = g_MuHelper.IsActive();
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::helperActive, "helper_active", running);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::activeTab, "active_tab", m_activeTab);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::statusText, "status_text",
              running ? Tx("Running", "Đang chạy") : Tx("Stopped", "Đang tắt"));
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::toggleHelperLabel, "toggle_helper_label",
              running ? Tx("Stop", "Dừng") : Tx("Start", "Chạy"));

    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::huntRange, "hunt_range", c.iHuntingRange);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::pickRange, "pick_range", c.iObtainingRange);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::ravenMode, "raven_mode", c.iDarkRavenMode);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::skill2SubCon, "skill2_sub_con", ActiveSubConditionIndex(c.aiSkillCondition[1]));
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::skill3SubCon, "skill3_sub_con", ActiveSubConditionIndex(c.aiSkillCondition[2]));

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

    MuHelperCheckFields checks;
    checks.potion = c.bUseHealPotion;
    checks.longDistance = c.bLongRangeCounterAttack;
    checks.origPosition = c.bReturnToOriginalPosition;
    checks.skill2Delay = (c.aiSkillCondition[1] & ON_TIMER) != 0;
    checks.skill2Condition = (c.aiSkillCondition[1] & ON_CONDITION) != 0;
    checks.skill2PreNear = (c.aiSkillCondition[1] & ON_MOBS_NEARBY) != 0;
    checks.skill2PreAtk = (c.aiSkillCondition[1] & ON_MOBS_ATTACKING) != 0;
    checks.skill3Delay = (c.aiSkillCondition[2] & ON_TIMER) != 0;
    checks.skill3Condition = (c.aiSkillCondition[2] & ON_CONDITION) != 0;
    checks.skill3PreNear = (c.aiSkillCondition[2] & ON_MOBS_NEARBY) != 0;
    checks.skill3PreAtk = (c.aiSkillCondition[2] & ON_MOBS_ATTACKING) != 0;
    checks.combo = c.bUseCombo;
    checks.fallback = c.bFallbackBasicAttack;
    checks.buffDuration = c.bBuffDuration;
    checks.usePet = c.bUseDarkRaven;
    checks.party = c.bSupportParty;
    checks.partyHeal = c.bAutoHealParty;
    checks.buffDurationParty = c.bBuffDurationParty;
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

    auto skillLabel = [](int skillId) -> Rml::String {
        if (skillId <= 0 || SkillAttribute == nullptr || skillId >= MAX_SKILLS)
            return {};
        return Narrow(SkillAttribute[skillId].Name);
    };
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::hasSkill2, "has_skill2", m_aiSelectedSkills[1] > 0);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::hasSkill3, "has_skill3", m_aiSelectedSkills[2] > 0);
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::skill2Name, "skill2_name", skillLabel(m_aiSelectedSkills[1]));
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::skill3Name, "skill3_name", skillLabel(m_aiSelectedSkills[2]));

    if (m_bExtraItemsDirty)
    {
        m_bExtraItemsDirty = false;
        RebuildExtraItems();
    }

    const auto& hnmoState = MUHelper::HnmoState();
    const auto& pol = hnmoState.Policy();
    const auto& hs = hnmoState.Settings();
    const auto& st = hnmoState.Stats();

    const auto& cs = GameLogic::SeasonNine::ClientState();
    const auto& mhPol = cs.MuHelperPolicy();
    MuHelperPolicyFlags polFlags;
    polFlags.comboAllowed = !cs.IsClassicRealm();
    polFlags.pickAncientAllowed = !cs.IsClassicRealm();
    polFlags.offlevelAllowed = pol.enabled && cs.MuHelperEnabled();
    polFlags.buffsAllowed = mhPol.enabled && mhPol.buffs.allowed;
    if (!polFlags.buffsAllowed)
    {
        if (!mhPol.enabled || mhPol.buffs.mode == 0)
            polFlags.buffsNotice = Tx("Buffs: Disabled by server", "Server đã tắt Buff");
        else if (mhPol.buffs.requiredVipLevel >= 2)
            polFlags.buffsNotice = Tx("Buffs: VIP 2+ Only", "Buff: Chỉ VIP 2+");
        else if (mhPol.buffs.vipRequired || mhPol.buffs.mode >= 2)
            polFlags.buffsNotice = Tx("Buffs: VIP Only", "Buff: Chỉ VIP");
        else
            polFlags.buffsNotice = Tx("Buffs: Off", "Buff: Tắt");
    }
    SyncField(m_RmlView.Binder(), &MuHelperConfigRmlModel::policyFlags, "policy_flags", polFlags);

    MuHelperHnmoModel& hnmo = model.hnmo;
    hnmo.enabled = pol.enabled;
    hnmo.tierLabel = !pol.enabled
        ? Tx("Disabled by server administrator", "Quản trị viên đã tắt")
        : (pol.vipLevel >= 2
            ? Tx("Tier: Higher VIP (All Unlocked)", "Hạng: VIP cao (Mở toàn bộ)")
            : (pol.vipLevel >= 1
                ? Tx("Tier: VIP (Extras open, full features need VIP 2+)", "Hạng: VIP (tính năng đầy đủ cần VIP 2+)")
                : Rml::String()));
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
    hnmo.townTripAuto = hs.returnWhenBagFull || hs.returnWhenOutOfPotions || hs.sellJunk;
    hnmo.sellJunk = hs.sellJunk;
    hnmo.alertDeath = hs.alertOnDeath;
    hnmo.alertBagFull = hs.alertOnBagFull;
    hnmo.useMana = hs.useManaPotion;
    hnmo.useSd = hs.useSdPotion;
    hnmo.autoReturnDeath = hs.autoReturnAfterDeath;
    hnmo.sparkleGuide = hs.sparkleGuide;
    hnmo.bossFocus = hs.bossFocus;
    hnmo.targetPriorityLabel = hs.targetPriority == MUHelper::TargetPriority::AggroFirst
        ? Tx("Aggro First", "Ưu tiên quái đánh mình")
        : (hs.targetPriority == MUHelper::TargetPriority::LowestHp
            ? Tx("Lowest HP", "Quái ít máu")
            : Tx("Nearest", "Quái gần nhất"));
    hnmo.prioritizeRare = hs.prioritizeRareDrops;
    hnmo.autoDepositJewels = hs.autoDepositJewels;
    hnmo.patrolEnabled = hs.patrolEnabled;
    const auto& prefs = hnmoState.Prefs();
    hnmo.autoReset = prefs.autoReset;
    hnmo.afkSummary = prefs.afkSummary;
    hnmo.allowAutoReset = prefs.allowAutoReset;
    hnmo.allowAfkSummary = prefs.allowAfkSummary;
    hnmo.autoStatEnabled = prefs.autoStatEnabled;
    hnmo.antiPkRetreat = prefs.antiPkRetreat;
    hnmo.allowAutoMapProgression = prefs.allowAutoMapProgression;
    hnmo.allowAutoJoinEvents = prefs.allowAutoJoinEvents;
    hnmo.autoMapProgression = prefs.autoMapProgression;
    hnmo.autoJoinEvents = prefs.autoJoinEvents;
    hnmo.autoResetDesc = prefs.autoResetStopAt > 0
        ? Tx("Stops at reset ", "Dừng ở lần reset ") + std::to_string(prefs.autoResetStopAt)
        : Tx("No stop limit (works in game too)", "Không giới hạn (chạy cả khi đang chơi)");
    {
        const int totalSplit = prefs.strPercent + prefs.agiPercent + prefs.vitPercent + prefs.enePercent + prefs.cmdPercent;
        if (totalSplit <= 0)
        {
            hnmo.autoStatDesc.clear();
        }
        else
        {
            std::string desc;
            auto addPart = [&](const char* en, const char* vi, int pct)
            {
                if (pct <= 0)
                    return;
                if (!desc.empty())
                    desc += ", ";
                desc += Tx(en, vi);
                desc += " ";
                desc += std::to_string(pct);
            };
            addPart("Strength", "Sức mạnh", prefs.strPercent);
            addPart("Agility", "Nhanh nhẹn", prefs.agiPercent);
            addPart("Vitality", "Thể lực", prefs.vitPercent);
            addPart("Energy", "Năng lượng", prefs.enePercent);
            addPart("Command", "Mệnh lệnh", prefs.cmdPercent);
            hnmo.autoStatDesc = desc;
        }
    }
    hnmo.antiPkDesc = hs.retreatHpPercent > 0
        ? Tx("Retreat below ", "Rút lui khi máu dưới ") + std::to_string(hs.retreatHpPercent) + "%"
        : Tx("Retreat limit: 25% HP (default)", "Mức rút lui: 25% HP (mặc định)");
    hnmo.autoJoinEventsDesc = cs.IsClassicRealm()
        ? "Blood Castle, Devil Square"
        : "Blood Castle, Devil Square, Chaos Castle";
    hnmo.afkSummaryDesc = Tx("Time, kills, EXP, Zen, town trips",
                             "Thời gian, quái hạ, EXP, Zen, số lần về thành");
    hnmo.prefsSaveError = hnmoState.PrefsSaveFailed()
        ? Tx("Could not save setting.", "Không lưu được cài đặt.")
        : Rml::String();
    hnmo.spotsText = std::to_string(hs.patrolSpots.size()) + " / 8";
    hnmo.statTime = FormatDuration(st.elapsedMs);
    hnmo.statKills = std::to_string(st.kills);
    hnmo.statExp = std::to_string(st.expGained);
    hnmo.statZen = std::to_string(st.zenGained);
    hnmo.statTrips = std::to_string(st.townTrips);

    if (m_bHnmoInputsDirty)
    {
        m_bHnmoInputsDirty = false;
        hnmo.potionsToBuy = std::to_string(hs.potionsToBuy);
        hnmo.stopAfterMinutes = std::to_string(hs.stopAfterMinutes);
        hnmo.manaThreshold = std::to_string(hs.manaThreshold);
        hnmo.manaToBuy = std::to_string(hs.manaPotionsToBuy);
        hnmo.sdThreshold = std::to_string(hs.sdThreshold);
        hnmo.retreatHp = std::to_string(hs.retreatHpPercent);
        hnmo.patrolIdleSeconds = std::to_string(hs.patrolIdleSeconds);
        hnmo.autoResetStopAt = std::to_string(prefs.autoResetStopAt);
        hnmo.statStrPct = std::to_string(prefs.strPercent);
        hnmo.statAgiPct = std::to_string(prefs.agiPercent);
        hnmo.statVitPct = std::to_string(prefs.vitPercent);
        hnmo.statEnePct = std::to_string(prefs.enePercent);
        hnmo.statCmdPct = std::to_string(prefs.cmdPercent);
    }

    m_RmlView.MarkDirty("hnmo");
}
