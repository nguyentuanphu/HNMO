#include "stdafx.h"
#include "GameLogic/Automation/Attack.h"
#include "GameLogic/Automation/HelperPickupFilter.h"
#include "GameLogic/Automation/Movement.h"
#include "GameLogic/Automation/Pickup.h"
#include "GameLogic/Automation/Skill.h"
#include "GameLogic/Combat/SkillExecution.h"
#include "GameLogic/Items/ItemCategories.h"
#include "GameLogic/Items/ShopRestrictions.h"
#include "Engine/Object/ZzzInventory.h"

#include <thread>
#include <atomic>
#include <chrono>
#include <cmath>
#include <limits>

#include "Engine/AI/ZzzAI.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInterface.h"
#include "Engine/Object/PlayerActionState.h"
#include "UI/Core/WindowSystem.h"
#include "Core/Utilities/Log/muConsoleDebug.h"
#include "Character/CharacterManager.h"
#include "GameLogic/Skills/SkillManager.h"
#include "GameLogic/Social/PartyManager.h"
#include "World/MapInfra/MapManager.h"
#include "Network/Server/WSclient.h"
#include "Scenes/SceneCore.h"

#include "MuHelper.h"
#include "MuHelperHnmoState.h"
#include "Render/Effects/ZzzEffect.h"
#include "Render/Terrain/ZzzLodTerrain.h"
#include "Data/GameConfig/GameConfig.h"
#include "Data/GameData/ItemData/ItemDatabase.h"
#include "Data/GameData/ItemData/ItemTagSet.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "UI/Chat/MessageType.h"
#include "UI/HUD/MoveCommandWindow.h"
#include "UI/NPCs/NPCShop.h"

constexpr int MAX_ACTIONABLE_DISTANCE = 10;
constexpr int DEFAULT_DURABILITY_THRESHOLD = 50;
constexpr auto PICKUP_RETRY_DELAY = std::chrono::seconds(1);
constexpr auto PICKUP_REQUEST_RETRY_DELAY = std::chrono::seconds(3);
constexpr int MAX_PICKUP_REQUESTS = 3;
constexpr auto TARGET_RETRY_DELAY = std::chrono::seconds(2);
constexpr auto TARGET_NO_HIT_TIMEOUT = std::chrono::seconds(5);
constexpr auto TARGET_MISS_ONLY_TIMEOUT = std::chrono::seconds(20);
constexpr auto TARGET_NO_HIT_COOLDOWN = std::chrono::seconds(15);
constexpr auto ATTACK_PAUSE_RESET_THRESHOLD = std::chrono::seconds(1);
constexpr int LOOTING_HEALTH_PERCENT = 35;
constexpr int FAR_TARGET_DISTANCE = 5;
constexpr int MELEE_THREAT_DISTANCE = 2;
constexpr float FINISH_TARGET_HEALTH = 0.3f;

SpinLock _targetsLock;
SpinLock _itemsLock;

// Movement/target globals are defined in ZzzInterface.cpp.
extern MovementSkill g_MovementSkill;
extern int SelectedCharacter;
extern int TargetX;
extern int TargetY;

namespace MUHelper
{
	MovementSkill& g_MovementSkill = ::g_MovementSkill;
	int& SelectedCharacter = ::SelectedCharacter;
	int& TargetX = ::TargetX;
	int& TargetY = ::TargetY;

    CMuHelper g_MuHelper;

    void CALLBACK CMuHelper::TimerProc(HWND hwnd, UINT uMsg, UINT_PTR idEvent, DWORD dwTime)
    {
        g_MuHelper.Tick(std::chrono::steady_clock::now());
    }

    void CMuHelper::Save(const ConfigData& config)
    {
        Load(config);

        PRECEIVE_MUHELPER_DATA netData;
        ConfigDataSerDe::Serialize(m_config, netData);

        SocketClient->ToGameServer()->SendMuHelperSaveDataRequest(reinterpret_cast<BYTE*>(&netData), sizeof(netData));
    }

    void CMuHelper::Load(const ConfigData& config)
    {
        m_attackSkills.Reset();
        m_config = config;
        m_iHuntingDistance = ComputeDistanceByRange(m_config.iHuntingRange);
        m_iObtainingDistance = ComputeDistanceByRange(m_config.iObtainingRange);
    }

    ConfigData CMuHelper::GetConfig() const {
        return m_config;
    }

    void CMuHelper::Toggle()
    {
        if (m_bActive)
        {
            TriggerStop();

            // Stop the client-driven bot immediately instead of waiting for the
            // server's status reply. After an auto-reconnect the server's new
            // session doesn't have the helper marked active, so it never replies
            // and the bot would otherwise keep running with no way to stop it.
            Stop();
        }
        else
        {
            TriggerStart();
        }
    }

    void CMuHelper::TriggerStart()
    {
        if (!Hero->SafeZone)
            SocketClient->ToGameServer()->SendMuHelperStatusChangeRequest(0);
    }

    void CMuHelper::TriggerStop()
    {
        if (SocketClient != nullptr && SocketClient->ToGameServer() != nullptr)
        {
            SocketClient->ToGameServer()->SendMuHelperStatusChangeRequest(1);
        }
    }

    void CMuHelper::Start()
    {
        if (m_bActive)
        {
            m_restartAfterTrip = false;
            return;
        }

        const bool fromTrip = std::exchange(m_restartAfterTrip, false);

        m_attackSkills.Reset();
        m_iTotalCost = 0;
        m_iComboState = 0;
        m_iCurrentBuffIndex = 0;
        m_iCurrentBuffPartyIndex = 0;
        m_iCurrentHealPartyIndex = 0;
        m_iCurrentTarget = -1;
        ResetNoHitTracking();
        m_iCurrentSkill = (ActionSkillType)m_config.aiSkill[0];
        m_iCurrentItem = MAX_ITEMS;
        m_itemRetryAt.clear();
        m_itemPickupRequests.clear();
        m_rarePickupRequested.clear();
        m_targetRetryAt.clear();
        m_lastStatsTickAt = std::chrono::steady_clock::now();
        m_hasLastExp = false;
        m_lastExp = 0;
        m_hasLastZen = false;
        m_lastZen = 0;
        m_posOriginal = { Hero->PositionX, Hero->PositionY };

        m_iSecondsElapsed = 0;
        m_iSecondsAway = 0;
        m_now = std::chrono::steady_clock::now();
        m_nextSecondAt = m_now + std::chrono::seconds(1);
        m_iNextBuffCastAt = 0;

        m_bTimerActivatedBuffOngoing = false;
        m_bPetActivated = false;
        m_nextManaPotionAt = {};
        m_nextSdPotionAt = {};
        m_bWasDead = (Hero != nullptr && Hero->Dead != 0);
        m_bBagFullAlerted = false;
        m_bSdUnsupportedAlerted = false;
        m_lastMonsterSeenAt = m_now;
        m_lastJewelDepositAt = {};
        m_pendingJewelDeposit = false;
        m_pendingJewelDepositAt = {};
        m_patrolIndex = 0;
        if (!fromTrip)
        {
            m_lastTownTripEndedAt = {};
            m_townTripBlockedUntilRestart = false;
        }
        m_trip = {};
        m_pendingDeathReturn = {};
        HnmoState().SetOnTrip(false);

        m_bActive = true;

        // Monsters already in view sent their packets before the helper listened.
        for (int i = 0; i < MAX_CHARACTERS_CLIENT; i++)
        {
            CHARACTER& character = CharactersClient[i];
            if (character.Object.Live && character.Dead == 0 && IsMonster(&character))
            {
                AddTarget(character.Key, false);
            }
        }

        g_ConsoleDebug->Write(MCD_NORMAL, L"[MU Helper] Started");
    }

    void CMuHelper::Stop()
    {
        m_bActive = false;
        m_restartAfterTrip = false;
        ResetNoHitTracking();
        g_ConsoleDebug->Write(MCD_NORMAL, L"[MU Helper] Stopped");
    }

    void CMuHelper::EndSession()
    {
        Stop();
        DeleteAllTargets();
        _itemsLock.lock();
        m_setItems.clear();
        m_itemRetryAt.clear();
        m_itemPickupRequests.clear();
        m_rarePickupRequested.clear();
        _itemsLock.unlock();
        m_targetRetryAt.clear();
        m_iCurrentTarget = -1;
        ResetNoHitTracking();
        m_iCurrentItem = MAX_ITEMS;
    }

    void CMuHelper::Tick(std::chrono::steady_clock::time_point now)
    {
        if (Hero == nullptr || SceneFlag != MAIN_SCENE)
        {
            return;
        }

        m_now = now;

        const bool bIsDead = (Hero->Dead != 0);
        if (bIsDead && !m_bWasDead && (m_bActive || m_trip.step != TripStep::None))
        {
            m_bWasDead = true;
            const auto& pol = HnmoState().Policy();
            const auto& hs = HnmoState().Settings();
            if (pol.enabled && hs.alertOnDeath)
            {
                EmitAlert(L"Auto play: your character died.", L"Tự động: nhân vật của bạn đã tử vong.");
            }

            if (pol.enabled && pol.survival.allowed && hs.autoReturnAfterDeath && m_trip.step == TripStep::None)
            {
                m_pendingDeathReturn = PendingDeathReturnState{
                    true,
                    GetCurrentMapId(),
                    Hero->PositionX,
                    Hero->PositionY,
                    {},
                };
                HnmoState().SetOnTrip(true, "pendingDeathReturn");
                StopForTrip();
            }
        }
        else if (!bIsDead)
        {
            m_bWasDead = false;
        }

        if (StepPendingDeathReturn(now))
        {
            return;
        }

        if (StepTrip(now))
        {
            return;
        }

        if (!m_bActive)
        {
            return;
        }

        if (m_lastStatsTickAt != std::chrono::steady_clock::time_point{} && now > m_lastStatsTickAt)
        {
            HnmoState().Stats().elapsedMs += static_cast<uint64_t>(
                std::chrono::duration_cast<std::chrono::milliseconds>(now - m_lastStatsTickAt).count());
        }
        m_lastStatsTickAt = now;

        if (CharacterAttribute != nullptr)
        {
            const uint64_t normalExp = CharacterAttribute->Experience;
            const uint64_t masterExp = Master_Level_Data.lMasterLevel_Experince > 0
                ? static_cast<uint64_t>(Master_Level_Data.lMasterLevel_Experince)
                : 0ULL;
            const uint64_t exp = normalExp + masterExp;
            if (m_hasLastExp && exp > m_lastExp)
            {
                HnmoState().Stats().expGained += (exp - m_lastExp);
            }
            m_lastExp = exp;
            m_hasLastExp = true;
        }

        if (CharacterMachine != nullptr)
        {
            const uint64_t zen = CharacterMachine->Gold;
            if (m_hasLastZen && zen > m_lastZen)
            {
                HnmoState().Stats().zenGained += (zen - m_lastZen);
            }
            m_lastZen = zen;
            m_hasLastZen = true;
        }

        if (Hero->SafeZone)
        {
            g_ConsoleDebug->Write(MCD_NORMAL, L"[MU Helper] Entered safezone. Stopping.");
            TriggerStop();
            return;
        }

        // Helper seconds follow the clock; timer callbacks run late or not at all when frames are slow.
        const bool bAway = ComputeDistanceBetween({Hero->PositionX, Hero->PositionY}, m_posOriginal) > 1;
        while (now >= m_nextSecondAt)
        {
            m_iSecondsElapsed++;
            m_iSecondsAway = bAway ? m_iSecondsAway + 1 : 0;
            m_nextSecondAt += std::chrono::seconds(1);
        }

        const int iStopMinutes = HnmoState().Settings().stopAfterMinutes;
        if (HnmoState().Policy().enabled && iStopMinutes > 0 && m_iSecondsElapsed >= iStopMinutes * 60)
        {
            EmitAlert(
                L"Auto play stopped after " + std::to_wstring(iStopMinutes) + L" minutes.",
                L"Tự động chơi đã dừng sau " + std::to_wstring(iStopMinutes) + L" phút.");
            TriggerStop();
            Stop();
            return;
        }

        Work();
    }

