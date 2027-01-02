#pragma once

#include <functional>
#include <array>
#include <set>
#include <string>
#include <thread>
#include <atomic>
#include <chrono>
#include <map>

#include "MuHelperData.h"
#include "GameLogic/Automation/AttackSkillRotation.h"

namespace MUHelper
{
class CMuHelper
{
public:
    CMuHelper() = default;
    ~CMuHelper() = default;

public:
    static void CALLBACK TimerProc(HWND hwnd, UINT uMsg, UINT_PTR idEvent, DWORD dwTime);

    ConfigData GetConfig() const;
    void Save(const ConfigData& config);
    void Load(const ConfigData& config);
    void Start();
    void Stop();
    // Stops locally and forgets the torn-down world's targets and drops.
    void EndSession();
    void Toggle();
    void TriggerStart();
    void TriggerStop();
    bool IsActive()
    {
        return m_bActive;
    }
    void AddCost(int iCost)
    {
        m_iTotalCost += iCost;
    }
    int GetTotalCost()
    {
        return m_iTotalCost;
    }

    void AddTarget(int iTargetId, bool bIsAttacking);
    void DeleteTarget(int iTargetId);
    void DeleteAllTargets();

    void AddItem(int iItemId, POINT posDropped);
    void DeleteItem(int iItemId);

    // One helper step at `now`; TimerProc passes the current time.
    void Tick(std::chrono::steady_clock::time_point now);

    // Records a kill confirmed by the server as belonging to Hero while auto play is active.
    void RecordOwnKill(int targetKey);

    // Records a server damage packet (damage > 0 for a real hit, damage == 0 for a miss) for a target.
    // A miss proves the server answered (keeps the 5 s no-answer timer alive); a real hit resets both timers.
    void RecordTargetHit(int iTargetId, int damage);

    // Records a rare item confirmed by the server as placed into Hero's inventory while auto play is active.
    void RecordBagItemReceived(const ITEM* item);

    // A town trip the player asked for; returns false when it is not allowed or one is already under way.
    bool StartTownTripManual();

    // Emits additive 3D sparkle trail and hunting-range ring sprites for the current frame
    // when sparkleGuide is enabled and allowed by server policy (matches web AutoPlaySparkles).
    void EmitSparkleGuideSprites();

    struct HnmoTestHooks
    {
        std::function<int()> findHealingPotionSlot;
        std::function<int()> findManaPotionSlot;
        std::function<int()> findSdPotionSlot;
        std::function<bool()> isBagFull;
        std::function<void(int)> usePotionSlot;
        std::function<bool()> warpToTown;
        std::function<int()> currentMap;
        std::function<void(int, int)> walkTo;
        std::function<int(int, int)> walkToWithResult;
        std::function<bool(int)> warpToMap;
        std::function<int()> countHealingPotions;
        std::function<int()> countManaPotions;
        std::function<bool()> hasJewels;
        std::function<bool()> depositAllJewels;
        std::function<bool()> isShopOpen;
        std::function<bool()> isSelling;
        std::function<bool()> talkToSeller;
        std::function<int()> findJunkSlot;
        std::function<void(int)> sellItem;
        std::function<int()> findShopHealingPotionSlot;
        std::function<int()> findShopManaPotionSlot;
        std::function<void(int)> buyItem;
        std::function<void()> closeShop;
        std::function<void()> restartHelper;
        std::function<void()> stopHelper;
        std::function<void(const std::wstring&)> onAlert;
    };