    void CMuHelper::Work()
    {
        try
        {
            if (!ActivatePet())
            {
                return;
            }

            // Emergency potions never wait behind actions that can.
            ConsumePotion();

            if (CheckLowHpRetreat())
            {
                return;
            }

            CheckBagFullAlert();

            bool full = IsBagFull();
            if (m_pendingJewelDeposit)
            {
                if (!HasJewelsInBag())
                {
                    m_pendingJewelDeposit = false;
                    HnmoState().Stats().jewelDeposits++;
                    EmitAlert(
                        L"Auto play: jewels deposited in the Jewel Bank.",
                        L"Tự động: đã gửi ngọc vào Ngân hàng ngọc.");
                    if (!full)
                    {
                        m_bBagFullAlerted = false;
                    }
                }
                else if ((m_now - m_pendingJewelDepositAt) >= std::chrono::seconds(5))
                {
                    m_pendingJewelDeposit = false;
                }
            }

            const auto& pol = HnmoState().Policy();
            const auto& hs = HnmoState().Settings();
            if (full && !m_pendingJewelDeposit && pol.enabled && pol.jewelDeposit.allowed && hs.autoDepositJewels && HasJewelsInBag()
                && (m_lastJewelDepositAt == std::chrono::steady_clock::time_point{}
                    || (m_now - m_lastJewelDepositAt) >= std::chrono::seconds(10)))
            {
                m_lastJewelDepositAt = m_now;
                if (DepositAllJewels())
                {
                    if (!HasJewelsInBag())
                    {
                        HnmoState().Stats().jewelDeposits++;
                        EmitAlert(
                            L"Auto play: jewels deposited in the Jewel Bank.",
                            L"Tự động: đã gửi ngọc vào Ngân hàng ngọc.");
                        full = IsBagFull();
                        if (!full)
                        {
                            m_bBagFullAlerted = false;
                        }
                    }
                    else
                    {
                        m_pendingJewelDeposit = true;
                        m_pendingJewelDepositAt = m_now;
                    }
                }
            }

            const bool outOfPotions = (CountHealingPotions() == 0);
            if (TryStartTownTrip(full, outOfPotions))
            {
                return;
            }

            if (!Buff())
            {
                return;
            }

            if (!RecoverHealth())
            {
                return;
            }

            // Surviving comes before loot, as in the web game and in the offline sessions of the server.
            const bool bTooWeakForLoot = IsLowHealthForLooting();

            // A drop already walked to is picked up before regrouping; otherwise a short return delay turns
            // every loot walk into a round trip. Regrouping still comes before choosing more loot.
            if (!bTooWeakForLoot && m_iCurrentItem != MAX_ITEMS && !ObtainItem())
            {
                return;
            }

            if (!Regroup())
            {
                return;
            }

            if (!bTooWeakForLoot && !ObtainItem())
            {
                return;
            }

            StepPatrol();

            Attack();

            RepairEquipments();
        }
        catch (...)
        {
            g_ConsoleDebug->Write(MCD_NORMAL, L"[MU Helper] Exception occurred. Ignoring...");
        }
    }

    void CMuHelper::AddTarget(int iTargetId, bool bIsAttacking)
    {
        if (!m_bActive)
        {
            return;
        }

        CHARACTER* pTarget = FindCharacterByKey(iTargetId);
        if (!pTarget || pTarget == Hero)
        {
            return;
        }

        int iDistance = ComputeDistanceFromTarget(pTarget);

        if ((iDistance > m_iHuntingDistance) && !(bIsAttacking && m_config.bLongRangeCounterAttack))
        {
            return;
        }

        _targetsLock.lock();

        m_setTargets.insert(iTargetId);

        if (bIsAttacking)
        {
            m_setTargetsAttacking.insert(iTargetId);
        }

        _targetsLock.unlock();

        // Only an attack on the hero may redirect combat; a sighting must not.
        if (bIsAttacking && m_config.bUseSelfDefense && IsMonster(pTarget) && !IsTargetCoolingDown(iTargetId))
        {
            m_iCurrentTarget = iTargetId;
        }
    }

    void CMuHelper::DeleteTarget(int iTargetId)
    {
        _targetsLock.lock();

        m_setTargets.erase(iTargetId);
        m_setTargetsAttacking.erase(iTargetId);

        _targetsLock.unlock();

        if (iTargetId == m_iCurrentTarget)
        {
            m_iCurrentTarget = -1;
        }
        if (iTargetId == m_iNoHitTarget)
        {
            ResetNoHitTracking();
        }
    }

    void CMuHelper::ResetNoHitTracking()
    {
        m_iNoHitTarget = -1;
        m_noHitStartedAt = {};
        m_awaitingAnswerSince = {};
        m_lastAttackCallAt = {};
    }

    void CMuHelper::MarkTargetAttacked(int iTargetId)
    {
        if (iTargetId == -1)
        {
            return;
        }
        if (m_iNoHitTarget != iTargetId)
        {
            m_iNoHitTarget = iTargetId;
            m_noHitStartedAt = m_now;
            m_awaitingAnswerSince = m_now;
        }
        else
        {
            if (m_noHitStartedAt == std::chrono::steady_clock::time_point{})
            {
                m_noHitStartedAt = m_now;
            }
            if (m_awaitingAnswerSince == std::chrono::steady_clock::time_point{})
            {
                m_awaitingAnswerSince = m_now;
            }
        }
    }

    void CMuHelper::ForgetTargetWithCooldown(int iTargetId, std::chrono::steady_clock::duration cooldown)
    {
        DeleteTarget(iTargetId);
        m_targetRetryAt[iTargetId] = m_now + cooldown;
    }

    // An unreachable monster is re-added by its next packet; the cooldown stops the nearest-target pick from
    // choosing it again on every tick while reachable ones wait.
    void CMuHelper::ForgetTarget(int iTargetId, bool bUnreachable)
    {
        if (bUnreachable)
        {
            ForgetTargetWithCooldown(iTargetId, TARGET_RETRY_DELAY);
        }
        else
        {
            DeleteTarget(iTargetId);
        }
    }

    bool CMuHelper::IsTargetCoolingDown(int iTargetId)
    {
        const auto retry = m_targetRetryAt.find(iTargetId);
        if (retry == m_targetRetryAt.end())
        {
            return false;
        }
        if (m_now < retry->second)
        {
            return true;
        }
        m_targetRetryAt.erase(retry);
        return false;
    }

    void CMuHelper::DeleteAllTargets()
    {
        _targetsLock.lock();

        m_setTargets.clear();
        m_setTargetsAttacking.clear();

        _targetsLock.unlock();

        ResetNoHitTracking();
    }

    int CMuHelper::ComputeDistanceByRange(int iRange)
    {
        return ComputeDistanceBetween({ 0, 0 }, { iRange, iRange });
    }

    int CMuHelper::ComputeDistanceFromTarget(CHARACTER* pTarget)
    {
        const POINT posHero = { Hero->PositionX, Hero->PositionY };

        const POINT posCurrent = { pTarget->PositionX, pTarget->PositionY };
        const POINT posNext    = { pTarget->TargetX,   pTarget->TargetY };

        return std::min(
            ComputeDistanceBetween(posHero, posCurrent),
            ComputeDistanceBetween(posHero, posNext)
        );
    }

    int CMuHelper::ComputeDistanceBetween(POINT posA, POINT posB)
    {
        int iDx = posA.x - posB.x;
        int iDy = posA.y - posB.y;

        return static_cast<int>(std::ceil(std::sqrt(iDx * iDx + iDy * iDy)));
    }

    int CMuHelper::GetCurrentMapId() const
    {
        return m_testHooks.currentMap ? m_testHooks.currentMap() : gMapManager.WorldActive;
    }

    bool CMuHelper::IsBossMonster(const CHARACTER* pTarget)
    {
        if (pTarget == nullptr)
        {
            return false;
        }

        switch (pTarget->MonsterIndex)
        {
        case MONSTER_GORGON:
        case MONSTER_BALROG:
        case MONSTER_HYDRA:
        case MONSTER_ZAIKAN:
        case MONSTER_RED_DRAGON:
        case MONSTER_ILLUSION_OF_KUNDUN_1:
        case MONSTER_ILLUSION_OF_KUNDUN_2:
        case MONSTER_ILLUSION_OF_KUNDUN_3:
        case MONSTER_ILLUSION_OF_KUNDUN_4:
        case MONSTER_ILLUSION_OF_KUNDUN_5:
        case MONSTER_ILLUSION_OF_KUNDUN_6:
        case MONSTER_ILLUSION_OF_KUNDUN_7:
        case MONSTER_EROHIM:
        case MONSTER_HELL_MAINE:
        case MONSTER_BALGASS:
        case MONSTER_NIGHTMARE:
        case MONSTER_MAYA_HAND_LEFT:
        case MONSTER_MAYA_HAND_RIGHT:
        case MONSTER_MAYA:
        case MONSTER_DARK_ELF:
        case MONSTER_SELUPAN:
        case MONSTER_MEDUSA:
        case MONSTER_GOLDEN_GOBLIN:
        case MONSTER_GOLDEN_TITAN:
        case MONSTER_GOLDEN_SOLDIER:
        case MONSTER_GOLDEN_DRAGON:
        case MONSTER_GOLDEN_LIZARD_KING:
        case MONSTER_GOLDEN_VEPAR:
        case MONSTER_GOLDEN_TANTALLOS:
        case MONSTER_GOLDEN_WHEEL:
        case MONSTER_GOLDEN_DARK_KNIGHT:
        case MONSTER_GOLDEN_DEVIL:
        case MONSTER_GOLDEN_STONE_GOLEM:
        case MONSTER_GOLDEN_CRUST:
        case MONSTER_GOLDEN_SATYROS:
        case MONSTER_GOLDEN_TWIN_TAIL:
        case MONSTER_GOLDEN_IRON_KNIGHT:
        case MONSTER_GOLDEN_NAPIN:
        case MONSTER_GOLDEN_GREAT_DRAGON:
        case MONSTER_GOLDEN_RABBIT:
            return true;
        default:
            return false;
        }
    }

    int CMuHelper::GetNearestTarget()
    {
        const auto& state = HnmoState();
        const auto& pol = state.Policy();
        const auto& hs = state.Settings();
        const TargetPriority priority = (pol.enabled && pol.targetPriority.allowed)
            ? hs.targetPriority
            : TargetPriority::Nearest;
        const bool focusBoss = pol.enabled && pol.bossFocus.allowed && hs.bossFocus;

        int iBestMonsterId = -1;
        bool bestIsBoss = false;
        double bestScore = std::numeric_limits<double>::infinity();
        int bestDistance = m_iHuntingDistance;

        std::set<int> setTargets;
        std::set<int> setAttacking;
        {
            _targetsLock.lock();
            setTargets = m_setTargets;
            setAttacking = m_setTargetsAttacking;
            _targetsLock.unlock();
        }

        for (const int& iMonsterId : setTargets)
        {
            int iIndex = FindCharacterIndex(iMonsterId);
            CHARACTER* pTarget = &CharactersClient[iIndex];

            if (!IsMonster(pTarget) || IsTargetCoolingDown(iMonsterId))
            {
                continue;
            }

            const int iDistance = ComputeDistanceFromTarget(pTarget);
            if (iDistance > m_iHuntingDistance)
            {
                continue;
            }

            const bool isBoss = focusBoss && IsBossMonster(pTarget);
            double score = static_cast<double>(iDistance);
            if (priority == TargetPriority::AggroFirst)
            {
                score = setAttacking.contains(iMonsterId)
                    ? static_cast<double>(iDistance)
                    : 1000.0 + static_cast<double>(iDistance);
            }
            else if (priority == TargetPriority::LowestHp)
            {
                score = pTarget->HealthStatus >= 0.0f
                    ? static_cast<double>(pTarget->HealthStatus) * 100.0
                    : 1000.0 + static_cast<double>(iDistance);
            }

            const bool better = (iBestMonsterId == -1)
                || (isBoss && !bestIsBoss)
                || (isBoss == bestIsBoss && (score < bestScore || (score == bestScore && iDistance < bestDistance)));
            if (better)
            {
                iBestMonsterId = iMonsterId;
                bestIsBoss = isBoss;
                bestScore = score;
                bestDistance = iDistance;
            }
        }

        return iBestMonsterId;
    }

    int CMuHelper::GetFarthestAttackingTarget()
    {
        int iFarthestMonsterId = -1;
        int iMaxDistance = -1;

        std::set<int> setTargets;
        {
            _targetsLock.lock();
            setTargets = m_setTargetsAttacking;
            _targetsLock.unlock();
        }

        for (const int& iMonsterId : setTargets)
        {
            int iIndex = FindCharacterIndex(iMonsterId);
            CHARACTER* pTarget = &CharactersClient[iIndex];

            if (!IsMonster(pTarget) || IsTargetCoolingDown(iMonsterId))
            {
                continue;
            }

            int iDistance = ComputeDistanceFromTarget(pTarget);
            if (iDistance > iMaxDistance)
            {
                iMaxDistance = iDistance;
                iFarthestMonsterId = iMonsterId;
            }
        }

        return iFarthestMonsterId;
    }

    void CMuHelper::CleanupTargets()
    {
        std::set<int> setTargets;
        {
            _targetsLock.lock();
            setTargets = m_setTargets;
            _targetsLock.unlock();
        }

        for (const int& iMonsterId : setTargets)
        {
            int iIndex = FindCharacterIndex(iMonsterId);
            if (iIndex == MAX_CHARACTERS_CLIENT)
            {
                DeleteTarget(iMonsterId);
                continue;
            }

            CHARACTER* pTarget = &CharactersClient[iIndex];
            if (pTarget->Dead > 0 || !pTarget->Object.Live)
            {
                DeleteTarget(iMonsterId);
            }
        }
    }

    // Out-of-range monsters stay tracked: one standing still sends no packet that would add it back.
    bool CMuHelper::IsWithinHuntingRange(int iTargetId)
    {
        CHARACTER* pTarget = FindCharacterByKey(iTargetId);
        if (pTarget == nullptr)
        {
            return false;
        }

        const bool bCounterAttack = m_config.bLongRangeCounterAttack && m_setTargetsAttacking.count(iTargetId) > 0;
        return bCounterAttack || ComputeDistanceFromTarget(pTarget) <= m_iHuntingDistance;
    }

    int CMuHelper::ActivatePet()
    {
        if (!m_config.bUseDarkRaven)
        {
            return 1;
        }

        if (m_bPetActivated)
        {
            return 1;
        }

        if (m_config.iDarkRavenMode == PET_ATTACK_CEASE)
        {
            SocketClient->ToGameServer()->SendPetCommandRequest(PetType::DarkRaven, PetCommandMode::Normal, 0xFFFF);
        }
        else if (m_config.iDarkRavenMode == PET_ATTACK_AUTO)
        {
            SocketClient->ToGameServer()->SendPetCommandRequest(PetType::DarkRaven, PetCommandMode::AttackRandom, 0xFFFF);
        }
        else if (m_config.iDarkRavenMode == PET_ATTACK_TOGETHER)
        {
            SocketClient->ToGameServer()->SendPetCommandRequest(PetType::DarkRaven, PetCommandMode::AttackWithOwner, 0xFFFF);
        }

        m_bPetActivated = true;
        return 1;
    }

    int CMuHelper::Buff()
    {
        if (!HasAssignedBuffSkill())
        {
            return 1;
        }

        if (m_config.bSupportParty && g_pPartyManager->IsPartyActive())
        {
            m_iCurrentBuffPartyIndex %= PartyNumber;

            PARTY_t* pMember = &Party[m_iCurrentBuffPartyIndex];
            CHARACTER* pChar = g_pPartyManager->GetPartyMemberChar(pMember);

            if (pChar != NULL
                && ComputeDistanceFromTarget(pChar) <= MAX_ACTIONABLE_DISTANCE)
            {
                StartTimedBuffRefresh(m_config.bBuffDurationParty);

                // A cast still under way keeps this member and buff for the next tick.
                if (!BuffTarget(pChar, (ActionSkillType)m_config.aiBuff[m_iCurrentBuffIndex]))
                {
                    return 0;
                }
            }

            m_iCurrentBuffPartyIndex = (m_iCurrentBuffPartyIndex + 1) % PartyNumber;
        }
        else
        {
            m_iCurrentBuffPartyIndex = 0;

            StartTimedBuffRefresh(m_config.bBuffDuration);

            if (!BuffTarget(Hero, (ActionSkillType)m_config.aiBuff[m_iCurrentBuffIndex]))
            {
                return 0;
            }
        }

        if (m_iCurrentBuffPartyIndex == 0)
        {
            m_iCurrentBuffIndex = (m_iCurrentBuffIndex + 1) % m_config.aiBuff.size();

            // Everyone has had every buff: a scheduled refresh is complete, and the next one counts from now.
            if (m_iCurrentBuffIndex == 0 && m_bTimerActivatedBuffOngoing)
            {
                m_bTimerActivatedBuffOngoing = false;
                m_iNextBuffCastAt = m_iSecondsElapsed + m_config.iBuffCastInterval;
            }
        }

        return 1;
    }

    void CMuHelper::StartTimedBuffRefresh(bool bRefreshOnExpiryOnly)
    {
        if (!bRefreshOnExpiryOnly && m_config.iBuffCastInterval != 0 && !m_bTimerActivatedBuffOngoing &&
            m_iSecondsElapsed >= m_iNextBuffCastAt)
        {
            m_bTimerActivatedBuffOngoing = true;
        }
    }

    int CMuHelper::BuffTarget(CHARACTER* pTargetChar, ActionSkillType iBuffSkill)
    {
        OBJECT* obj = &pTargetChar->Object;

        auto CastIfMissing = [&](bool bBuffActive, bool bTimerRespected, bool bNeedsTarget) -> int
        {
            if (!bBuffActive || (bTimerRespected && m_bTimerActivatedBuffOngoing))
                return SimulateSupportSkill(iBuffSkill, bNeedsTarget, pTargetChar->Key);
            return 1;
        };

        const ActionSkillType baseBuffSkill =
            gSkillManager.MasterSkillToBaseSkillIndex(static_cast<ActionSkillType>(iBuffSkill));
        switch (baseBuffSkill)
        {
        case AT_SKILL_ATTACK:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_Attack), true, true);