    void SetTestHooksForTesting(HnmoTestHooks hooks) { m_testHooks = std::move(hooks); }
    void ClearTestHooksForTesting() { m_testHooks = {}; }

private:
    void Work();
    int ActivatePet();
    int Buff();
    int BuffTarget(CHARACTER* pTargetChar, ActionSkillType iBuffSkill);
    void StartTimedBuffRefresh(bool bRefreshOnExpiryOnly);
    int RecoverHealth();
    int Heal();
    int HealSelf(ActionSkillType iHealingSkill);
    int DrainLife();
    int ConsumePotion();
    int FindHealingPotionSlot() const;
    int FindManaPotionSlot() const;
    int FindSdPotionSlot() const;
    bool IsBagFull() const;
    bool CanBuyShopSlotIntoBag(int slot) const;
    void UsePotionSlot(int iSlot);
    bool TryWarpToTown();
    void EmitAlert(const std::wstring& en, const std::wstring& vi);
    bool CheckLowHpRetreat();
    void CheckBagFullAlert();
    void StepPatrol();
    bool StepPendingDeathReturn(std::chrono::steady_clock::time_point now);
    bool StepTrip(std::chrono::steady_clock::time_point now);
    bool TryStartTownTrip(bool bagFull, bool outOfPotions);
    int CountHealingPotions() const;
    int CountManaPotions() const;
    bool HasJewelsInBag() const;
    bool DepositAllJewels();
    bool TryWarpToMap(int mapId);
    int WalkToCell(int x, int y);
    bool IsShopOpen() const;
    bool IsShopSelling() const;
    bool TalkToTownSeller();
    int FindJunkSlot() const;
    void SellBagSlot(int slot);
    int FindShopHealingPotionSlot() const;
    int FindShopManaPotionSlot() const;
    void BuyShopSlot(int slot);
    void CloseNpcShop();
    void StopForTrip();
    void RestartAfterTrip();
    bool HasMonsterWithinRange(int iRange);
    int GetCurrentMapId() const;
    static bool IsBossMonster(const CHARACTER* pTarget);
    int Attack();
    int RepairEquipments();
    int Regroup();
    ActionSkillType SelectAttackSkill();
    int SimulateAttack(ActionSkillType iSkill);
    int SimulateSkill(ActionSkillType iSkill, bool bTargetRequired, int iTarget);
    int SimulateSupportSkill(ActionSkillType iSkill, bool bTargetRequired, int iTarget);
    int SimulateBasicAttack(int iTarget);
    int SimulateComboAttack();
    int GetNearestTarget();
    int GetFarthestAttackingTarget();
    void CleanupTargets();
    bool IsWithinHuntingRange(int iTargetId);
    void ForgetTarget(int iTargetId, bool bUnreachable);
    void ForgetTargetWithCooldown(int iTargetId, std::chrono::steady_clock::duration cooldown);
    void ResetNoHitTracking();
    void MarkTargetAttacked(int iTargetId);
    bool IsTargetCoolingDown(int iTargetId);
    int ComputeDistanceByRange(int iRange);
    int ComputeDistanceFromTarget(CHARACTER* pTarget);
    int ComputeDistanceBetween(POINT posA, POINT posB);
    int ObtainItem();
    int SelectItemToObtain();
    bool ShouldObtainItem(int iItemId, std::chrono::steady_clock::time_point now);
    ActionSkillType GetHealingSkill();
    ActionSkillType GetDrainLifeSkill();
    bool HasAssignedBuffSkill();
    bool IsSelfPositionSkill(ActionSkillType iSkill);

private:
    ConfigData m_config;
    POINT m_posOriginal;
    std::thread m_timerThread;
    std::atomic<bool> m_bActive;
    std::set<int> m_setTargets;
    std::set<int> m_setTargetsAttacking;
    std::set<int> m_setItems;
    std::map<int, std::chrono::steady_clock::time_point> m_itemRetryAt;
    std::map<int, int> m_itemPickupRequests;
    std::set<int> m_rarePickupRequested;
    std::map<int, std::chrono::steady_clock::time_point> m_targetRetryAt;
    std::chrono::steady_clock::time_point m_lastStatsTickAt{};
    bool m_hasLastExp = false;
    uint64_t m_lastExp = 0;
    bool m_hasLastZen = false;
    uint64_t m_lastZen = 0;
    int m_iCurrentItem;
    int m_iCurrentTarget;
    int m_iNoHitTarget = -1;
    std::chrono::steady_clock::time_point m_noHitStartedAt{};
    std::chrono::steady_clock::time_point m_awaitingAnswerSince{};
    std::chrono::steady_clock::time_point m_lastAttackCallAt{};
    int m_iCurrentBuffIndex;
    int m_iCurrentBuffPartyIndex;
    int m_iCurrentHealPartyIndex;
    int m_iComboState;
    ActionSkillType m_iCurrentSkill;
    int m_iHuntingDistance;
    int m_iObtainingDistance;
    std::chrono::steady_clock::time_point m_now;
    std::chrono::steady_clock::time_point m_nextSecondAt;
    int m_iSecondsElapsed;
    int m_iNextBuffCastAt;
    int m_iSecondsAway;
    bool m_bTimerActivatedBuffOngoing;
    bool m_bPetActivated;
    int m_iTotalCost;

    GameLogic::Automation::AttackSkillRotation m_attackSkills;
    bool IsLowHealthForLooting() const;
    std::chrono::steady_clock::time_point m_nextManaPotionAt{};
    std::chrono::steady_clock::time_point m_nextSdPotionAt{};
    bool m_bWasDead = false;
    bool m_bBagFullAlerted = false;
    bool m_bSdUnsupportedAlerted = false;
    std::chrono::steady_clock::time_point m_lastMonsterSeenAt{};
    std::chrono::steady_clock::time_point m_lastJewelDepositAt{};
    bool m_pendingJewelDeposit = false;
    std::chrono::steady_clock::time_point m_pendingJewelDepositAt{};
    std::size_t m_patrolIndex = 0;

    enum class TripStep
    {
        None,
        WarpToTown,
        WalkToSeller,
        Talk,
        Sell,
        Buy,
        BuyMana,
        Close,
        WarpBack,
        WalkBack,
        Restart,
    };

    struct TripState
    {
        TripStep step = TripStep::None;
        int returnMap = 0;
        int returnX = 0;
        int returnY = 0;
        std::chrono::steady_clock::time_point since{};
        std::chrono::steady_clock::time_point lastAt{};
        int bought = 0;
        int boughtMana = 0;
        int lastSellSlot = -1;
        int walkBackBlockedCount = 0;
        bool didNotHelp = false;
        std::set<int> skippedSellSlots;
    };

    struct PendingDeathReturnState
    {
        bool active = false;
        int returnMap = 0;
        int returnX = 0;
        int returnY = 0;
        std::chrono::steady_clock::time_point respawnedAt{};
    };

    std::chrono::steady_clock::time_point m_lastTownTripEndedAt{};
    bool m_townTripBlockedUntilRestart = false;
    bool m_restartAfterTrip = false;
    bool m_resumeAfterTrip = true;
    TripState m_trip;
    PendingDeathReturnState m_pendingDeathReturn;
    HnmoTestHooks m_testHooks;
    bool BeginTownTrip(const wchar_t* textEn, const wchar_t* textVi);
    bool SelectAttackTarget();
    GameLogic::Automation::SkillResult CastSkill(ActionSkillType skill, bool targetRequired, int target);

public:
    static bool IsJunkForTownSale(const ITEM* item);
    ActionSkillType GetCurrentSkill() const
    {
        return m_iCurrentSkill;
    }
};

extern CMuHelper g_MuHelper;
} // namespace MUHelper