        case AT_SKILL_DEFENSE:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_Defense), true, true);

        case AT_SKILL_INFINITY_ARROW:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_InfinityArrow), false, false);

        case AT_SKILL_SOUL_BARRIER:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_WizDefense), true, true);

        case AT_SKILL_SWELL_LIFE:
            if (m_iComboState == 2)
            {
                return 1;
            }
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_Life), true, false);

        case AT_SKILL_EXPANSION_OF_WIZARDRY:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_SwellOfMagicPower), false, false);

        case AT_SKILL_ADD_CRITICAL:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_AddCriticalDamage), false, false);

        case AT_SKILL_ALICE_BERSERKER:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_Berserker), false, false);

        case AT_SKILL_ALICE_THORNS:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_Thorns), false, false);

        // Rage Fighter party buffs — self/party AoE, no explicit target needed.
        case AT_SKILL_ATT_UP_OURFORCES:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_Att_up_Ourforces), true, false);

        case AT_SKILL_HP_UP_OURFORCES:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_Hp_up_Ourforces), true, false);

        case AT_SKILL_DEF_UP_OURFORCES:
            return CastIfMissing(g_isCharacterBuff(obj, eBuff_Def_up_Ourforces), true, false);

        default:
            return 1;
        }
    }


    int CMuHelper::FindHealingPotionSlot() const
    {
        if (m_testHooks.findHealingPotionSlot)
        {
            return m_testHooks.findHealingPotionSlot();
        }

        return g_pMyInventory != nullptr ? g_pMyInventory->FindHealingItemIndex() : -1;
    }

    int CMuHelper::FindManaPotionSlot() const
    {
        if (m_testHooks.findManaPotionSlot)
        {
            return m_testHooks.findManaPotionSlot();
        }

        return g_pMyInventory != nullptr ? g_pMyInventory->FindManaItemIndex() : -1;
    }

    int CMuHelper::FindSdPotionSlot() const
    {
        if (m_testHooks.findSdPotionSlot)
        {
            return m_testHooks.findSdPotionSlot();
        }

        if (g_pMyInventory == nullptr)
        {
            return -1;
        }

        for (const int itemType : g_ItemDatabase.GetItemTypesWithTagInUseOrder(Data::Items::ItemTag::ShieldPotion))
        {
            const int iIndex = g_pMyInventory->FindItemReverseIndex(itemType);
            if (iIndex != -1)
            {
                return iIndex;
            }
        }

        return -1;
    }

    bool CMuHelper::IsBagFull() const
    {
        if (m_testHooks.isBagFull)
        {
            return m_testHooks.isBagFull();
        }

        return g_pMyInventory != nullptr && g_pMyInventory->FindEmptySlotIncludingExtensions(1, 1) == -1;
    }

    bool CMuHelper::CanBuyShopSlotIntoBag(int slot) const
    {
        if (!IsBagFull())
        {
            return true;
        }

        if (m_testHooks.isBagFull || g_pMyInventory == nullptr || g_pNPCShop == nullptr)
        {
            return false;
        }

        auto* ctrl = g_pNPCShop->GetInventoryCtrl();
        if (ctrl == nullptr)
        {
            return false;
        }

        ITEM* shopItem = ctrl->FindItem(slot);
        return shopItem != nullptr && g_pMyInventory->CanFitItemIncludingExtensions(shopItem);
    }

    void CMuHelper::UsePotionSlot(int iSlot)
    {
        if (m_testHooks.usePotionSlot)
        {
            m_testHooks.usePotionSlot(iSlot);
            return;
        }

        SendRequestUse(iSlot, 0);
    }

    int CMuHelper::CountHealingPotions() const
    {
        if (m_testHooks.countHealingPotions)
        {
            return m_testHooks.countHealingPotions();
        }

        if (g_pMyInventory == nullptr || g_pMyInventory->GetInventoryCtrl() == nullptr)
        {
            return FindHealingPotionSlot() != -1 ? 1 : 0;
        }

        auto* ctrl = g_pMyInventory->GetInventoryCtrl();
        int total = 0;
        const size_t n = ctrl->GetNumberOfItems();
        for (size_t i = 0; i < n; ++i)
        {
            const ITEM* item = ctrl->GetItem(static_cast<int>(i));
            if (item != nullptr && GameLogic::Items::IsHealingPotion(item))
            {
                total += (item->Durability > 0 ? item->Durability : 1);
            }
        }
        return total;
    }

    int CMuHelper::CountManaPotions() const
    {
        if (m_testHooks.countManaPotions)
        {
            return m_testHooks.countManaPotions();
        }

        if (g_pMyInventory == nullptr || g_pMyInventory->GetInventoryCtrl() == nullptr)
        {
            return FindManaPotionSlot() != -1 ? 1 : 0;
        }

        auto* ctrl = g_pMyInventory->GetInventoryCtrl();
        int total = 0;
        const size_t n = ctrl->GetNumberOfItems();
        for (size_t i = 0; i < n; ++i)
        {
            const ITEM* item = ctrl->GetItem(static_cast<int>(i));
            if (item != nullptr && GameLogic::Items::IsManaPotionType(item->Type))
            {
                total += (item->Durability > 0 ? item->Durability : 1);
            }
        }
        return total;
    }

    bool CMuHelper::HasJewelsInBag() const
    {
        if (m_testHooks.hasJewels)
        {
            return m_testHooks.hasJewels();
        }

        if (g_pMyInventory == nullptr || g_pMyInventory->GetInventoryCtrl() == nullptr)
        {
            return false;
        }

        auto* ctrl = g_pMyInventory->GetInventoryCtrl();
        const size_t n = ctrl->GetNumberOfItems();
        for (size_t i = 0; i < n; ++i)
        {
            const ITEM* item = ctrl->GetItem(static_cast<int>(i));
            if (item != nullptr && GameLogic::Items::IsJewelItem(item))
            {
                return true;
            }
        }
        return false;
    }

    bool CMuHelper::DepositAllJewels()
    {
        if (m_testHooks.depositAllJewels)
        {
            return m_testHooks.depositAllJewels();
        }

        if (SocketClient == nullptr || SocketClient->ToGameServer() == nullptr)
        {
            return false;
        }

        SocketClient->ToGameServer()->SendHnmoJewelBankCommand(3, 0, 0, u"");
        return true;
    }

    bool CMuHelper::TryWarpToMap(int mapId)
    {
        if (m_testHooks.warpToMap)
        {
            return m_testHooks.warpToMap(mapId);
        }

        if (mapId == 0)
        {
            return TryWarpToTown();
        }

        if (g_pMoveCommandWindow == nullptr || SocketClient == nullptr || SocketClient->ToGameServer() == nullptr)
        {
            return false;
        }

        const wchar_t* mapName = gMapManager.GetMapName(mapId);
        if (mapName == nullptr || mapName[0] == L'\0')
        {
            return false;
        }

        const int idx = g_pMoveCommandWindow->GetMapIndexFromMovereq(mapName);
        if (idx < 0 || !g_pMoveCommandWindow->CanMoveToMap(mapName))
        {
            return false;
        }

        SocketClient->ToGameServer()->SendWarpCommandRequest(
            g_pMoveCommandWindow->GetMoveCommandKey(),
            static_cast<uint16_t>(idx));
        return true;
    }

    int CMuHelper::WalkToCell(int x, int y)
    {
        if (m_testHooks.walkToWithResult)
        {
            return m_testHooks.walkToWithResult(x, y);
        }

        if (m_testHooks.walkTo)
        {
            m_testHooks.walkTo(x, y);
            return 0;
        }

        return static_cast<int>(GameLogic::Automation::WalkTo(x, y));
    }

    bool CMuHelper::IsShopOpen() const
    {
        if (m_testHooks.isShopOpen)
        {
            return m_testHooks.isShopOpen();
        }

        return g_pNewUISystem != nullptr && g_pNewUISystem->IsVisible(mu::ui::window::INTERFACE_NPCSHOP);
    }

    bool CMuHelper::IsShopSelling() const
    {
        if (m_testHooks.isSelling)
        {
            return m_testHooks.isSelling();
        }

        return g_pNPCShop != nullptr && g_pNPCShop->IsSellingItem();
    }

    bool CMuHelper::TalkToTownSeller()
    {
        if (m_testHooks.talkToSeller)
        {
            return m_testHooks.talkToSeller();
        }

        if (SocketClient == nullptr || SocketClient->ToGameServer() == nullptr)
        {
            return false;
        }

        for (int i = 0; i < MAX_CHARACTERS_CLIENT; ++i)
        {
            const CHARACTER& c = CharactersClient[i];
            if (c.Object.Live && c.MonsterIndex == 253)
            {
                SocketClient->ToGameServer()->SendTalkToNpcRequest(c.Key);
                return true;
            }
        }
        return false;
    }

    bool CMuHelper::IsJunkForTownSale(const ITEM* item)
    {
        if (item == nullptr || item->Type < 0)
        {
            return false;
        }

        const int group = item->Type / MAX_ITEM_INDEX;
        if (group < 0 || group > 11)
        {
            return false;
        }

        if (GameLogic::Items::IsAmmunition(item)
            || GameLogic::Items::IsHighValueItem(item)
            || GameLogic::Items::IsSellingBan(item)
            || GameLogic::Items::IsJewelItem(item)
            || GameLogic::Items::IsWingItem(item)
            || GameLogic::Items::IsHealingPotion(item)
            || GameLogic::Items::IsManaPotionType(item->Type))
        {
            return false;
        }

        if (item->Level >= 7
            || (item->ExcellentFlags & 0x3F) != 0
            || item->AncientDiscriminator != 0
            || item->SocketCount > 0
            || item->Jewel_Of_Harmony_Option != 0
            || item->option_380)
        {
            return false;
        }

        return true;
    }

    int CMuHelper::FindJunkSlot() const
    {
        if (m_testHooks.findJunkSlot)
        {
            return m_testHooks.findJunkSlot();
        }

        if (g_pMyInventory == nullptr || g_pMyInventory->GetInventoryCtrl() == nullptr)
        {
            return -1;
        }

        auto* ctrl = g_pMyInventory->GetInventoryCtrl();
        const size_t n = ctrl->GetNumberOfItems();
        for (size_t i = 0; i < n; ++i)
        {
            const ITEM* item = ctrl->GetItem(static_cast<int>(i));
            if (IsJunkForTownSale(item))
            {
                const int slot = MAX_EQUIPMENT_INDEX + item->y * ctrl->GetNumberOfColumn() + item->x;
                if (m_trip.skippedSellSlots.count(slot) == 0)
                {
                    return slot;
                }
            }
        }

        return -1;
    }

    void CMuHelper::SellBagSlot(int slot)
    {
        if (m_testHooks.sellItem)
        {
            m_testHooks.sellItem(slot);
            return;
        }

        if (SocketClient != nullptr && SocketClient->ToGameServer() != nullptr && slot >= MAX_EQUIPMENT_INDEX)
        {
            SocketClient->ToGameServer()->SendSellItemToNpcRequest(static_cast<BYTE>(slot));
            if (g_pNPCShop != nullptr)
            {
                g_pNPCShop->SetSellingItem(true);
            }
        }
    }

    int CMuHelper::FindShopHealingPotionSlot() const
    {
        if (m_testHooks.findShopHealingPotionSlot)
        {
            return m_testHooks.findShopHealingPotionSlot();
        }

        if (g_pNPCShop == nullptr || g_pNPCShop->GetInventoryCtrl() == nullptr)
        {
            return -1;
        }

        auto* ctrl = g_pNPCShop->GetInventoryCtrl();
        int bestSlot = -1;
        int bestType = -1;
        const size_t n = ctrl->GetNumberOfItems();
        for (size_t i = 0; i < n; ++i)
        {
            const ITEM* item = ctrl->GetItem(static_cast<int>(i));
            if (item != nullptr && GameLogic::Items::IsHealingPotion(item) && item->Type > bestType)
            {
                bestType = item->Type;
                bestSlot = item->y * ctrl->GetNumberOfColumn() + item->x;
            }
        }
        return bestSlot;
    }

    int CMuHelper::FindShopManaPotionSlot() const
    {
        if (m_testHooks.findShopManaPotionSlot)
        {
            return m_testHooks.findShopManaPotionSlot();
        }

        if (g_pNPCShop == nullptr || g_pNPCShop->GetInventoryCtrl() == nullptr)
        {
            return -1;
        }

        auto* ctrl = g_pNPCShop->GetInventoryCtrl();
        int bestSlot = -1;
        int bestType = -1;
        const size_t n = ctrl->GetNumberOfItems();
        for (size_t i = 0; i < n; ++i)
        {
            const ITEM* item = ctrl->GetItem(static_cast<int>(i));
            if (item != nullptr && GameLogic::Items::IsManaPotionType(item->Type) && item->Type > bestType)
            {
                bestType = item->Type;
                bestSlot = item->y * ctrl->GetNumberOfColumn() + item->x;
            }
        }
        return bestSlot;
    }

    void CMuHelper::BuyShopSlot(int slot)
    {
        if (m_testHooks.buyItem)
        {
            m_testHooks.buyItem(slot);
            return;
        }

        if (SocketClient != nullptr && SocketClient->ToGameServer() != nullptr && slot >= 0)
        {
            SocketClient->ToGameServer()->SendBuyItemFromNpcRequest(static_cast<BYTE>(slot));
        }
    }

    void CMuHelper::CloseNpcShop()
    {
        if (m_testHooks.closeShop)
        {
            m_testHooks.closeShop();
            return;
        }

        if (SocketClient != nullptr && SocketClient->ToGameServer() != nullptr)
        {
            SocketClient->ToGameServer()->SendCloseNpcRequest();
        }
        if (g_pNewUISystem != nullptr)
        {
            g_pNewUISystem->Hide(mu::ui::window::INTERFACE_NPCSHOP);
        }
    }

    void CMuHelper::StopForTrip()
    {
        if (m_testHooks.stopHelper)
        {
            m_testHooks.stopHelper();
            return;
        }

        TriggerStop();
        Stop();
    }

    void CMuHelper::RestartAfterTrip()
    {
        // In a safe zone no start is asked for: the next start is then the player's own.
        m_restartAfterTrip = m_testHooks.restartHelper || (Hero != nullptr && !Hero->SafeZone);
        if (m_testHooks.restartHelper)
        {
            m_testHooks.restartHelper();
            return;
        }

        TriggerStart();
    }

    bool CMuHelper::TryStartTownTrip(bool bagFull, bool outOfPotions)
    {
        if (m_townTripBlockedUntilRestart)
        {
            return false;
        }

        if (m_lastTownTripEndedAt != std::chrono::steady_clock::time_point{}
            && (m_now - m_lastTownTripEndedAt) < std::chrono::minutes(5))
        {
            return false;
        }

        const auto& pol = HnmoState().Policy();
        const auto& hs = HnmoState().Settings();
        if (!pol.enabled || !pol.extrasTown.allowed)
        {
            return false;
        }

        if (!((bagFull && hs.returnWhenBagFull) || (outOfPotions && hs.returnWhenOutOfPotions)))
        {
            return false;
        }

        return bagFull
            ? BeginTownTrip(L"Bag full: going to town to sell and buy potions.", L"Túi đồ đầy: đang về thành bán đồ và mua bình.")
            : BeginTownTrip(L"Out of potions: going to town to buy more.", L"Hết bình máu: đang về thành mua thêm.");
    }

    bool CMuHelper::StartTownTripManual()
    {
        const auto& pol = HnmoState().Policy();
        if (!pol.enabled || !pol.extrasTown.allowed || m_trip.step != TripStep::None)
        {
            return false;
        }

        // Auto play which was off stays off after the trip.
        const bool wasActive = m_bActive;
        if (!BeginTownTrip(L"Going to town to sell and buy potions.", L"Đang về thành bán đồ và mua bình."))
        {
            return false;
        }

        m_resumeAfterTrip = wasActive;
        return true;
    }

    bool CMuHelper::BeginTownTrip(const wchar_t* textEn, const wchar_t* textVi)
    {
        if (Hero == nullptr)
        {
            return false;
        }

        EmitAlert(textEn, textVi);
        StopForTrip();
        m_resumeAfterTrip = true;
        HnmoState().Stats().townTrips++;
        m_trip = TripState{
            TripStep::WarpToTown,
            GetCurrentMapId(),
            Hero->PositionX,
            Hero->PositionY,
            m_now,
            {},
            0,
            0,
        };
        HnmoState().SetOnTrip(true, "warpToTown");
        return true;
    }

    bool CMuHelper::StepPendingDeathReturn(std::chrono::steady_clock::time_point now)
    {
        if (!m_pendingDeathReturn.active)
        {
            return false;
        }

        if (Hero != nullptr && Hero->Dead == 0)
        {
            if (m_pendingDeathReturn.respawnedAt == std::chrono::steady_clock::time_point{})
            {
                m_pendingDeathReturn.respawnedAt = now;
            }
            else if ((now - m_pendingDeathReturn.respawnedAt) >= std::chrono::seconds(5))
            {
                const int map = m_pendingDeathReturn.returnMap;
                const int x = m_pendingDeathReturn.returnX;
                const int y = m_pendingDeathReturn.returnY;
                m_pendingDeathReturn = {};
                EmitAlert(
                    L"Auto play: respawned, returning to the hunting spot.",
                    L"Tự động: đã hồi sinh, đang quay lại bãi săn.");
                m_trip = TripState{
                    TripStep::WarpBack,
                    map,
                    x,
                    y,
                    now,
                    {},
                    0,
                    0,
                };
                HnmoState().SetOnTrip(true, "warpBack");
            }
        }

        return true;
    }

    bool CMuHelper::StepTrip(std::chrono::steady_clock::time_point now)
    {
        if (m_trip.step == TripStep::None)
        {
            return false;
        }

        if (Hero != nullptr && Hero->Dead != 0)
        {
            return true;
        }

        if ((now - m_trip.since) > std::chrono::seconds(90))
        {
            EmitAlert(
                L"Auto play: the trip to town took too long; stopped.",
                L"Tự động: chuyến về thành quá lâu; đã dừng.");
            m_lastTownTripEndedAt = now;
            m_trip = {};
            HnmoState().SetOnTrip(false);
            return true;
        }

        auto due = [this, now](std::chrono::milliseconds interval)
        {
            if (m_trip.lastAt != std::chrono::steady_clock::time_point{} && (now - m_trip.lastAt) < interval)
            {
                return false;
            }
            m_trip.lastAt = now;
            return true;
        };

        auto advance = [this](TripStep nextStep, const char* label)
        {
            m_trip.step = nextStep;
            m_trip.lastAt = {};
            HnmoState().SetOnTrip(true, label);
        };

        constexpr int kTownMap = 0;
        constexpr int kSellerX = 127;
        constexpr int kSellerY = 86;
        const auto& hs = HnmoState().Settings();

        switch (m_trip.step)
        {
        case TripStep::WarpToTown:
            if (GetCurrentMapId() != kTownMap)
            {
                if (due(std::chrono::milliseconds(15000)))
                {
                    TryWarpToMap(kTownMap);
                }
                return true;
            }
            advance(TripStep::WalkToSeller, "walkToSeller");
            return true;

        case TripStep::WalkToSeller:
        {
            const int dx = (Hero != nullptr) ? (Hero->PositionX - kSellerX) : 0;
            const int dy = (Hero != nullptr) ? (Hero->PositionY - kSellerY) : 0;
            if ((dx * dx + dy * dy) <= 9)
            {
                advance(TripStep::Talk, "talk");
                return true;
            }
            if (due(std::chrono::milliseconds(2000)))
            {
                WalkToCell(kSellerX, kSellerY);
            }
            return true;
        }

        case TripStep::Talk:
            if (IsShopOpen())
            {
                advance(hs.sellJunk ? TripStep::Sell : TripStep::Buy, hs.sellJunk ? "sell" : "buy");
                return true;
            }
            if (due(std::chrono::milliseconds(3000)))
            {
                TalkToTownSeller();
            }
            return true;

        case TripStep::Sell:
        {
            if (IsShopSelling())
            {
                return true;
            }
            const int junkSlot = FindJunkSlot();
            if (junkSlot >= 0 && m_trip.skippedSellSlots.count(junkSlot) == 0)
            {
                if (due(std::chrono::milliseconds(500)))
                {
                    if (m_trip.lastSellSlot == junkSlot)
                    {
                        m_trip.skippedSellSlots.insert(junkSlot);
                        m_trip.lastSellSlot = -1;
                        const int nextSlot = FindJunkSlot();
                        if (nextSlot >= 0 && m_trip.skippedSellSlots.count(nextSlot) == 0)
                        {
                            m_trip.lastSellSlot = nextSlot;
                            SellBagSlot(nextSlot);
                            return true;
                        }
                        advance(TripStep::Buy, "buy");
                        return true;
                    }
                    m_trip.lastSellSlot = junkSlot;
                    SellBagSlot(junkSlot);
                }
                return true;
            }
            advance(TripStep::Buy, "buy");
            return true;
        }

        case TripStep::Buy:
        {
            const int slot = FindShopHealingPotionSlot();
            if (slot < 0 || !CanBuyShopSlotIntoBag(slot) || CountHealingPotions() >= hs.potionsToBuy
                || m_trip.bought >= hs.potionsToBuy * 2)
            {
                if (hs.manaPotionsToBuy > 0)
                {
                    advance(TripStep::BuyMana, "buyMana");
                }
                else
                {
                    advance(TripStep::Close, "close");
                }
                return true;
            }
            if (due(std::chrono::milliseconds(400)))
            {
                BuyShopSlot(slot);
                m_trip.bought++;
            }
            return true;
        }

        case TripStep::BuyMana:
        {
            const int slot = FindShopManaPotionSlot();
            if (slot < 0 || !CanBuyShopSlotIntoBag(slot) || CountManaPotions() >= hs.manaPotionsToBuy
                || m_trip.boughtMana >= hs.manaPotionsToBuy * 2)
            {
                advance(TripStep::Close, "close");
                return true;
            }
            if (due(std::chrono::milliseconds(400)))
            {
                BuyShopSlot(slot);
                m_trip.boughtMana++;
            }
            return true;
        }

        case TripStep::Close:
            CloseNpcShop();
            m_trip.didNotHelp = (hs.returnWhenBagFull && IsBagFull())
                || (hs.returnWhenOutOfPotions && CountHealingPotions() == 0);
            advance(TripStep::WarpBack, "warpBack");
            return true;

        case TripStep::WarpBack:
            if (GetCurrentMapId() != m_trip.returnMap)
            {
                if (due(std::chrono::milliseconds(15000)))
                {
                    if (!TryWarpToMap(m_trip.returnMap))
                    {
                        m_lastTownTripEndedAt = now;
                        m_trip = {};
                        HnmoState().SetOnTrip(false);
                        EmitAlert(
                            L"Auto play stopped: cannot warp back to the hunting spot.",
                            L"Tự động đã dừng: không thể dịch chuyển về bãi.");
                        Stop();
                        return true;
                    }
                }
                return true;
            }
            advance(TripStep::WalkBack, "walkBack");
            return true;

        case TripStep::WalkBack:
        {
            const int dx = (Hero != nullptr) ? (Hero->PositionX - m_trip.returnX) : 0;
            const int dy = (Hero != nullptr) ? (Hero->PositionY - m_trip.returnY) : 0;
            if ((dx * dx + dy * dy) <= 1)
            {
                advance(TripStep::Restart, "restart");
                return true;
            }
            if (due(std::chrono::milliseconds(2000)))
            {
                if (WalkToCell(m_trip.returnX, m_trip.returnY) == 2)
                {
                    m_trip.walkBackBlockedCount++;
                    if (m_trip.walkBackBlockedCount >= 3)
                    {
                        m_lastTownTripEndedAt = now;
                        m_trip = {};
                        HnmoState().SetOnTrip(false);
                        EmitAlert(
                            L"Auto play stopped: path back to the hunting spot is blocked.",
                            L"Tự động đã dừng: đường quay lại bãi săn bị chặn.");
                        Stop();
                    }
                    return true;
                }
                m_trip.walkBackBlockedCount = 0;
            }
            return true;
        }

        case TripStep::Restart:
        {
            const bool didNotHelp = m_trip.didNotHelp;
            m_lastTownTripEndedAt = now;
            m_trip = {};
            HnmoState().SetOnTrip(false);
            if (!m_resumeAfterTrip)
            {
                EmitAlert(L"Back from town.", L"Đã từ thành quay lại.");
                return true;
            }

            if (didNotHelp)
            {
                m_townTripBlockedUntilRestart = true;
                EmitAlert(
                    L"Town trip could not restock or free bag space: town trips paused until Auto Play restarts.",
                    L"Chuyến về thành không bổ sung được: tạm dừng về thành cho đến khi bật lại Tự động chơi.");
            }
            else
            {
                EmitAlert(
                    L"Back at the hunting spot: auto play continues.",
                    L"Đã quay lại bãi săn: tự động chơi tiếp tục.");
            }
            RestartAfterTrip();
            return true;
        }

        case TripStep::None:
        default:
            return false;
        }
    }

    bool CMuHelper::TryWarpToTown()
    {
        if (m_testHooks.warpToTown)
        {
            return m_testHooks.warpToTown();
        }

        if (g_pMoveCommandWindow == nullptr || SocketClient == nullptr || SocketClient->ToGameServer() == nullptr)
        {
            return false;
        }

        const int townIndex = g_pMoveCommandWindow->GetMapIndexFromMovereq(L"Lorencia");
        if (townIndex < 0 || !g_pMoveCommandWindow->CanMoveToMap(L"Lorencia"))
        {
            return false;
        }

        SocketClient->ToGameServer()->SendWarpCommandRequest(
            g_pMoveCommandWindow->GetMoveCommandKey(),
            static_cast<uint16_t>(townIndex));
        return true;
    }

    void CMuHelper::EmitAlert(const std::wstring& en, const std::wstring& vi)
    {
        const bool isVi = GameConfig::GetInstance().GetLanguageSelection() == L"Vietnamese";
        const std::wstring& msg = isVi ? vi : en;
        if (m_testHooks.onAlert)
        {
            m_testHooks.onAlert(msg);
            return;
        }

        g_ConsoleDebug->Write(MCD_NORMAL, L"[MU Helper] %ls", msg.c_str());
        if (g_pSystemLogBox != nullptr)
        {
            g_pSystemLogBox->AddText(msg, mu::ui::window::TYPE_SYSTEM_MESSAGE);
        }
    }

    bool CMuHelper::CheckLowHpRetreat()
    {
        const auto& state = HnmoState();
        const auto& pol = state.Policy();
        const auto& hs = state.Settings();
        if (!pol.enabled || !pol.survival.allowed || hs.retreatHpPercent <= 0)
        {
            return false;
        }

        if (FindHealingPotionSlot() != -1)
        {
            return false;
        }

        const int64_t iLife = CharacterAttribute->Life;
        const int64_t iLifeMax = CharacterAttribute->LifeMax;
        if (iLifeMax <= 0 || iLife <= 0)
        {
            return false;
        }

        const int64_t iRemaining = (iLife * 100 + iLifeMax - 1) / iLifeMax;
        if (iRemaining > hs.retreatHpPercent)
        {
            return false;
        }

        if (TryWarpToTown())
        {
            EmitAlert(
                L"Emergency retreat to town at <= " + std::to_wstring(hs.retreatHpPercent) + L"% HP (out of healing potions).",
                L"Chạy về thành khẩn cấp khi HP <= " + std::to_wstring(hs.retreatHpPercent) + L"% (hết bình máu).");
        }
        else
        {
            EmitAlert(
                L"Emergency retreat: cannot warp to town, stopping auto play.",
                L"Rút lui khẩn cấp: không thể về thành, đã dừng tự động chơi.");
        }

        TriggerStop();
        Stop();
        return true;
    }

    bool CMuHelper::HasMonsterWithinRange(int iRange)
    {
        std::set<int> setTargets;
        {
            _targetsLock.lock();
            setTargets = m_setTargets;
            _targetsLock.unlock();
        }

        for (const int iMonsterId : setTargets)
        {
            const int iIndex = FindCharacterIndex(iMonsterId);
            CHARACTER* pTarget = &CharactersClient[iIndex];
            if (!IsMonster(pTarget))
            {
                continue;
            }

            if (ComputeDistanceFromTarget(pTarget) <= iRange)
            {
                return true;
            }
        }

        return false;
    }

    void CMuHelper::StepPatrol()
    {
        const auto& state = HnmoState();
        const auto& pol = state.Policy();
        const auto& hs = state.Settings();
        if (!pol.enabled || !pol.patrol.allowed || !hs.patrolEnabled)
        {
            return;
        }

        const int mapId = GetCurrentMapId();
        std::vector<PatrolSpot> spots;
        for (const auto& spot : hs.patrolSpots)
        {
            if (spot.map == mapId)
            {
                spots.push_back(spot);
            }
        }

        if (spots.size() < 2)
        {
            return;
        }

        const int checkRange = std::max(4, m_config.iHuntingRange + 2);
        if (HasMonsterWithinRange(checkRange))
        {
            m_lastMonsterSeenAt = m_now;
            return;
        }

        if (Hero->Movement || (m_now - m_lastMonsterSeenAt) < std::chrono::seconds(std::max(0, hs.patrolIdleSeconds)))
        {
            return;
        }

        m_patrolIndex = (m_patrolIndex + 1) % spots.size();
        const auto& next = spots[m_patrolIndex];
        m_lastMonsterSeenAt = m_now;
        m_posOriginal = { next.x, next.y };
        if (m_testHooks.walkTo)
        {
            m_testHooks.walkTo(next.x, next.y);
        }
        else
        {
            GameLogic::Automation::WalkTo(next.x, next.y);
        }

        EmitAlert(
            L"Auto play: patrolling to spot (" + std::to_wstring(next.x) + L", " + std::to_wstring(next.y) + L").",
            L"Tự động: chuyển sang bãi (" + std::to_wstring(next.x) + L", " + std::to_wstring(next.y) + L").");
    }

    void CMuHelper::CheckBagFullAlert()
    {
        const bool bFull = IsBagFull();
        if (bFull && !m_bBagFullAlerted && HnmoState().Policy().enabled && HnmoState().Settings().alertOnBagFull)
        {
            m_bBagFullAlerted = true;
            EmitAlert(L"Auto play: your bag is full.", L"Tự động: túi đồ của bạn đã đầy.");
        }
        else if (!bFull)
        {
            m_bBagFullAlerted = false;
        }
    }

    int CMuHelper::ConsumePotion()
    {
        int64_t iLife = CharacterAttribute->Life;
        int64_t iLifeMax = CharacterAttribute->LifeMax;

        if (m_config.bUseHealPotion && iLifeMax > 0 && iLife > 0)
        {
            int64_t iRemaining = (iLife * 100 + iLifeMax - 1) / iLifeMax;
            if (iRemaining <= m_config.iPotionThreshold)
            {
                int iPotionIndex = FindHealingPotionSlot();
                if (iPotionIndex != -1)
                {
                    UsePotionSlot(iPotionIndex);
                }
            }
        }

        auto& state = HnmoState();
        const auto& pol = state.Policy();
        const auto& hs = state.Settings();
        if (pol.enabled && pol.manaSdPotions.allowed)
        {
            constexpr auto POTION_COOLDOWN = std::chrono::milliseconds(600);

            const int64_t iMana = CharacterAttribute->Mana;
            const int64_t iManaMax = CharacterAttribute->ManaMax;
            if (hs.useManaPotion && iManaMax > 0 && m_now >= m_nextManaPotionAt)
            {
                const int64_t iManaPct = (iMana * 100 + iManaMax - 1) / iManaMax;
                if (iManaPct <= hs.manaThreshold)
                {
                    const int iManaIndex = FindManaPotionSlot();
                    if (iManaIndex != -1)
                    {
                        UsePotionSlot(iManaIndex);
                        m_nextManaPotionAt = m_now + POTION_COOLDOWN;
                        state.Stats().potionsDrunk++;
                    }
                }
            }

            const int64_t iShield = CharacterAttribute->Shield;
            const int64_t iShieldMax = CharacterAttribute->ShieldMax;
            if (hs.useSdPotion && GameLogic::SeasonNine::ClientState().IsClassicRealm())
            {
                if (!m_bSdUnsupportedAlerted)
                {
                    m_bSdUnsupportedAlerted = true;
                    EmitAlert(
                        L"SD potions are not available in Classic 0.97d.",
                        L"Bình SD không khả dụng ở bản Classic 0.97d.");
                }
            }
            else if (hs.useSdPotion && iShieldMax > 0 && m_now >= m_nextSdPotionAt)
            {
                const int64_t iShieldPct = (iShield * 100 + iShieldMax - 1) / iShieldMax;
                if (iShieldPct <= hs.sdThreshold)
                {
                    const int iSdIndex = FindSdPotionSlot();
                    if (iSdIndex != -1)
                    {
                        UsePotionSlot(iSdIndex);
                        m_nextSdPotionAt = m_now + POTION_COOLDOWN;
                        state.Stats().potionsDrunk++;
                    }
                }
            }
        }

        return 1;
    }

    int CMuHelper::RecoverHealth()
    {
        if (!Heal())
        {
            return 0;
        }
        
        if (!DrainLife())
        {
            return 0;
        }

        return 1;
    }

    int CMuHelper::Heal()
    {
        if (!m_config.bAutoHeal)
        {
            return 1;
        }

        auto iHealingSkill = GetHealingSkill();
        if (iHealingSkill == AT_SKILL_UNDEFINED)
        {
            return 1;
        }

        if (m_config.bAutoHealParty && g_pPartyManager->IsPartyActive())
        {
            m_iCurrentHealPartyIndex %= PartyNumber;

            PARTY_t* pMember = &Party[m_iCurrentHealPartyIndex];
            CHARACTER* pChar = g_pPartyManager->GetPartyMemberChar(pMember);
            int iHealResult = 1;

            if (pChar != NULL)
            {
                if (pChar == Hero)
                {
                    iHealResult = HealSelf(iHealingSkill);
                }
                else if (pMember->stepHP * 10 <= m_config.iHealPartyThreshold
                    && ComputeDistanceFromTarget(pChar) <= MAX_ACTIONABLE_DISTANCE)
                {
                    iHealResult = SimulateSupportSkill(iHealingSkill, true, pChar->Key);
                }
            }

            m_iCurrentHealPartyIndex = (m_iCurrentHealPartyIndex + 1) % PartyNumber;

            return iHealResult;
        }
        else
        {
            m_iCurrentHealPartyIndex = 0;
            return HealSelf(iHealingSkill);
        }

        return 1;
    }

    int CMuHelper::HealSelf(ActionSkillType iHealingSkill)
    {
        int64_t iLife = CharacterAttribute->Life;
        int64_t iLifeMax = CharacterAttribute->LifeMax;
        if (iLifeMax <= 0)
        {
            return 1;
        }
        int64_t iRemaining = (iLife * 100 + iLifeMax - 1) / iLifeMax;

        if (iRemaining <= m_config.iHealThreshold)
        {
            return SimulateSupportSkill(iHealingSkill, true, HeroKey);
        }

        return 1;
    }

    int CMuHelper::DrainLife()
    {
        if (!m_config.bUseDrainLife)
        {
            return 1;
        }

        auto iDrainLife = GetDrainLifeSkill();
        if (iDrainLife == AT_SKILL_UNDEFINED)
        {
            return 1;
        }

        int64_t iLife = CharacterAttribute->Life;
        int64_t iLifeMax = CharacterAttribute->LifeMax;
        if (iLifeMax <= 0)
        {
            return 1;
        }
        int64_t iRemaining = (iLife * 100 + iLifeMax - 1) / iLifeMax;

        if (iRemaining <= m_config.iHealThreshold)
        {
            m_iCurrentTarget = GetNearestTarget();
            if (m_iCurrentTarget != -1)
            {
                return SimulateSupportSkill(iDrainLife, true, m_iCurrentTarget);
            }
        }

        return 1;
    }

    int CMuHelper::RepairEquipments()
    {
        if (m_config.bRepairItem)
        {
            for (int i = 0; i < MAX_EQUIPMENT; i++)
            {
                ITEM* pItem = &CharacterMachine->Equipment[i];
                if (!pItem || pItem->Type == -1 || GameLogic::Items::IsRepairBan(pItem))
                {
                    continue;
                }

                ITEM_ATTRIBUTE* pAttr = &ItemAttribute[pItem->Type];
                if (!pAttr)
                {
                    continue;
                }

                int iLevel = pItem->Level;
                int iDurability = pItem->Durability;
                int iMaxDurability = CalcMaxDurability(pItem, pAttr, iLevel);
                if (iMaxDurability <= 0)
                {
                    continue;
                }

                int64_t iHealth = (iDurability * 100 + iMaxDurability - 1) / iMaxDurability;

                if (iHealth <= DEFAULT_DURABILITY_THRESHOLD)
                {
                    int64_t iGoldCost = CalcSelfRepairCost(ItemValue(pItem, 2), iDurability, iMaxDurability, pItem->Type);
                    if (iGoldCost <= CharacterMachine->Gold)
                    {
                        SocketClient->ToGameServer()->SendRepairItemRequest(i, 1);
                    }
                }
            }
        }

        return 1;
    }

    bool CMuHelper::IsLowHealthForLooting() const
    {
        const int64_t iLife = CharacterAttribute->Life;
        const int64_t iLifeMax = CharacterAttribute->LifeMax;
        return iLifeMax > 0 && iLife * 100 < iLifeMax * LOOTING_HEALTH_PERCENT;
    }

    bool CMuHelper::SelectAttackTarget()
    {
        // Condition counts read these sets, so they are refreshed even while the current target lives.
        CleanupTargets();
        if (m_iCurrentTarget != -1)
        {
            const auto* target = FindCharacterByKey(m_iCurrentTarget);
            if (target == nullptr || !target->Object.Live || target->Dead > 0)
                DeleteTarget(m_iCurrentTarget);
            else if (IsWithinHuntingRange(m_iCurrentTarget))
            {
                // A target which is still far and healthy gives way to a monster right next to the hero.
                if (ComputeDistanceFromTarget(FindCharacterByKey(m_iCurrentTarget)) >= FAR_TARGET_DISTANCE
                    && (target->HealthStatus < 0.f || target->HealthStatus > FINISH_TARGET_HEALTH))
                {
                    const int iNearest = GetNearestTarget();
                    if (iNearest != -1 && ComputeDistanceFromTarget(FindCharacterByKey(iNearest)) <= MELEE_THREAT_DISTANCE)
                        m_iCurrentTarget = iNearest;
                }
                return true;
            }
            else
                m_iCurrentTarget = -1; // Still tracked, but no longer chased out of hunting range.
        }
        if (m_config.bLongRangeCounterAttack)
            m_iCurrentTarget = GetFarthestAttackingTarget();
        if (m_iCurrentTarget == -1)
            m_iCurrentTarget = GetNearestTarget();
        return m_iCurrentTarget != -1;
    }

    int CMuHelper::Attack()
    {
        if (!SelectAttackTarget())
        {
            ResetNoHitTracking();
            if (m_setTargets.empty())
                m_iComboState = 0;
            return 0;
        }

        const bool bAttackPaused = m_lastAttackCallAt == std::chrono::steady_clock::time_point{}
                                   || (m_now - m_lastAttackCallAt) > ATTACK_PAUSE_RESET_THRESHOLD;
        if (bAttackPaused || m_iNoHitTarget != m_iCurrentTarget)
        {
            ResetNoHitTracking();
        }
        else
        {
            const bool bNoAnswerTimeout = m_awaitingAnswerSince != std::chrono::steady_clock::time_point{}
                                          && (m_now - m_awaitingAnswerSince) >= TARGET_NO_HIT_TIMEOUT;
            const bool bMissOnlyTimeout = m_noHitStartedAt != std::chrono::steady_clock::time_point{}
                                          && (m_now - m_noHitStartedAt) >= TARGET_MISS_ONLY_TIMEOUT;
            if (bNoAnswerTimeout || bMissOnlyTimeout)
            {
                const int iTimedOutTarget = m_iCurrentTarget;
                ResetNoHitTracking();
                ForgetTargetWithCooldown(iTimedOutTarget, TARGET_NO_HIT_COOLDOWN);
                return 0;
            }
        }
        m_lastAttackCallAt = m_now;

        if (m_config.bUseCombo)
        {
            return SimulateComboAttack();
        }

        m_iCurrentSkill = SelectAttackSkill();
        if (m_iCurrentSkill > AT_SKILL_UNDEFINED)
        {
            const float fSkillDistance = gSkillManager.GetSkillDistance(m_iCurrentSkill, Hero);
            if (GameLogic::Combat::CanExecuteSkill(Hero, m_iCurrentSkill, fSkillDistance))
            {
                const auto result = CastSkill(m_iCurrentSkill, true, m_iCurrentTarget);
                m_attackSkills.Complete(result);
                if (result == GameLogic::Automation::SkillResult::Cast)
                {
                    MarkTargetAttacked(m_iCurrentTarget);
                    return 1;
                }
                return 0;
            }
            m_attackSkills.Complete(GameLogic::Automation::SkillResult::Refused);
        }

        if (m_config.bFallbackBasicAttack)
        {
            if (!Hero->Movement)
            {
                const int attacked = SimulateBasicAttack(m_iCurrentTarget);
                if (attacked)
                {
                    MarkTargetAttacked(m_iCurrentTarget);
                }
                return attacked;
            }
        }

        return 1;
    }

    ActionSkillType CMuHelper::SelectAttackSkill()
    {
        const auto inRange = [this](int iTargetId) { return IsWithinHuntingRange(iTargetId); };
        const auto nearby = std::count_if(m_setTargets.begin(), m_setTargets.end(), inRange);
        const auto attacking = std::count_if(m_setTargetsAttacking.begin(), m_setTargetsAttacking.end(), inRange);
        return m_attackSkills.Select(m_config, m_iSecondsElapsed, static_cast<std::size_t>(nearby),
                                     static_cast<std::size_t>(attacking));
    }

    int CMuHelper::SimulateComboAttack()
    {
        for (int i = 0; i < m_config.aiSkill.size(); i++)
        {
            if (m_config.aiSkill[i] <= AT_SKILL_UNDEFINED || m_config.aiSkill[i] >= MAX_SKILLS)
            {
                return 0;
            }
        }

        if (SimulateAttack((ActionSkillType)m_config.aiSkill[m_iComboState]))
        {
            MarkTargetAttacked(m_iCurrentTarget);
            m_iComboState = (m_iComboState + 1) % 3;
        }

        return 1;
    }

    int CMuHelper::SimulateAttack(ActionSkillType iSkill)
    {
        return SimulateSkill(iSkill, true, m_iCurrentTarget);
    }

    int CMuHelper::SimulateSkill(ActionSkillType iSkill, bool bTargetRequired, int iTarget)
    {
        return CastSkill(iSkill, bTargetRequired, iTarget) == GameLogic::Automation::SkillResult::Cast ? 1 : 0;
    }

    int CMuHelper::SimulateSupportSkill(ActionSkillType iSkill, bool bTargetRequired, int iTarget)
    {
        using GameLogic::Automation::SkillResult;

        // Only a cast under way holds up the actions after it; one that cannot happen must not starve them.
        const SkillResult result = CastSkill(iSkill, bTargetRequired, iTarget);
        return result == SkillResult::Busy || result == SkillResult::Approaching ? 0 : 1;
    }

    GameLogic::Automation::SkillResult CMuHelper::CastSkill(ActionSkillType iSkill, bool bTargetRequired, int iTarget)
    {
        using GameLogic::Automation::SkillResult;

        // Players are allowed here, and must be: the helper casts its buffs and
        // heals on party members and on the hero itself. Only the plain attack
        // is monster-only, as it always was. A target that is not attackable is
        // still refused by the primitive when it is dead.
        const SkillResult result =
            GameLogic::Automation::CastSkill(iSkill, bTargetRequired, iTarget, true, m_iHuntingDistance);

        if (iTarget != -1 && GameLogic::Automation::ShouldForgetTarget(result))
        {
            ForgetTarget(iTarget, result == SkillResult::NoPath || result == SkillResult::Blocked);
        }

        return result;
    }

    int CMuHelper::SimulateBasicAttack(int iTarget)
    {
        using GameLogic::Automation::AttackResult;

        // No target is not a failed attack: without this the helper asks the
        // automation for object -1 and then forgets a target it never had.
        if (iTarget == -1)
        {
            return 0;
        }

        const AttackResult result = GameLogic::Automation::AttackObject(iTarget, false, m_iHuntingDistance);

        if (GameLogic::Automation::ShouldForgetTarget(result))
        {
            ForgetTarget(iTarget, result == AttackResult::NoPath || result == AttackResult::Blocked);
        }

        return result == AttackResult::Attacked ? 1 : 0;
    }

    int CMuHelper::Regroup()
    {
        if (!m_config.bReturnToOriginalPosition || m_iSecondsAway <= m_config.iMaxSecondsAway)
            return 1;

        using GameLogic::Automation::MoveResult;
        const MoveResult result = GameLogic::Automation::WalkTo(m_posOriginal.x, m_posOriginal.y);
        if (result == MoveResult::Walking)
            return 0;
        if (result == MoveResult::NoPath)
            return 1;

        m_iSecondsAway = 0;
        m_iComboState = 0;
        m_iCurrentTarget = -1;
        ResetNoHitTracking();

        return 1;
    }

    bool CMuHelper::HasAssignedBuffSkill()
    {
        for (int i = 0; i < m_config.aiBuff.size(); i++)
        {
            if (m_config.aiBuff[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    ActionSkillType CMuHelper::GetHealingSkill()
    {
        std::vector<ActionSkillType> aiHealingSkills =
        {
            AT_SKILL_HEALING,
            AT_SKILL_HEALING_STR,
        };

        for (int i = 0; i < aiHealingSkills.size(); i++)
        {
            int iSkillIndex = g_pSkillList->GetSkillIndex(aiHealingSkills[i]);
            if (iSkillIndex != -1)
            {
                return aiHealingSkills[i];
            }
        }

        return AT_SKILL_UNDEFINED;
    }

    bool CMuHelper::IsSelfPositionSkill(ActionSkillType iSkill)
    {
        return GameLogic::Automation::IsSelfPositionSkill(iSkill);
    }

    ActionSkillType CMuHelper::GetDrainLifeSkill()
    {
        std::vector<ActionSkillType> aiDrainLifeSkills =
        {
            AT_SKILL_ALICE_DRAINLIFE,
            AT_SKILL_ALICE_DRAINLIFE_STR
        };

        for (int i = 0; i < aiDrainLifeSkills.size(); i++)
        {
            int iSkillIndex = g_pSkillList->GetSkillIndex(aiDrainLifeSkills[i]);
            if (iSkillIndex != -1)
            {
                return aiDrainLifeSkills[i];
            }
        }

        return AT_SKILL_UNDEFINED;
    }

    int CMuHelper::ObtainItem()
    {
        if (m_iCurrentItem == MAX_ITEMS)
        {
            m_iCurrentItem = SelectItemToObtain();
            if (m_iCurrentItem == MAX_ITEMS)
            {
                return 1;
            }
        }

        using GameLogic::Automation::PickupResult;
        const PickupResult result = GameLogic::Automation::PickUpItem(m_iCurrentItem, m_iObtainingDistance);

        switch (result)
        {
        case PickupResult::Requested:
        {
            // The server's removal packet forgets the drop. A refused one (full inventory, someone else's
            // loot) is retried with a doubling delay, then given up so it cannot keep pulling the hero back.
            const int iRequests = ++m_itemPickupRequests[m_iCurrentItem];
            if (iRequests == 1 && m_iCurrentItem >= 0 && m_iCurrentItem < MAX_ITEMS)
            {
                const ITEM& item = Items[m_iCurrentItem].Item;
                if (GameLogic::Items::IsJewelItem(&item)
                    || item.AncientDiscriminator != 0
                    || (item.ExcellentFlags & 0x3F) != 0)
                {
                    m_rarePickupRequested.insert(m_iCurrentItem);
                }
            }
            if (iRequests >= MAX_PICKUP_REQUESTS)
            {
                m_rarePickupRequested.erase(m_iCurrentItem);
                DeleteItem(m_iCurrentItem);
                return 1;
            }
            m_itemRetryAt[m_iCurrentItem] = m_now + PICKUP_REQUEST_RETRY_DELAY * (1 << (iRequests - 1));
            m_iCurrentItem = MAX_ITEMS;
            return 1;
        }
        case PickupResult::Gone:
            DeleteItem(m_iCurrentItem);
            return 1;
        case PickupResult::NoPath:
            m_itemRetryAt[m_iCurrentItem] = m_now + PICKUP_RETRY_DELAY;
            m_iCurrentItem = MAX_ITEMS;
            return 1;
        case PickupResult::Approaching:
            // Walking towards it: the helper's other work waits a frame.
            return 0;
        case PickupResult::TooFar:
            m_iCurrentItem = MAX_ITEMS;
            return 1;
        case PickupResult::Busy:
            return 1;
        }

        return 1;
    }

    bool CMuHelper::ShouldObtainItem(int iItemId, std::chrono::steady_clock::time_point now)
    {
        const auto retry = m_itemRetryAt.find(iItemId);
        if (retry != m_itemRetryAt.end() && now < retry->second)
            return false;

        return GameLogic::Automation::ShouldPickUpHelperItem(m_config, &Items[iItemId].Item);
    }

    void CMuHelper::AddItem(int iItemId, POINT posWhere)
    {
        _itemsLock.lock();
        m_setItems.insert(iItemId);
        m_itemRetryAt.erase(iItemId);
        m_itemPickupRequests.erase(iItemId);
        _itemsLock.unlock();
    }

    void CMuHelper::RecordOwnKill(int /*targetKey*/)
    {
        if (m_bActive)
        {
            HnmoState().Stats().kills++;
        }
    }

    void CMuHelper::RecordTargetHit(int iTargetId, int damage)
    {
        if (!m_bActive || damage < 0)
        {
            return;
        }

        if (iTargetId == m_iNoHitTarget)
        {
            m_awaitingAnswerSince = {};
            if (damage > 0)
            {
                m_noHitStartedAt = m_now;
            }
        }
    }

    void CMuHelper::RecordBagItemReceived(const ITEM* item)
    {
        if (!m_bActive || item == nullptr)
        {
            return;
        }

        if (GameLogic::Items::IsJewelItem(item)
            || item->AncientDiscriminator != 0
            || (item->ExcellentFlags & 0x3F) != 0)
        {
            HnmoState().Stats().rarePickups++;
        }
    }

    void CMuHelper::DeleteItem(int iItemId)
    {
        _itemsLock.lock();
        m_setItems.erase(iItemId);
        m_itemRetryAt.erase(iItemId);
        m_itemPickupRequests.erase(iItemId);
        m_rarePickupRequested.erase(iItemId);
        _itemsLock.unlock();

        if (iItemId == m_iCurrentItem)
        {
            m_iCurrentItem = MAX_ITEMS;
        }
    }

    int CMuHelper::SelectItemToObtain()
    {
        const auto& state = HnmoState();
        const auto& pol = state.Policy();
        const auto& hs = state.Settings();
        const bool preferRare = pol.enabled && pol.targetPriority.allowed && hs.prioritizeRareDrops;

        int iBestItemId = MAX_ITEMS;
        bool bestRare = false;
        int iMinDistance = m_config.iObtainingRange;

        std::set<int> setItems;
        {
            _itemsLock.lock();
            setItems = m_setItems;
            _itemsLock.unlock();
        }

        for (const int& iItemId : setItems)
        {
            if (!ShouldObtainItem(iItemId, m_now))
            {
                continue;
            }

            int iItemX = (int)(Items[iItemId].Object.Position[0] / TERRAIN_SCALE);
            int iItemY = (int)(Items[iItemId].Object.Position[1] / TERRAIN_SCALE);

            int iDistance = ComputeDistanceBetween({ Hero->PositionX, Hero->PositionY }, { iItemX, iItemY });
            if (iDistance > m_config.iObtainingRange)
            {
                continue;
            }

            ITEM* item = &Items[iItemId].Item;
            const bool rare = preferRare
                && (GameLogic::Items::IsJewelItem(item) || IsAncientItem(item) || IsExcellentItem(item));
            if (iBestItemId == MAX_ITEMS || (rare && !bestRare) || (rare == bestRare && iDistance < iMinDistance))
            {
                iBestItemId = iItemId;
                bestRare = rare;
                iMinDistance = iDistance;
            }
        }

        return iBestItemId;
    }

    void CMuHelper::EmitSparkleGuideSprites()
    {
        const auto& pol = HnmoState().Policy();
        const auto& hs = HnmoState().Settings();
        if (!pol.enabled || !pol.sparkleGuide.allowed || !hs.sparkleGuide || Hero == nullptr)
        {
            return;
        }

        const auto nowMs = static_cast<double>(
            std::chrono::duration_cast<std::chrono::milliseconds>(
                std::chrono::steady_clock::now().time_since_epoch()).count());
        const double t = nowMs * 0.0022;

        // 1. Hunting-range ring around Auto Play origin (gold: 0xf4d06f).
        if (m_bActive)
        {
            const float ox = (static_cast<float>(m_posOriginal.x) + 0.5f) * TERRAIN_SCALE;
            const float oy = (static_cast<float>(m_posOriginal.y) + 0.5f) * TERRAIN_SCALE;
            const float radius = static_cast<float>(std::max(1, m_iHuntingDistance)) * TERRAIN_SCALE;
            constexpr int kRingPoints = 24;
            vec3_t ringLight{0.55f, 0.45f, 0.16f};
            for (int i = 0; i < kRingPoints; ++i)
            {
                const double angle = (static_cast<double>(i) / kRingPoints) * 6.28318530718 + t * 0.15;
                vec3_t p;
                p[0] = ox + static_cast<float>(std::cos(angle)) * radius;
                p[1] = oy + static_cast<float>(std::sin(angle)) * radius;
                p[2] = RequestTerrainHeight(p[0], p[1]) + 18.f;
                CreateSprite(BITMAP_LIGHT, p, 0.42f, ringLight, nullptr, 0.f, 0);
            }
        }

        // 2. Choose active goal: monster target > drop item.
        bool hasGoal = false;
        float gx = 0.f;
        float gy = 0.f;
        vec3_t goalLight{0.96f, 0.82f, 0.44f}; // gold (autoplay)

        if (m_bActive && m_iCurrentTarget > 0)
        {
            if (CHARACTER* target = FindCharacterByKey(m_iCurrentTarget); target != nullptr && target->Object.Live)
            {
                gx = target->Object.Position[0];
                gy = target->Object.Position[1];
                hasGoal = true;
                if (pol.bossFocus.allowed && hs.bossFocus)
                {
                    // Crimson tint when boss focus mode highlights the active target.
                    goalLight[0] = 0.96f;
                    goalLight[1] = 0.25f;
                    goalLight[2] = 0.37f;
                }
            }
        }
        else if (m_bActive && m_iCurrentItem >= 0 && m_iCurrentItem < MAX_ITEMS && Items[m_iCurrentItem].Object.Live)
        {
            gx = Items[m_iCurrentItem].Object.Position[0];
            gy = Items[m_iCurrentItem].Object.Position[1];
            hasGoal = true;
        }

        if (!hasGoal)
        {
            return;
        }

        // 3. Animated 3D sparkle trail from Hero to goal.
        const float hx = Hero->Object.Position[0];
        const float hy = Hero->Object.Position[1];
        const float dx = gx - hx;
        const float dy = gy - hy;
        const float dist = std::sqrt(dx * dx + dy * dy);
        if (dist < 40.f)
        {
            return;
        }

        const int count = std::clamp(static_cast<int>(dist / 90.f) + 6, 8, 28);
        for (int i = 0; i < count; ++i)
        {
            const double frac = std::fmod((static_cast<double>(i) / count) + std::fmod(t, 1.0), 1.0);
            const float f = static_cast<float>(frac);
            const float jitter = static_cast<float>(std::sin(t * 3.0 + i * 1.7)) * 16.f;
            const float bob = 20.f + static_cast<float>(std::abs(std::sin(t * 4.0 + i))) * 26.f;
            vec3_t p;
            p[0] = hx + dx * f + jitter;
            p[1] = hy + dy * f - jitter * 0.6f;
            p[2] = RequestTerrainHeight(p[0], p[1]) + bob;
            CreateSprite(BITMAP_LIGHT, p, 0.55f, goalLight, nullptr, 0.f, 0);
        }

        // 4. Pulsing destination ring.
        const float pulse = 55.f + static_cast<float>(std::sin(nowMs * 0.006)) * 14.f;
        constexpr int kDestPoints = 10;
        for (int i = 0; i < kDestPoints; ++i)
        {
            const double angle = (static_cast<double>(i) / kDestPoints) * 6.28318530718 - t * 0.4;
            vec3_t p;
            p[0] = gx + static_cast<float>(std::cos(angle)) * pulse;
            p[1] = gy + static_cast<float>(std::sin(angle)) * pulse;
            p[2] = RequestTerrainHeight(p[0], p[1]) + 16.f;
            CreateSprite(BITMAP_LIGHT, p, 0.48f, goalLight, nullptr, 0.f, 0);
        }
    }
}
