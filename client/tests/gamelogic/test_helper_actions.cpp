#include "stdafx.h"
#include "doctest.h"

#include "Data/GameConfig/GameConfig.h"
#include "Data/GameData/ItemData/ItemDatabase.h"
#include "Engine/AI/ZzzAI.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzObject.h"
#include "GameLogic/Automation/Pickup.h"
#include "GameLogic/Automation/Skill.h"
#include "GameLogic/Skills/SkillManager.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/SeasonNineClientState.h"
#include "MUHelper/MuHelper.h"
#include "MUHelper/MuHelperHnmoState.h"
#include "Render/Terrain/ZzzLodTerrain.h"
#include "Scenes/SceneCore.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <map>
#include <memory>
#include <utility>
#include <vector>

namespace
{
constexpr ActionSkillType Primary = static_cast<ActionSkillType>(41);
constexpr ActionSkillType Extra = static_cast<ActionSkillType>(42);
constexpr int HeroTile = 103;
constexpr int HeroRow = 100;
constexpr int DropSlot = MAX_ITEMS - 1;
constexpr int OtherDropSlot = MAX_ITEMS - 2;
constexpr auto HelperTick = std::chrono::milliseconds(250);
std::vector<std::pair<ActionSkillType, int>> submittedCasts;
std::map<ActionSkillType, GameLogic::Automation::SkillResult> castResults;
std::map<int, GameLogic::Automation::SkillResult> targetCastResults;
std::vector<int> pickupAttempts;
GameLogic::Automation::PickupResult pickupResult;

struct HelperActionFixture
{
    CHARACTER hero;
    CHARACTER_MACHINE machine{};
    std::array<SKILL_ATTRIBUTE, MAX_SKILLS> attributes{};
    std::unique_ptr<CHARACTER[]> characters = std::make_unique<CHARACTER[]>(MAX_CHARACTERS_CLIENT);
    CHARACTER* previousHero = Hero;
    CHARACTER* previousCharacters = CharactersClient;
    CHARACTER_MACHINE* previousMachine = CharacterMachine;
    CHARACTER_ATTRIBUTE* previousCharacter = CharacterAttribute;
    SKILL_ATTRIBUTE* previousAttributes = SkillAttribute;
    EGameScene previousScene = SceneFlag;
    std::chrono::steady_clock::time_point now;
    std::array<WORD, 9> previousWalls;
    std::array<bool, 2> previousDropLive = {Items[DropSlot].Object.Live, Items[OtherDropSlot].Object.Live};
    std::array<std::array<float, 3>, 2> previousDropPositions;

    HelperActionFixture()
    {
        submittedCasts.clear();
        castResults.clear();
        targetCastResults.clear();
        pickupAttempts.clear();
        pickupResult = GameLogic::Automation::PickupResult::NoPath;
        for (int drop = 0; drop < previousDropLive.size(); ++drop)
            std::copy_n(Items[DropSlot - drop].Object.Position, 3, previousDropPositions[drop].begin());
        InitializeCharacter();
        MUHelper::ConfigData config;
        config.aiSkill = {Primary, Extra, 0};
        config.iHuntingRange = config.iObtainingRange = 8;
        config.bPickAllItems = true;
        config.bReturnToOriginalPosition = true;
        MUHelper::g_MuHelper.Load(config);
        MUHelper::g_MuHelper.Start();
        now = std::chrono::steady_clock::now();
        hero.PositionX = HeroTile;
        hero.Object.Position[0] = (HeroTile + 0.5f) * TERRAIN_SCALE;
        hero.Object.Position[1] = (HeroRow + 0.5f) * TERRAIN_SCALE;
        auto& target = characters[0];
        target.Key = 123;
        target.Object.Live = true;
        target.Object.Kind = KIND_MONSTER;
        target.PositionX = target.TargetX = HeroTile;
        target.PositionY = target.TargetY = HeroRow;
        target.Object.Position[0] = hero.Object.Position[0];
        target.Object.Position[1] = hero.Object.Position[1];
        MUHelper::g_MuHelper.AddTarget(target.Key, false);
        PlaceDrop(DropSlot, HeroTile + 3);
        BlockReturnPath();
    }

    void InitializeCharacter()
    {
        Hero = &hero;
        SceneFlag = MAIN_SCENE;
        CharactersClient = characters.get();
        CharacterMachine = &machine;
        CharacterAttribute = &machine.Character;
        SkillAttribute = attributes.data();
        hero.Class = CLASS_KNIGHT;
        hero.Object.Type = MODEL_PLAYER;
        hero.Object.CurrentAction = PLAYER_STOP_MALE;
        hero.PositionX = HeroTile - 3;
        hero.PositionY = HeroRow;
        machine.Character.Mana = machine.Character.SkillMana = 100;
        machine.Character.Strength = 500;
        machine.Character.Level = 100;
        machine.Character.SkillNumber = 2;
        machine.Character.Skill[0] = Primary;
        machine.Character.Skill[1] = Extra;
        attributes[Primary].Distance = attributes[Extra].Distance = 8;
        gSkillManager.InvalidateSkillAttributeRequirementsCache();
    }

    void BlockReturnPath()
    {
        int wall = 0;
        for (int y = -1; y <= 1; ++y)
            for (int x = -1; x <= 1; ++x)
            {
                auto& terrain = TerrainWall[TERRAIN_INDEX(HeroTile + x, HeroRow + y)];
                previousWalls[wall++] = terrain;
                terrain = x == 0 && y == 0 ? 0 : TW_NOMOVE;
            }
        InitPath();
    }

    ~HelperActionFixture()
    {
        MUHelper::g_MuHelper.Stop();
        MUHelper::g_MuHelper.DeleteAllTargets();
        MUHelper::g_MuHelper.DeleteItem(DropSlot);
        MUHelper::g_MuHelper.DeleteItem(OtherDropSlot);
        for (int drop = 0; drop < previousDropLive.size(); ++drop)
        {
            auto& object = Items[DropSlot - drop].Object;
            object.Live = previousDropLive[drop];
            std::copy(previousDropPositions[drop].begin(), previousDropPositions[drop].end(), object.Position);
        }
        int wall = 0;
        for (int y = -1; y <= 1; ++y)
            for (int x = -1; x <= 1; ++x)
                TerrainWall[TERRAIN_INDEX(HeroTile + x, HeroRow + y)] = previousWalls[wall++];
        Hero = previousHero;
        CharactersClient = previousCharacters;
        CharacterMachine = previousMachine;
        CharacterAttribute = previousCharacter;
        SkillAttribute = previousAttributes;
        SceneFlag = previousScene;
        gSkillManager.InvalidateSkillAttributeRequirementsCache();
    }

    void PlaceDrop(int slot, int tileX)
    {
        Items[slot].Object.Live = true;
        Items[slot].Object.Position[0] = (tileX + 0.5f) * TERRAIN_SCALE;
        Items[slot].Object.Position[1] = (HeroRow + 0.5f) * TERRAIN_SCALE;
        MUHelper::g_MuHelper.AddItem(slot, {tileX, HeroRow});
    }

    void Tick(std::chrono::milliseconds elapsed = HelperTick)
    {
        now += elapsed;
        MUHelper::g_MuHelper.Tick(now);
    }
};
} // namespace

// Link-time action spies verify helper submissions without a game server; the real primitives have separate tests.
namespace GameLogic::Automation
{
SkillResult CastSkill(ActionSkillType skill, bool, int targetKey, bool, int)
{
    submittedCasts.emplace_back(skill, targetKey);
    if (const auto target = targetCastResults.find(targetKey); target != targetCastResults.end())
        return target->second;
    const auto result = castResults.find(skill);
    return result == castResults.end() ? SkillResult::Cast : result->second;
}

bool IsSelfPositionSkill(ActionSkillType)
{
    return false;
}

PickupResult PickUpItem(int slot, int)
{
    pickupAttempts.push_back(slot);
    return pickupResult;
}
} // namespace GameLogic::Automation

TEST_CASE("Blocked loot and return paths still submit successful cast actions [helper_actions]")
{
    HelperActionFixture fixture;
    constexpr int TicksThroughReturn = 6;
    for (int tick = 0; tick < TicksThroughReturn; ++tick)
        fixture.Tick();
    REQUIRE(submittedCasts.size() == TicksThroughReturn);
    for (int tick = 0; tick < TicksThroughReturn; ++tick)
    {
        CHECK(submittedCasts[tick].first == (tick % 2 == 0 ? Primary : Extra));
        CHECK(submittedCasts[tick].second == 123);
    }
    CHECK(pickupAttempts == std::vector<int>{DropSlot, DropSlot});
}

TEST_CASE("A weak hero fights on and leaves the loot [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.machine.Character.LifeMax = 100;
    fixture.machine.Character.Life = 34;
    fixture.Tick();
    CHECK(pickupAttempts.empty());
    CHECK(submittedCasts.size() == 1);
    fixture.machine.Character.Life = 35;
    fixture.Tick();
    CHECK(pickupAttempts == std::vector<int>{DropSlot});
}

TEST_CASE("Only a far and healthy target gives way to a monster next to the hero [helper_actions]")
{
    HelperActionFixture fixture;
    auto& farTarget = fixture.characters[0];
    farTarget.PositionX = farTarget.TargetX = HeroTile + 5;
    farTarget.HealthStatus = 0.3f;
    fixture.Tick();
    REQUIRE(submittedCasts.back().second == farTarget.Key);

    auto& nearTarget = fixture.characters[1];
    nearTarget.Key = 124;
    nearTarget.Object.Live = true;
    nearTarget.Object.Kind = KIND_MONSTER;
    nearTarget.PositionX = nearTarget.TargetX = HeroTile + 1;
    nearTarget.PositionY = nearTarget.TargetY = HeroRow;
    MUHelper::g_MuHelper.AddTarget(nearTarget.Key, false);
    fixture.Tick();
    CHECK(submittedCasts.back().second == farTarget.Key);

    farTarget.HealthStatus = 0.8f;
    fixture.Tick();
    CHECK(submittedCasts.back().second == nearTarget.Key);
}

TEST_CASE("Blocked drops retry after cooldown while other loot and casts continue [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.Tick();
    REQUIRE(pickupAttempts == std::vector<int>{DropSlot});
    fixture.PlaceDrop(OtherDropSlot, HeroTile + 4);
    pickupResult = GameLogic::Automation::PickupResult::Requested;
    fixture.Tick();
    CHECK(pickupAttempts == std::vector<int>{DropSlot, OtherDropSlot});
    CHECK(submittedCasts.size() == 2);
    constexpr auto AfterPickupRetry = std::chrono::milliseconds(1100);
    fixture.Tick(AfterPickupRetry);
    CHECK(pickupAttempts == std::vector<int>{DropSlot, OtherDropSlot, DropSlot});
    CHECK(submittedCasts.size() == 3);
}

TEST_CASE("A reused drop slot does not inherit a failed pickup cooldown [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.Tick();
    MUHelper::g_MuHelper.DeleteItem(DropSlot);
    fixture.PlaceDrop(DropSlot, HeroTile + 2);
    fixture.Tick();
    CHECK(pickupAttempts == std::vector<int>{DropSlot, DropSlot});
    CHECK(submittedCasts.size() == 2);
}

TEST_CASE("A requested pickup stays tracked until the server removes the drop [helper_actions]")
{
    HelperActionFixture fixture;
    pickupResult = GameLogic::Automation::PickupResult::Requested;
    fixture.Tick();
    REQUIRE(pickupAttempts == std::vector<int>{DropSlot});
    fixture.Tick();
    CHECK(pickupAttempts.size() == 1);
    constexpr auto AfterRejectedPickup = std::chrono::seconds(3);
    fixture.Tick(AfterRejectedPickup);
    CHECK(pickupAttempts == std::vector<int>{DropSlot, DropSlot});
    MUHelper::g_MuHelper.DeleteItem(DropSlot);
    fixture.Tick(AfterRejectedPickup);
    CHECK(pickupAttempts.size() == 2);
}

TEST_CASE("A buff that cannot be cast does not starve later helper actions [helper_actions]")
{
    HelperActionFixture fixture;
    auto config = MUHelper::g_MuHelper.GetConfig();
    config.aiBuff = {AT_SKILL_ATTACK, 0, 0};
    MUHelper::g_MuHelper.Load(config);
    castResults[AT_SKILL_ATTACK] = GameLogic::Automation::SkillResult::Refused;
    fixture.Tick();
    REQUIRE(submittedCasts.size() == 2);
    CHECK(submittedCasts[0].first == AT_SKILL_ATTACK);
    CHECK(submittedCasts[1].first == Primary);
}

TEST_CASE("Starting the helper finds monsters that were already in view [helper_actions]")
{
    HelperActionFixture fixture;
    MUHelper::g_MuHelper.Stop();
    MUHelper::g_MuHelper.DeleteAllTargets();
    MUHelper::g_MuHelper.Start();
    fixture.Tick();
    REQUIRE_FALSE(submittedCasts.empty());
    CHECK(submittedCasts.back().second == 123);
}

TEST_CASE("Helper seconds follow the clock rather than the number of ticks [helper_actions]")
{
    HelperActionFixture fixture;
    auto config = MUHelper::g_MuHelper.GetConfig();
    config.aiSkillCondition[1] = MUHelper::ON_TIMER;
    config.aiSkillInterval[1] = 2;
    MUHelper::g_MuHelper.Load(config);
    fixture.Tick(std::chrono::milliseconds(0));
    for (int tick = 0; tick < 10; ++tick)
        fixture.Tick(std::chrono::milliseconds(150));
    CHECK(std::count(submittedCasts.begin(), submittedCasts.end(), std::pair{Extra, 123}) == 0);
    fixture.Tick(std::chrono::milliseconds(600));
    CHECK(std::count(submittedCasts.begin(), submittedCasts.end(), std::pair{Extra, 123}) == 1);
    fixture.Tick();
    CHECK(std::count(submittedCasts.begin(), submittedCasts.end(), std::pair{Extra, 123}) == 1);
}

TEST_CASE("Ending the session stops the helper and forgets its world [helper_actions]")
{
    HelperActionFixture fixture;
    MUHelper::g_MuHelper.EndSession();
    CHECK_FALSE(MUHelper::g_MuHelper.IsActive());
    MUHelper::g_MuHelper.Start();
    MUHelper::g_MuHelper.DeleteAllTargets();
    fixture.Tick();
    CHECK(pickupAttempts.empty());
    CHECK(submittedCasts.empty());
}

TEST_CASE("Refused pickups back off and are given up after three requests [helper_actions]")
{
    HelperActionFixture fixture;
    pickupResult = GameLogic::Automation::PickupResult::Requested;
    fixture.Tick();
    fixture.Tick(std::chrono::seconds(3));
    REQUIRE(pickupAttempts.size() == 2);
    fixture.Tick(std::chrono::seconds(3));
    CHECK(pickupAttempts.size() == 2);
    fixture.Tick(std::chrono::seconds(3));
    CHECK(pickupAttempts.size() == 3);
    fixture.Tick(std::chrono::seconds(30));
    CHECK(pickupAttempts.size() == 3);
}

TEST_CASE("A monster standing out of hunting range is attacked again once back in range [helper_actions]")
{
    HelperActionFixture fixture;
    constexpr int FarTile = HeroTile - 20;
    fixture.hero.PositionX = FarTile;
    fixture.Tick();
    CHECK(submittedCasts.empty());
    fixture.hero.PositionX = HeroTile;
    fixture.Tick();
    REQUIRE_FALSE(submittedCasts.empty());
    CHECK(submittedCasts.back().second == 123);
}

TEST_CASE("An unreachable monster waits out a cooldown while a reachable one is attacked [helper_actions]")
{
    HelperActionFixture fixture;
    auto& reachable = fixture.characters[1];
    reachable.Key = 124;
    reachable.Object.Live = true;
    reachable.Object.Kind = KIND_MONSTER;
    reachable.PositionX = reachable.TargetX = HeroTile + 2;
    reachable.PositionY = reachable.TargetY = HeroRow;
    MUHelper::g_MuHelper.AddTarget(reachable.Key, false);
    targetCastResults[123] = GameLogic::Automation::SkillResult::NoPath;
    fixture.Tick();
    REQUIRE(submittedCasts.size() == 1);
    CHECK(submittedCasts[0].second == 123);
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick();
    REQUIRE(submittedCasts.size() == 2);
    CHECK(submittedCasts[1].second == 124);
    MUHelper::g_MuHelper.DeleteTarget(124);
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick(std::chrono::seconds(2));
    REQUIRE(submittedCasts.size() == 3);
    CHECK(submittedCasts[2].second == 123);
}

TEST_CASE("A drop already walked to is picked up before the return home [helper_actions]")
{
    HelperActionFixture fixture;
    pickupResult = GameLogic::Automation::PickupResult::Approaching;
    fixture.Tick();
    REQUIRE(pickupAttempts == std::vector<int>{DropSlot});
    // The return delay has expired while a walk is still under way, so a regroup would wait on it.
    fixture.hero.Movement = true;
    fixture.hero.Path.PathNum = 2;
    fixture.hero.Path.CurrentPath = 0;
    pickupResult = GameLogic::Automation::PickupResult::Requested;
    fixture.Tick(std::chrono::seconds(1));
    CHECK(pickupAttempts == std::vector<int>{DropSlot, DropSlot});
}

TEST_CASE("A weak hero fights on and leaves the loot [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.machine.Character.LifeMax = 100;
    fixture.machine.Character.Life = 34;
    fixture.Tick();
    CHECK(pickupAttempts.empty());
    CHECK(submittedCasts.size() == 1);
    fixture.machine.Character.Life = 35;
    fixture.Tick();
    CHECK(pickupAttempts == std::vector<int>{DropSlot});
}

TEST_CASE("Only a far and healthy target gives way to a monster next to the hero [helper_actions]")
{
    HelperActionFixture fixture;
    auto& farTarget = fixture.characters[0];
    farTarget.PositionX = farTarget.TargetX = HeroTile + 5;
    farTarget.HealthStatus = 0.3f;
    fixture.Tick();
    REQUIRE(submittedCasts.back().second == farTarget.Key);

    auto& nearTarget = fixture.characters[1];
    nearTarget.Key = 124;
    nearTarget.Object.Live = true;
    nearTarget.Object.Kind = KIND_MONSTER;
    nearTarget.PositionX = nearTarget.TargetX = HeroTile + 1;
    nearTarget.PositionY = nearTarget.TargetY = HeroRow;
    MUHelper::g_MuHelper.AddTarget(nearTarget.Key, false);
    fixture.Tick();
    CHECK(submittedCasts.back().second == farTarget.Key);

    farTarget.HealthStatus = 0.8f;
    fixture.Tick();
    CHECK(submittedCasts.back().second == nearTarget.Key);
}


namespace
{
struct HnmoPartAStateGuard
{
    MUHelper::UltimateAutoPlayPolicy previousPolicy = MUHelper::HnmoState().Policy();
    MUHelper::HnmoAutoPlaySettings previousSettings = MUHelper::HnmoState().Settings();
    MUHelper::HnmoSessionStats previousStats = MUHelper::HnmoState().Stats();
    GameLogic::SeasonNine::RealmKey previousRealm = GameLogic::SeasonNine::RealmSessionCache::Instance().ActiveRealm();

    HnmoPartAStateGuard()
    {
        GameLogic::SeasonNine::ClientState().Reset();
        GameLogic::SeasonNine::RealmSessionCache::Instance().SwitchRealm(GameLogic::SeasonNine::RealmKey::SeasonSix, 0);
        MUHelper::HnmoState().ResetSettingsToDefaults();
        MUHelper::HnmoState().ResetStats();
        auto pol = MUHelper::HnmoState().Policy();
        pol.enabled = true;
        pol.manaSdPotions.allowed = true;
        pol.survival.allowed = true;
        MUHelper::HnmoState().SetPolicyForTesting(pol);
    }

    ~HnmoPartAStateGuard()
    {
        MUHelper::g_MuHelper.ClearTestHooksForTesting();
        GameLogic::SeasonNine::ClientState().Reset();
        GameLogic::SeasonNine::RealmSessionCache::Instance().SwitchRealm(previousRealm, 0);
        MUHelper::HnmoState().SetPolicyForTesting(previousPolicy);
        MUHelper::HnmoState().Settings() = previousSettings;
        MUHelper::HnmoState().Stats() = previousStats;
    }
};
} // namespace

TEST_CASE("HnmoState mana and SD potion settings drive ConsumePotion [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    HelperActionFixture fixture;
    std::vector<int> usedSlots;
    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findManaPotionSlot = [] { return 15; },
        .findSdPotionSlot = [] { return 16; },
        .usePotionSlot = [&usedSlots](int slot) { usedSlots.push_back(slot); },
    });

    fixture.machine.Character.Mana = 20;
    fixture.machine.Character.ManaMax = 100;
    fixture.machine.Character.Shield = 25;
    fixture.machine.Character.ShieldMax = 100;

    // OFF: neither potion is used.
    fixture.Tick();
    CHECK(usedSlots.empty());

    // ON: both Mana and SD potions are used once within cooldown, and stats increment.
    auto& s = MUHelper::HnmoState().Settings();
    s.useManaPotion = true;
    s.manaThreshold = 30;
    s.useSdPotion = true;
    s.sdThreshold = 40;
    fixture.Tick();
    CHECK(usedSlots == std::vector<int>{15, 16});
    CHECK(MUHelper::HnmoState().Stats().potionsDrunk == 2);

    // Cooldown prevents immediate double-drink on the next 250ms tick.
    fixture.Tick();
    CHECK(usedSlots.size() == 2);

    // Non-Classic (Season 6.3) with ShieldMax == 0 stays silent.
    std::vector<std::wstring> alerts;
    fixture.machine.Character.Shield = 0;
    fixture.machine.Character.ShieldMax = 0;
    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findManaPotionSlot = [] { return -1; },
        .findSdPotionSlot = [] { return 16; },
        .onAlert = [&alerts](const std::wstring& msg) { alerts.push_back(msg); },
    });
    fixture.Tick();
    CHECK(alerts.empty());

    // Classic 0.97d edition: emits a one-time notice instead of silently doing nothing.
    GameLogic::SeasonNine::RealmSessionCache::Instance().SwitchRealm(GameLogic::SeasonNine::RealmKey::Classic, 0);
    fixture.Tick();
    fixture.Tick();
    CHECK(alerts.size() == 1);
}

TEST_CASE("HnmoState retreatHpPercent warps to town or stops when warp fails [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    HelperActionFixture fixture;
    std::vector<std::wstring> alerts;
    bool hasHealingPotion = true;
    int warpCalls = 0;
    bool warpOk = true;
    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [&hasHealingPotion] { return hasHealingPotion ? 12 : -1; },
        .warpToTown = [&warpCalls, &warpOk] { warpCalls++; return warpOk; },
        .onAlert = [&alerts](const std::wstring& msg) { alerts.push_back(msg); },
    });

    fixture.machine.Character.Life = 20;
    fixture.machine.Character.LifeMax = 100;
    MUHelper::HnmoState().Settings().retreatHpPercent = 25;

    // Still has healing potions: keeps running.
    fixture.Tick();
    CHECK(MUHelper::g_MuHelper.IsActive());
    CHECK(warpCalls == 0);
    CHECK(alerts.empty());

    // Out of healing potions at <= 25% HP: warps to town and stops.
    hasHealingPotion = false;
    fixture.Tick();
    CHECK_FALSE(MUHelper::g_MuHelper.IsActive());
    CHECK(warpCalls == 1);
    REQUIRE(alerts.size() == 1);
    CHECK(alerts[0].find(L"to town") != std::wstring::npos);

    // When warp to town is not possible, falls back to stopping and says so.
    MUHelper::g_MuHelper.Start();
    warpOk = false;
    fixture.Tick();
    CHECK_FALSE(MUHelper::g_MuHelper.IsActive());
    CHECK(warpCalls == 2);
    REQUIRE(alerts.size() == 2);
    CHECK(alerts[1].find(L"cannot warp to town") != std::wstring::npos);
}

TEST_CASE("HnmoState stopAfterMinutes stops helper after elapsed minutes [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    HelperActionFixture fixture;
    std::vector<std::wstring> alerts;
    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .onAlert = [&alerts](const std::wstring& msg) { alerts.push_back(msg); },
    });

    // 0 means never stop.
    fixture.now += std::chrono::seconds(120);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(MUHelper::g_MuHelper.IsActive());

    // Setting stopAfterMinutes = 2 stops on the next tick since >= 120s elapsed.
    MUHelper::HnmoState().Settings().stopAfterMinutes = 2;
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK_FALSE(MUHelper::g_MuHelper.IsActive());
    CHECK(alerts.size() == 1);
}

TEST_CASE("HnmoState alertOnDeath and alertOnBagFull emit once per event [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    HelperActionFixture fixture;
    std::vector<std::wstring> alerts;
    bool bagFull = false;
    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .isBagFull = [&bagFull] { return bagFull; },
        .onAlert = [&alerts](const std::wstring& msg) { alerts.push_back(msg); },
    });

    // OFF: silent even when bag is full or hero dies.
    bagFull = true;
    fixture.hero.Dead = 1;
    fixture.Tick();
    CHECK(alerts.empty());

    // Reset state, turn ON both alerts.
    bagFull = false;
    fixture.hero.Dead = 0;
    fixture.Tick();
    MUHelper::HnmoState().Settings().alertOnBagFull = true;
    MUHelper::HnmoState().Settings().alertOnDeath = true;

    bagFull = true;
    fixture.hero.Dead = 1;
    fixture.Tick();
    CHECK(alerts.size() == 2);

    // Repeating tick while still full/dead does not spam.
    fixture.Tick();
    CHECK(alerts.size() == 2);

    // Policy disabled suppresses alerts.
    bagFull = false;
    fixture.hero.Dead = 0;
    fixture.Tick();
    auto pol = MUHelper::HnmoState().Policy();
    pol.enabled = false;
    MUHelper::HnmoState().SetPolicyForTesting(pol);
    bagFull = true;
    fixture.hero.Dead = 1;
    fixture.Tick();
    CHECK(alerts.size() == 2);
}

TEST_CASE("HnmoState targetPriority AggroFirst and LowestHp select expected targets [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.targetPriority.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    auto& nearTarget = fixture.characters[0];
    nearTarget.PositionX = nearTarget.TargetX = HeroTile + 1;
    nearTarget.HealthStatus = 0.9f;

    auto& aggroTarget = fixture.characters[1];
    aggroTarget.Key = 124;
    aggroTarget.Object.Live = true;
    aggroTarget.Object.Kind = KIND_MONSTER;
    aggroTarget.PositionX = aggroTarget.TargetX = HeroTile + 4;
    aggroTarget.PositionY = aggroTarget.TargetY = HeroRow;
    aggroTarget.HealthStatus = 0.2f;
    MUHelper::g_MuHelper.AddTarget(aggroTarget.Key, true);

    // Default Nearest picks nearTarget (123).
    fixture.Tick();
    CHECK(submittedCasts.back().second == nearTarget.Key);

    // Reset current target and switch to AggroFirst -> picks aggroTarget (124).
    MUHelper::g_MuHelper.Stop();
    MUHelper::g_MuHelper.Start();
    MUHelper::g_MuHelper.AddTarget(nearTarget.Key, false);
    MUHelper::g_MuHelper.AddTarget(aggroTarget.Key, true);
    MUHelper::HnmoState().Settings().targetPriority = MUHelper::TargetPriority::AggroFirst;
    fixture.Tick();
    CHECK(submittedCasts.back().second == aggroTarget.Key);

    // LowestHp picks low-HP non-aggro target over closer healthy target.
    MUHelper::g_MuHelper.Stop();
    MUHelper::g_MuHelper.Start();
    aggroTarget.HealthStatus = 0.1f;
    MUHelper::g_MuHelper.AddTarget(nearTarget.Key, false);
    MUHelper::g_MuHelper.AddTarget(aggroTarget.Key, false);
    MUHelper::HnmoState().Settings().targetPriority = MUHelper::TargetPriority::LowestHp;
    fixture.Tick();
    CHECK(submittedCasts.back().second == aggroTarget.Key);
}

TEST_CASE("HnmoState bossFocus prioritizes boss monster over closer normal monster [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.bossFocus.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    auto& normalTarget = fixture.characters[0];
    normalTarget.PositionX = normalTarget.TargetX = HeroTile + 1;
    normalTarget.MonsterIndex = MONSTER_BULL_FIGHTER;

    auto& bossTarget = fixture.characters[1];
    bossTarget.Key = 124;
    bossTarget.Object.Live = true;
    bossTarget.Object.Kind = KIND_MONSTER;
    bossTarget.MonsterIndex = MONSTER_SELUPAN;
    bossTarget.PositionX = bossTarget.TargetX = HeroTile + 4;
    bossTarget.PositionY = bossTarget.TargetY = HeroRow;
    MUHelper::g_MuHelper.AddTarget(bossTarget.Key, false);

    // OFF: picks closer normal monster.
    fixture.Tick();
    CHECK(submittedCasts.back().second == normalTarget.Key);

    // ON: picks boss monster.
    MUHelper::g_MuHelper.Stop();
    MUHelper::g_MuHelper.Start();
    MUHelper::g_MuHelper.AddTarget(normalTarget.Key, false);
    MUHelper::g_MuHelper.AddTarget(bossTarget.Key, false);
    MUHelper::HnmoState().Settings().bossFocus = true;
    fixture.Tick();
    CHECK(submittedCasts.back().second == bossTarget.Key);
}

TEST_CASE("HnmoState prioritizeRareDrops picks rare drop before closer common drop [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.targetPriority.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    fixture.characters[0].Object.Live = false;
    MUHelper::g_MuHelper.DeleteAllTargets();
    pickupResult = GameLogic::Automation::PickupResult::Requested;

    // Common drop at +1, rare Jewel of Bless drop at +3.
    Items[OtherDropSlot].Object.Live = true;
    Items[OtherDropSlot].Item.Type = ITEM_POTION;
    Items[OtherDropSlot].Item.ExcellentFlags = 0;
    Items[OtherDropSlot].Object.Position[0] = (HeroTile + 1 + 0.5f) * TERRAIN_SCALE;
    Items[OtherDropSlot].Object.Position[1] = (HeroRow + 0.5f) * TERRAIN_SCALE;
    MUHelper::g_MuHelper.AddItem(OtherDropSlot, {HeroTile + 1, HeroRow});

    Items[DropSlot].Object.Live = true;
    Items[DropSlot].Item.Type = ITEM_SWORD;
    Items[DropSlot].Item.ExcellentFlags = 1;
    Items[DropSlot].Object.Position[0] = (HeroTile + 3 + 0.5f) * TERRAIN_SCALE;
    Items[DropSlot].Object.Position[1] = (HeroRow + 0.5f) * TERRAIN_SCALE;
    MUHelper::g_MuHelper.AddItem(DropSlot, {HeroTile + 3, HeroRow});

    // OFF: picks closer common drop.
    fixture.Tick();
    REQUIRE(pickupAttempts.size() == 1);
    CHECK(pickupAttempts[0] == OtherDropSlot);

    // ON: picks rare drop first.
    pickupAttempts.clear();
    MUHelper::g_MuHelper.Stop();
    MUHelper::g_MuHelper.Start();
    MUHelper::g_MuHelper.AddItem(OtherDropSlot, {HeroTile + 1, HeroRow});
    MUHelper::g_MuHelper.AddItem(DropSlot, {HeroTile + 3, HeroRow});
    MUHelper::HnmoState().Settings().prioritizeRareDrops = true;
    fixture.Tick();
    REQUIRE(pickupAttempts.size() == 1);
    CHECK(pickupAttempts[0] == DropSlot);
}

TEST_CASE("HnmoState patrol cycles spots after idle seconds when no monsters nearby [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.patrol.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    fixture.characters[0].Object.Live = false;
    MUHelper::g_MuHelper.DeleteAllTargets();

    std::vector<std::pair<int, int>> walks;
    std::vector<std::wstring> alerts;
    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .currentMap = [] { return 0; },
        .walkTo = [&walks](int x, int y) { walks.emplace_back(x, y); },
        .onAlert = [&alerts](const std::wstring& msg) { alerts.push_back(msg); },
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.patrolEnabled = true;
    s.patrolIdleSeconds = 10;
    s.patrolSpots = {
        {0, 110, 120},
        {0, 130, 140},
    };

    // Before idle seconds: no patrol.
    fixture.Tick();
    CHECK(walks.empty());

    // After 10s idle with no monsters nearby: walks to spot 1 (130, 140).
    fixture.now += std::chrono::seconds(11);
    MUHelper::g_MuHelper.Tick(fixture.now);
    REQUIRE(walks.size() == 1);
    CHECK(walks[0] == std::pair<int, int>{130, 140});
    CHECK(alerts.size() == 1);
}

TEST_CASE("HnmoState autoDepositJewels deposits jewels when bag is full and skips trip if space freed [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.jewelDeposit.allowed = true;
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    bool bagFull = true;
    bool hasJewels = true;
    int deposits = 0;
    bool stopped = false;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [] { return 1; },
        .isBagFull = [&bagFull] { return bagFull; },
        .countHealingPotions = [] { return 5; },
        .hasJewels = [&hasJewels] { return hasJewels; },
        .depositAllJewels = [&deposits, &bagFull, &hasJewels] {
            deposits++;
            hasJewels = false;
            bagFull = false;
            return true;
        },
        .stopHelper = [&stopped] { stopped = true; },
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.autoDepositJewels = false;
    s.returnWhenBagFull = false;
    fixture.Tick();
    CHECK(deposits == 0);
    CHECK(!MUHelper::HnmoState().OnTrip());

    s.autoDepositJewels = true;
    s.returnWhenBagFull = true;
    fixture.now += std::chrono::seconds(1);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(deposits == 1);
    CHECK(MUHelper::HnmoState().Stats().jewelDeposits == 1);
    CHECK(!stopped);
    CHECK(!MUHelper::HnmoState().OnTrip());

    // When bank is full or off (jewels stay in bag), jewelDeposits must NOT increment.
    bool stillHasJewels = true;
    bagFull = true;
    deposits = 0;
    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [] { return 1; },
        .isBagFull = [&bagFull] { return bagFull; },
        .countHealingPotions = [] { return 5; },
        .hasJewels = [&stillHasJewels] { return stillHasJewels; },
        .depositAllJewels = [&deposits] {
            deposits++;
            return true;
        },
        .stopHelper = [] {},
    });
    fixture.now += std::chrono::seconds(11);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(deposits == 1);
    CHECK(MUHelper::HnmoState().Stats().jewelDeposits == 1);
}

TEST_CASE("CMuHelper IsJunkForTownSale keeps valuable/non-equipment items and sells +0 normal sword [helper_actions]")
{
    Data::Items::ItemDefinition swordDef{};
    swordDef.group = 0;
    swordDef.number = 0;
    swordDef.names = decltype(swordDef.names)::Parse("Kris");
    swordDef.sellable = true;
    g_ItemDatabase.Set(swordDef);

    auto isJunk = [](short type, int level = 0, BYTE exc = 0, BYTE anc = 0, BYTE sockets = 0) {
        ITEM item{};
        item.Type = type;
        item.Level = level;
        item.ExcellentFlags = exc;
        item.AncientDiscriminator = anc;
        item.SocketCount = sockets;
        return MUHelper::CMuHelper::IsJunkForTownSale(&item);
    };

    CHECK_FALSE(isJunk(13 * MAX_ITEM_INDEX + 18)); // ticket
    CHECK_FALSE(isJunk(14 * MAX_ITEM_INDEX + 23)); // quest item
    CHECK_FALSE(isJunk(13 * MAX_ITEM_INDEX + 0));  // pet
    CHECK_FALSE(isJunk(15 * MAX_ITEM_INDEX + 0));  // scroll
    CHECK_FALSE(isJunk(12 * MAX_ITEM_INDEX + 7));  // orb
    CHECK_FALSE(isJunk(4 * MAX_ITEM_INDEX + 15));  // arrows
    CHECK_FALSE(isJunk(4 * MAX_ITEM_INDEX + 7));   // bolts
    CHECK_FALSE(isJunk(13 * MAX_ITEM_INDEX + 8));  // ring
    CHECK_FALSE(isJunk(0, 7));                     // +7 sword
    CHECK_FALSE(isJunk(0, 0, 1));                  // excellent sword
    CHECK_FALSE(isJunk(0, 0, 0, 1));               // ancient sword
    CHECK_FALSE(isJunk(0, 0, 0, 0, 1));            // socket sword
    CHECK_FALSE(isJunk(12 * MAX_ITEM_INDEX + 0));  // wings
    CHECK_FALSE(isJunk(14 * MAX_ITEM_INDEX + 0));  // potion
    CHECK(isJunk(0, 0));                           // normal +0 sword
}

TEST_CASE("HnmoState returnWhenBagFull and sellJunk complete full town trip cycle [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    int currentMap = 2; // Devias
    bool bagFull = true;
    bool shopOpen = false;
    int junkSlotsLeft = 2;
    int hpPotions = 0;
    int manaPotions = 0;
    std::vector<int> soldSlots;
    std::vector<int> boughtSlots;
    bool closedShop = false;
    bool restarted = false;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [&hpPotions] { return hpPotions > 0 ? 1 : -1; },
        .isBagFull = [&bagFull] { return bagFull; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [&fixture](int x, int y) {
            fixture.hero.PositionX = x;
            fixture.hero.PositionY = y;
            return 0;
        },
        .warpToMap = [&currentMap](int mapId) {
            currentMap = mapId;
            return true;
        },
        .countHealingPotions = [&hpPotions] { return hpPotions; },
        .countManaPotions = [&manaPotions] { return manaPotions; },
        .isShopOpen = [&shopOpen] { return shopOpen; },
        .isSelling = [] { return false; },
        .talkToSeller = [&shopOpen] {
            shopOpen = true;
            return true;
        },
        .findJunkSlot = [&junkSlotsLeft] { return junkSlotsLeft > 0 ? (12 + junkSlotsLeft) : -1; },
        .sellItem = [&soldSlots, &junkSlotsLeft, &bagFull](int slot) {
            soldSlots.push_back(slot);
            junkSlotsLeft--;
            if (junkSlotsLeft == 0)
            {
                bagFull = false;
            }
        },
        .findShopHealingPotionSlot = [] { return 3; },
        .findShopManaPotionSlot = [] { return 7; },
        .buyItem = [&boughtSlots, &hpPotions, &manaPotions](int slot) {
            boughtSlots.push_back(slot);
            if (slot == 3)
                hpPotions++;
            else if (slot == 7)
                manaPotions++;
        },
        .closeShop = [&shopOpen, &closedShop] {
            shopOpen = false;
            closedShop = true;
        },
        .restartHelper = [&restarted] { restarted = true; },
        .stopHelper = [] {},
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.returnWhenBagFull = false;
    s.returnWhenOutOfPotions = false;
    s.sellJunk = true;
    s.potionsToBuy = 2;
    s.manaPotionsToBuy = 1;

    // OFF: no trip.
    fixture.Tick();
    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(MUHelper::HnmoState().Stats().townTrips == 0);

    // ON: triggers trip and completes all steps.
    s.returnWhenBagFull = true;
    auto stepTick = [&fixture](int ms) {
        fixture.now += std::chrono::milliseconds(ms);
        MUHelper::g_MuHelper.Tick(fixture.now);
    };

    stepTick(100); // starts trip -> warpToTown
    REQUIRE(MUHelper::HnmoState().OnTrip());
    CHECK(MUHelper::HnmoState().Stats().townTrips == 1);

    for (int i = 0; i < 20 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        stepTick(600);
    }

    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(soldSlots.size() == 2);
    CHECK(hpPotions == 2);
    CHECK(manaPotions == 1);
    CHECK(closedShop);
    CHECK(currentMap == 2);
    CHECK(restarted);
}

TEST_CASE("HnmoState returnWhenOutOfPotions buys potions without selling when sellJunk is false [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    int currentMap = 2;
    bool shopOpen = false;
    int hpPotions = 0;
    int sellCalls = 0;
    bool restarted = false;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [&hpPotions] { return hpPotions > 0 ? 1 : -1; },
        .isBagFull = [] { return false; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [&fixture](int x, int y) {
            fixture.hero.PositionX = x;
            fixture.hero.PositionY = y;
            return 0;
        },
        .warpToMap = [&currentMap](int mapId) {
            currentMap = mapId;
            return true;
        },
        .countHealingPotions = [&hpPotions] { return hpPotions; },
        .isShopOpen = [&shopOpen] { return shopOpen; },
        .talkToSeller = [&shopOpen] {
            shopOpen = true;
            return true;
        },
        .findJunkSlot = [] { return 15; },
        .sellItem = [&sellCalls](int) { sellCalls++; },
        .findShopHealingPotionSlot = [] { return 3; },
        .buyItem = [&hpPotions](int) { hpPotions++; },
        .closeShop = [&shopOpen] { shopOpen = false; },
        .restartHelper = [&restarted] { restarted = true; },
        .stopHelper = [] {},
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.returnWhenOutOfPotions = false;
    s.sellJunk = false;
    s.potionsToBuy = 2;
    s.manaPotionsToBuy = 0;

    fixture.Tick();
    CHECK(!MUHelper::HnmoState().OnTrip());

    s.returnWhenOutOfPotions = true;
    fixture.now += std::chrono::milliseconds(100);
    MUHelper::g_MuHelper.Tick(fixture.now);
    REQUIRE(MUHelper::HnmoState().OnTrip());

    for (int i = 0; i < 20 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        fixture.now += std::chrono::milliseconds(600);
        MUHelper::g_MuHelper.Tick(fixture.now);
    }

    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(sellCalls == 0);
    CHECK(hpPotions == 2);
    CHECK(restarted);
}

TEST_CASE("HnmoState autoReturnAfterDeath waits 5s after respawn and warps back [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.survival.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    int currentMap = 7; // Atlans
    bool stopped = false;
    bool restarted = false;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [] { return 1; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [&fixture](int x, int y) {
            fixture.hero.PositionX = x;
            fixture.hero.PositionY = y;
            return 0;
        },
        .warpToMap = [&currentMap](int mapId) {
            currentMap = mapId;
            return true;
        },
        .restartHelper = [&restarted] { restarted = true; },
        .stopHelper = [&stopped] { stopped = true; },
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.autoReturnAfterDeath = false;

    // OFF: death does not queue return.
    fixture.hero.Dead = 1;
    fixture.Tick();
    CHECK(!MUHelper::HnmoState().OnTrip());

    // Reset alive, enable ON, then die.
    fixture.hero.Dead = 0;
    fixture.now += std::chrono::seconds(1);
    MUHelper::g_MuHelper.Tick(fixture.now);

    s.autoReturnAfterDeath = true;
    fixture.hero.Dead = 1;
    fixture.now += std::chrono::seconds(1);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(stopped);
    CHECK(MUHelper::HnmoState().OnTrip());
    CHECK(MUHelper::HnmoState().TripStepLabel() == "pendingDeathReturn");

    // Respawn in town (map 0): waits 5s before warping back.
    currentMap = 0;
    fixture.hero.Dead = 0;
    fixture.now += std::chrono::seconds(1);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(MUHelper::HnmoState().TripStepLabel() == "pendingDeathReturn");

    fixture.now += std::chrono::seconds(5);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(MUHelper::HnmoState().TripStepLabel() == "warpBack");

    for (int i = 0; i < 10 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        fixture.now += std::chrono::milliseconds(600);
        MUHelper::g_MuHelper.Tick(fixture.now);
    }

    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(currentMap == 7);
    CHECK(restarted);
}

TEST_CASE("HnmoState Stats tracks elapsedMs, kills, expGained, zenGained, and rarePickups [helper_actions]")
{
    HnmoPartAStateGuard guard;
    HelperActionFixture fixture;

    fixture.machine.Character.Experience = 1000;
    fixture.machine.Gold = 5000;
    fixture.Tick();

    // Advance time, another player kills the monster (must NOT count), then Hero gets an own kill,
    // gain exp and zen, drop vanishes without entering bag (must NOT count), then rare item enters bag.
    fixture.now += std::chrono::milliseconds(1250);
    fixture.characters[0].Dead = 1;
    fixture.machine.Character.Experience = 1450;
    fixture.machine.Gold = 5800;

    pickupResult = GameLogic::Automation::PickupResult::Requested;
    MUHelper::g_MuHelper.DeleteItem(DropSlot);
    auto& drop = Items[DropSlot];
    drop.Item.Type = ITEM_SWORD;
    drop.Item.ExcellentFlags = 1;
    drop.Object.Position[0] = (HeroTile + 0.5f) * TERRAIN_SCALE;
    drop.Object.Position[1] = (HeroRow + 0.5f) * TERRAIN_SCALE;
    drop.Object.Live = true;
    MUHelper::g_MuHelper.AddItem(DropSlot, {HeroTile, HeroRow});

    MUHelper::g_MuHelper.Tick(fixture.now);
    // Drop disappears from ground without entering Hero's bag -> rarePickups stays 0.
    MUHelper::g_MuHelper.DeleteItem(DropSlot);
    CHECK(MUHelper::HnmoState().Stats().kills == 0);
    CHECK(MUHelper::HnmoState().Stats().rarePickups == 0);

    // Server confirms Hero's own kill and rare item placed into Hero's inventory.
    MUHelper::g_MuHelper.RecordOwnKill(fixture.characters[0].Key);
    MUHelper::g_MuHelper.RecordBagItemReceived(&drop.Item);

    const auto& stats = MUHelper::HnmoState().Stats();
    CHECK(stats.elapsedMs >= 1500);
    CHECK(stats.kills == 1);
    CHECK(stats.expGained == 450);
    CHECK(stats.zenGained == 800);
    CHECK(stats.rarePickups == 1);
}

TEST_CASE("HnmoState WalkBack stops with alert when return path is blocked [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    int currentMap = 2;
    bool shopOpen = false;
    int hpPotions = 0;
    int blockedWalkBackAttempts = 0;
    bool restarted = false;
    std::vector<std::wstring> alerts;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [&hpPotions] { return hpPotions > 0 ? 1 : -1; },
        .isBagFull = [] { return false; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [&fixture, &currentMap, &blockedWalkBackAttempts](int x, int y) {
            // In town (map 0): reach seller; back on hunting map (map 2): path is blocked (returns 2).
            if (currentMap == 0)
            {
                fixture.hero.PositionX = x;
                fixture.hero.PositionY = y;
                return 0;
            }
            blockedWalkBackAttempts++;
            return 2;
        },
        .warpToMap = [&currentMap](int mapId) {
            currentMap = mapId;
            return true;
        },
        .countHealingPotions = [&hpPotions] { return hpPotions; },
        .isShopOpen = [&shopOpen] { return shopOpen; },
        .talkToSeller = [&shopOpen] {
            shopOpen = true;
            return true;
        },
        .findShopHealingPotionSlot = [] { return 3; },
        .buyItem = [&hpPotions](int) { hpPotions++; },
        .closeShop = [&shopOpen] { shopOpen = false; },
        .restartHelper = [&restarted] { restarted = true; },
        .stopHelper = [] {},
        .onAlert = [&alerts](const std::wstring& msg) { alerts.push_back(msg); },
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.returnWhenOutOfPotions = true;
    s.sellJunk = false;
    s.potionsToBuy = 1;
    s.manaPotionsToBuy = 0;

    fixture.now += std::chrono::milliseconds(100);
    MUHelper::g_MuHelper.Tick(fixture.now);
    REQUIRE(MUHelper::HnmoState().OnTrip());

    for (int i = 0; i < 20 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        fixture.now += std::chrono::milliseconds(2100);
        MUHelper::g_MuHelper.Tick(fixture.now);
    }

    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(!restarted);
    CHECK(blockedWalkBackAttempts == 3);
    CHECK(std::any_of(alerts.begin(), alerts.end(), [](const std::wstring& a) {
        return a.find(L"blocked") != std::wstring::npos;
    }));
}

TEST_CASE("HnmoState Stats counts Master_Level_Data experience when normal Experience stands still [helper_actions]")
{
    HnmoPartAStateGuard guard;
    HelperActionFixture fixture;
    const auto prevMasterExp = Master_Level_Data.lMasterLevel_Experince;
    Master_Level_Data.lMasterLevel_Experince = 10000;

    fixture.machine.Character.Level = 400;
    fixture.machine.Character.Experience = 999999;
    fixture.Tick();

    fixture.now += std::chrono::milliseconds(500);
    Master_Level_Data.lMasterLevel_Experince = 11250;
    MUHelper::g_MuHelper.Tick(fixture.now);

    CHECK(MUHelper::HnmoState().Stats().expGained == 1250);
    Master_Level_Data.lMasterLevel_Experince = prevMasterExp;
}

TEST_CASE("HnmoState sellJunk skips server-refused slot and moves to next item without retrying [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;
    int currentMap = 2;
    bool bagFull = true;
    bool shopOpen = false;
    bool slot13Refused = true;
    bool slot14Available = true;
    int findCallsAfter13 = 0;
    int hpPotions = 5;
    std::vector<int> attemptedSlots;
    bool restarted = false;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [] { return 1; },
        .isBagFull = [&bagFull] { return bagFull; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [&fixture](int x, int y) {
            fixture.hero.PositionX = x;
            fixture.hero.PositionY = y;
            return 0;
        },
        .warpToMap = [&currentMap](int mapId) {
            currentMap = mapId;
            return true;
        },
        .countHealingPotions = [&hpPotions] { return hpPotions; },
        .isShopOpen = [&shopOpen] { return shopOpen; },
        .isSelling = [] { return false; },
        .talkToSeller = [&shopOpen] {
            shopOpen = true;
            return true;
        },
        .findJunkSlot = [&slot13Refused, &slot14Available, &attemptedSlots, &findCallsAfter13] {
            // Simulate slot 13 staying in bag after refusal: on the first check after sellItem(13),
            // slot 13 is still returned so TripStep::Sell detects the refusal and skips slot 13;
            // on the immediate re-query for the next slot, slot 14 is returned.
            if (slot13Refused && std::count(attemptedSlots.begin(), attemptedSlots.end(), 13) == 0)
            {
                return 13;
            }
            if (slot13Refused && findCallsAfter13 == 0)
            {
                findCallsAfter13++;
                return 13;
            }
            if (slot14Available)
            {
                return 14;
            }
            return slot13Refused ? 13 : -1;
        },
        .sellItem = [&attemptedSlots, &slot14Available, &bagFull](int slot) {
            attemptedSlots.push_back(slot);
            if (slot == 14)
            {
                slot14Available = false;
                bagFull = false;
            }
            // slot 13 is refused by server: remains in bag
        },
        .findShopHealingPotionSlot = [] { return 3; },
        .buyItem = [&hpPotions](int) { hpPotions++; },
        .closeShop = [&shopOpen] { shopOpen = false; },
        .restartHelper = [&restarted] { restarted = true; },
        .stopHelper = [] {},
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.returnWhenBagFull = true;
    s.sellJunk = true;
    s.potionsToBuy = 2;
    s.manaPotionsToBuy = 0;

    fixture.now += std::chrono::milliseconds(100);
    MUHelper::g_MuHelper.Tick(fixture.now);
    REQUIRE(MUHelper::HnmoState().OnTrip());

    for (int i = 0; i < 20 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        fixture.now += std::chrono::milliseconds(600);
        MUHelper::g_MuHelper.Tick(fixture.now);
    }

    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(restarted);
    CHECK(std::count(attemptedSlots.begin(), attemptedSlots.end(), 13) == 1);
    CHECK(std::count(attemptedSlots.begin(), attemptedSlots.end(), 14) == 1);
}

TEST_CASE("CMuHelper town trip enforces 5-minute cooldown between trips [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;

    int currentMap = 2;
    int hpPotions = 0;
    bool shopOpen = false;
    int warpToTownCalls = 0;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [] { return 1; },
        .isBagFull = [] { return false; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [](int x, int y) {
            Hero->PositionX = x;
            Hero->PositionY = y;
            return 0;
        },
        .warpToMap = [&currentMap, &warpToTownCalls](int mapId) {
            if (mapId == 0)
            {
                warpToTownCalls++;
            }
            currentMap = mapId;
            return true;
        },
        .countHealingPotions = [&hpPotions] { return hpPotions; },
        .isShopOpen = [&shopOpen] { return shopOpen; },
        .talkToSeller = [&shopOpen] { shopOpen = true; return true; },
        .findShopHealingPotionSlot = [] { return 3; },
        .buyItem = [&hpPotions](int) { hpPotions++; },
        .closeShop = [&shopOpen] { shopOpen = false; },
        .restartHelper = [] { MUHelper::g_MuHelper.Start(); },
        .stopHelper = [] { MUHelper::g_MuHelper.Stop(); },
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.returnWhenOutOfPotions = true;
    s.sellJunk = false;
    s.potionsToBuy = 2;
    s.manaPotionsToBuy = 0;

    fixture.now += std::chrono::milliseconds(100);
    MUHelper::g_MuHelper.Tick(fixture.now);
    REQUIRE(MUHelper::HnmoState().OnTrip());
    for (int i = 0; i < 20 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        fixture.now += std::chrono::milliseconds(600);
        MUHelper::g_MuHelper.Tick(fixture.now);
    }
    REQUIRE(!MUHelper::HnmoState().OnTrip());
    CHECK(warpToTownCalls == 1);

    // Potions drop to 0 again, but 4 minutes < 5-minute cooldown: must not start a second trip.
    hpPotions = 0;
    fixture.now += std::chrono::minutes(4);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(warpToTownCalls == 1);

    // After 5 minutes have elapsed, a second trip starts.
    fixture.now += std::chrono::minutes(2);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(MUHelper::HnmoState().OnTrip());
    CHECK(MUHelper::HnmoState().Stats().townTrips == 2);
}

TEST_CASE("CMuHelper town trip started by hand resumes auto play only if it was on [helper_actions]")
{
    for (const bool wasActive : { false, true })
    {
        HnmoPartAStateGuard guard;
        auto pol = MUHelper::HnmoState().Policy();
        pol.enabled = true;
        pol.extrasTown.allowed = true;
        MUHelper::HnmoState().SetPolicyForTesting(pol);

        HelperActionFixture fixture;

        int currentMap = 2;
        bool shopOpen = false;
        bool restarted = false;

        MUHelper::g_MuHelper.SetTestHooksForTesting({
            .findHealingPotionSlot = [] { return 1; },
            .isBagFull = [] { return false; },
            .currentMap = [&currentMap] { return currentMap; },
            .walkToWithResult = [](int x, int y) {
                Hero->PositionX = x;
                Hero->PositionY = y;
                return 0;
            },
            .warpToMap = [&currentMap](int mapId) {
                currentMap = mapId;
                return true;
            },
            .countHealingPotions = [] { return 10; },
            .isShopOpen = [&shopOpen] { return shopOpen; },
            .talkToSeller = [&shopOpen] { shopOpen = true; return true; },
            .findJunkSlot = [] { return -1; },
            .closeShop = [&shopOpen] { shopOpen = false; },
            .restartHelper = [&restarted] { restarted = true; },
            .stopHelper = [] { MUHelper::g_MuHelper.Stop(); },
        });

        if (!wasActive)
        {
            MUHelper::g_MuHelper.Stop();
        }

        REQUIRE(MUHelper::g_MuHelper.IsActive() == wasActive);
        REQUIRE(MUHelper::g_MuHelper.StartTownTripManual());
        for (int i = 0; i < 20 && MUHelper::HnmoState().OnTrip(); ++i)
        {
            fixture.now += std::chrono::milliseconds(600);
            MUHelper::g_MuHelper.Tick(fixture.now);
        }

        CHECK(!MUHelper::HnmoState().OnTrip());
        CHECK(restarted == wasActive);
    }
}

TEST_CASE("CMuHelper unhelpful town trip pauses further trips until Auto Play restarts [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;

    int currentMap = 2;
    bool shopOpen = false;
    int tripCount = 0;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [] { return 1; },
        .isBagFull = [] { return true; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [](int x, int y) {
            Hero->PositionX = x;
            Hero->PositionY = y;
            return 0;
        },
        .warpToMap = [&currentMap, &tripCount](int mapId) {
            if (mapId == 0)
            {
                tripCount++;
            }
            currentMap = mapId;
            return true;
        },
        .countHealingPotions = [] { return 0; },
        .isShopOpen = [&shopOpen] { return shopOpen; },
        .talkToSeller = [&shopOpen] { shopOpen = true; return true; },
        .findJunkSlot = [] { return -1; },
        .findShopHealingPotionSlot = [] { return -1; },
        .closeShop = [&shopOpen] { shopOpen = false; },
        .restartHelper = [] { MUHelper::g_MuHelper.Start(); },
        .stopHelper = [] { MUHelper::g_MuHelper.Stop(); },
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.returnWhenBagFull = true;
    s.returnWhenOutOfPotions = true;
    s.sellJunk = true;

    fixture.now += std::chrono::milliseconds(100);
    MUHelper::g_MuHelper.Tick(fixture.now);
    REQUIRE(MUHelper::HnmoState().OnTrip());
    for (int i = 0; i < 20 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        fixture.now += std::chrono::milliseconds(600);
        MUHelper::g_MuHelper.Tick(fixture.now);
    }
    REQUIRE(!MUHelper::HnmoState().OnTrip());
    CHECK(tripCount == 1);

    // Even after 10 minutes (> 5-min cooldown), an unhelpful trip stays paused until Stop + Start.
    fixture.now += std::chrono::minutes(10);
    MUHelper::g_MuHelper.Tick(fixture.now);
    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(tripCount == 1);

    // Restarting Auto Play by hand clears the pause and allows a new trip.
    MUHelper::g_MuHelper.Stop();
    MUHelper::g_MuHelper.Start();
    MUHelper::g_MuHelper.Tick(fixture.now + std::chrono::milliseconds(100));
    CHECK(MUHelper::HnmoState().OnTrip());
}

TEST_CASE("CMuHelper manual Stop then Start after unhelpful trip clears pause even when RestartAfterTrip ran [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;

    int currentMap = 2;
    bool shopOpen = false;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [] { return 1; },
        .isBagFull = [] { return true; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [](int x, int y) {
            Hero->PositionX = x;
            Hero->PositionY = y;
            return 0;
        },
        .warpToMap = [&currentMap](int mapId) {
            currentMap = mapId;
            return true;
        },
        .countHealingPotions = [] { return 10; },
        .isShopOpen = [&shopOpen] { return shopOpen; },
        .talkToSeller = [&shopOpen] { shopOpen = true; return true; },
        .findJunkSlot = [] { return -1; },
        .closeShop = [&shopOpen] { shopOpen = false; },
        // Simulate server refusing the post-trip TriggerStart (Start() is not called by server).
        .restartHelper = [] {},
        .stopHelper = [] { MUHelper::g_MuHelper.Stop(); },
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.returnWhenBagFull = true;
    s.sellJunk = true;

    fixture.now += std::chrono::milliseconds(100);
    MUHelper::g_MuHelper.Tick(fixture.now);
    REQUIRE(MUHelper::HnmoState().OnTrip());
    for (int i = 0; i < 20 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        fixture.now += std::chrono::milliseconds(600);
        MUHelper::g_MuHelper.Tick(fixture.now);
    }
    REQUIRE(!MUHelper::HnmoState().OnTrip());

    // Even if RestartAfterTrip set m_restartAfterTrip and server refused, Stop + manual Start clears it.
    MUHelper::g_MuHelper.Stop();
    MUHelper::g_MuHelper.Start();
    MUHelper::g_MuHelper.Tick(fixture.now + std::chrono::milliseconds(100));
    CHECK(MUHelper::HnmoState().OnTrip());
}

TEST_CASE("CMuHelper stops immediately with message when warp back is refused [helper_actions]")
{
    HnmoPartAStateGuard guard;
    auto pol = MUHelper::HnmoState().Policy();
    pol.extrasTown.allowed = true;
    MUHelper::HnmoState().SetPolicyForTesting(pol);

    HelperActionFixture fixture;

    int currentMap = 2;
    bool shopOpen = false;
    int warpBackAttempts = 0;

    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .findHealingPotionSlot = [] { return 1; },
        .isBagFull = [] { return true; },
        .currentMap = [&currentMap] { return currentMap; },
        .walkToWithResult = [](int x, int y) {
            Hero->PositionX = x;
            Hero->PositionY = y;
            return 0;
        },
        .warpToMap = [&currentMap, &warpBackAttempts](int mapId) {
            if (mapId == 0)
            {
                currentMap = 0;
                return true;
            }
            warpBackAttempts++;
            return false; // Return warp refused
        },
        .countHealingPotions = [] { return 10; },
        .isShopOpen = [&shopOpen] { return shopOpen; },
        .talkToSeller = [&shopOpen] { shopOpen = true; return true; },
        .findJunkSlot = [] { return -1; },
        .closeShop = [&shopOpen] { shopOpen = false; },
        .restartHelper = [] { MUHelper::g_MuHelper.Start(); },
        .stopHelper = [] { MUHelper::g_MuHelper.Stop(); },
    });

    auto& s = MUHelper::HnmoState().Settings();
    s.returnWhenBagFull = true;
    s.sellJunk = true;

    fixture.now += std::chrono::milliseconds(100);
    MUHelper::g_MuHelper.Tick(fixture.now);
    REQUIRE(MUHelper::HnmoState().OnTrip());

    for (int i = 0; i < 15 && MUHelper::HnmoState().OnTrip(); ++i)
    {
        fixture.now += std::chrono::milliseconds(600);
        MUHelper::g_MuHelper.Tick(fixture.now);
    }

    CHECK(!MUHelper::HnmoState().OnTrip());
    CHECK(!MUHelper::g_MuHelper.IsActive());
    CHECK(warpBackAttempts == 1);
}

TEST_CASE("Target with no server answer for 5 seconds is excluded for 15 seconds [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.Tick(std::chrono::milliseconds(0));
    REQUIRE(submittedCasts.size() == 1);
    CHECK(submittedCasts.back().second == 123);

    // Still under 5 s (ticking every 1 s so Attack() stays active): continues attacking.
    for (int s = 1; s <= 4; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        REQUIRE(submittedCasts.size() == static_cast<std::size_t>(1 + s));
        CHECK(submittedCasts.back().second == 123);
    }

    // At 5 s with no answer at all: drops target and puts it on a 15 s cooldown.
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == 5);

    // Re-adding from server packets during the 15 s cooldown does not re-target it.
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick(std::chrono::seconds(14));
    CHECK(submittedCasts.size() == 5);

    // Once the 15 s cooldown expires, the target can be attacked again.
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick(std::chrono::seconds(1));
    REQUIRE(submittedCasts.size() == 6);
    CHECK(submittedCasts.back().second == 123);
}

TEST_CASE("Misses extend timeout to 20 seconds and a real hit keeps the target [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.Tick(std::chrono::milliseconds(0));
    REQUIRE(submittedCasts.size() == 1);
    CHECK(submittedCasts.back().second == 123);

    // 10 s of misses (damage == 0): server is answering, so target is NOT dropped at 5 s.
    for (int s = 1; s <= 10; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        REQUIRE(submittedCasts.size() == static_cast<std::size_t>(1 + s));
        CHECK(submittedCasts.back().second == 123);
        MUHelper::g_MuHelper.RecordTargetHit(123, 0);
    }

    // A real hit (damage > 0) at 10 s resets both the 5 s no-answer and 20 s miss-only timers.
    MUHelper::g_MuHelper.RecordTargetHit(123, 250);

    // 19 s more of misses after the real hit keeps the target.
    for (int s = 1; s <= 19; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        REQUIRE(submittedCasts.size() == static_cast<std::size_t>(11 + s));
        CHECK(submittedCasts.back().second == 123);
        MUHelper::g_MuHelper.RecordTargetHit(123, 0);
    }

    // At 20 s since the last real hit with only misses, target is excluded for 15 s.
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == 30);

    // Re-adding during the 15 s cooldown does not re-target it.
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick(std::chrono::seconds(14));
    CHECK(submittedCasts.size() == 30);

    // After the 15 s cooldown expires, target can be attacked again.
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick(std::chrono::seconds(1));
    REQUIRE(submittedCasts.size() == 31);
    CHECK(submittedCasts.back().second == 123);
}

TEST_CASE("Pausing Attack for 6 seconds resets timers instead of dropping the target [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.Tick(std::chrono::milliseconds(0));
    REQUIRE(submittedCasts.size() == 1);
    CHECK(submittedCasts.back().second == 123);

    // Attack continuously for 3 s without any server answer.
    for (int s = 1; s <= 3; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        REQUIRE(submittedCasts.size() == static_cast<std::size_t>(1 + s));
        CHECK(submittedCasts.back().second == 123);
    }

    // Simulate 6 s of looting/buffing/healing where Attack() is not called.
    fixture.Tick(std::chrono::seconds(6));
    // Resuming Attack() after > 3 s pause resets the timers and keeps attacking the same target.
    REQUIRE(submittedCasts.size() == 5);
    CHECK(submittedCasts.back().second == 123);

    // Continues attacking for 4 more seconds after resuming (fresh 5 s window).
    for (int s = 1; s <= 4; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        REQUIRE(submittedCasts.size() == static_cast<std::size_t>(5 + s));
        CHECK(submittedCasts.back().second == 123);
    }

    // At 5 s after resuming with still no server answer, drops the target.
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == 9);
}

TEST_CASE("A 2 second gap between casts does not reset the 5 second no-answer clock [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.Tick(std::chrono::milliseconds(0));
    REQUIRE(submittedCasts.size() == 1);
    CHECK(submittedCasts.back().second == 123);

    // 2 s gap (<= 3 s threshold, e.g. between combo casts) keeps the no-answer clock running.
    fixture.Tick(std::chrono::seconds(2));
    REQUIRE(submittedCasts.size() == 2);
    CHECK(submittedCasts.back().second == 123);

    // Another 2 s gap reaches 4 s total without an answer: still attacking.
    fixture.Tick(std::chrono::seconds(2));
    REQUIRE(submittedCasts.size() == 3);
    CHECK(submittedCasts.back().second == 123);

    // At 5 s total with still no server answer, drops the target.
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == 3);
}

TEST_CASE("Unreachable target keeps existing 2 second retry cooldown [helper_actions]")
{
    HelperActionFixture fixture;
    targetCastResults[123] = GameLogic::Automation::SkillResult::NoPath;
    fixture.Tick(std::chrono::milliseconds(0));
    REQUIRE(submittedCasts.size() == 1);
    CHECK(submittedCasts.back().second == 123);

    // After 1 s, still within the existing 2 s retry cooldown.
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == 1);

    // After 2 s total, the target is retried as before.
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick(std::chrono::seconds(1));
    REQUIRE(submittedCasts.size() == 2);
    CHECK(submittedCasts.back().second == 123);
}

TEST_CASE("Multiple targets can be excluded simultaneously without clobbering each other [helper_actions]")
{
    HelperActionFixture fixture;
    auto& second = fixture.characters[1];
    second.Key = 124;
    second.Object.Live = true;
    second.Object.Kind = KIND_MONSTER;
    second.PositionX = second.TargetX = HeroTile + 2;
    second.PositionY = second.TargetY = HeroRow;
    MUHelper::g_MuHelper.AddTarget(second.Key, false);

    // Attack target 123 (closer) starting at t = 0.
    fixture.Tick(std::chrono::milliseconds(0));
    REQUIRE(submittedCasts.size() == 1);
    CHECK(submittedCasts.back().second == 123);

    // Drop target 123 at t = 5 s (cooldown until t = 20 s).
    for (int s = 1; s <= 4; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        CHECK(submittedCasts.back().second == 123);
    }
    const std::size_t castsBeforeDrop123 = submittedCasts.size();
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == castsBeforeDrop123);

    // Attack target 124 at t = 6 s (re-adding 123 must not interrupt 123's cooldown).
    MUHelper::g_MuHelper.AddTarget(123, false);
    fixture.Tick(std::chrono::seconds(1));
    REQUIRE(submittedCasts.size() == castsBeforeDrop123 + 1);
    CHECK(submittedCasts.back().second == 124);

    // Drop target 124 at t = 11 s (cooldown until t = 26 s).
    for (int s = 1; s <= 4; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        CHECK(submittedCasts.back().second == 124);
    }
    const std::size_t castsBeforeDrop124 = submittedCasts.size();
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == castsBeforeDrop124);

    // Both 123 and 124 are excluded simultaneously at t = 12 s.
    MUHelper::g_MuHelper.AddTarget(123, false);
    MUHelper::g_MuHelper.AddTarget(124, false);
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == castsBeforeDrop124);

    // At t = 20 s, 123's cooldown has expired while 124 is still excluded until t = 26 s.
    MUHelper::g_MuHelper.AddTarget(123, false);
    MUHelper::g_MuHelper.AddTarget(124, false);
    fixture.Tick(std::chrono::seconds(8));
    REQUIRE(submittedCasts.size() == castsBeforeDrop124 + 1);
    CHECK(submittedCasts.back().second == 123);

    // Removing 123 confirms 124 is still cooling down at t = 21 s.
    MUHelper::g_MuHelper.DeleteTarget(123);
    MUHelper::g_MuHelper.AddTarget(124, false);
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == castsBeforeDrop124 + 1);

    // At t = 26 s, 124's cooldown expires and it is attacked again.
    MUHelper::g_MuHelper.AddTarget(124, false);
    fixture.Tick(std::chrono::seconds(5));
    REQUIRE(submittedCasts.size() == castsBeforeDrop124 + 2);
    CHECK(submittedCasts.back().second == 124);
}

TEST_CASE("Answered target stays selected through 6 seconds of Busy without a new cast [helper_actions]")
{
    HelperActionFixture fixture;
    fixture.Tick(std::chrono::milliseconds(0));
    REQUIRE(submittedCasts.size() == 1);
    CHECK(submittedCasts.back().second == 123);

    // Server answers with real damage, clearing the no-answer timer.
    MUHelper::g_MuHelper.RecordTargetHit(123, 100);

    // 6 s of Busy (ticking every 1 s so Attack() stays active) must NOT drop the target.
    targetCastResults[123] = GameLogic::Automation::SkillResult::Busy;
    for (int s = 1; s <= 6; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        REQUIRE(submittedCasts.size() == static_cast<std::size_t>(1 + s));
        CHECK(submittedCasts.back().second == 123);
    }

    // Resume casting, answer with a miss (damage == 0), then 6 more seconds of Busy: target still stays.
    targetCastResults.erase(123);
    fixture.Tick(std::chrono::seconds(1));
    REQUIRE(submittedCasts.size() == 8);
    CHECK(submittedCasts.back().second == 123);
    MUHelper::g_MuHelper.RecordTargetHit(123, 0);

    targetCastResults[123] = GameLogic::Automation::SkillResult::Busy;
    for (int s = 1; s <= 6; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        REQUIRE(submittedCasts.size() == static_cast<std::size_t>(8 + s));
        CHECK(submittedCasts.back().second == 123);
    }

    // Once casting resumes with no server answer, the 5 s no-answer timeout starts at that cast.
    targetCastResults.erase(123);
    fixture.Tick(std::chrono::seconds(1));
    REQUIRE(submittedCasts.size() == 15);
    CHECK(submittedCasts.back().second == 123);
    for (int s = 1; s <= 4; ++s)
    {
        fixture.Tick(std::chrono::seconds(1));
        REQUIRE(submittedCasts.size() == static_cast<std::size_t>(15 + s));
        CHECK(submittedCasts.back().second == 123);
    }
    fixture.Tick(std::chrono::seconds(1));
    CHECK(submittedCasts.size() == 19);
}

TEST_CASE("EmitAlert follows live UI locale changes between English and Vietnamese [helper_actions]")
{
    HnmoPartAStateGuard stateGuard;
    HelperActionFixture fixture;
    const std::wstring previousLocale = GameConfig::GetInstance().GetUILocale();
    struct LocaleGuard
    {
        std::wstring locale;
        ~LocaleGuard() { GameConfig::GetInstance().SetUILocale(locale); }
    } localeGuard{previousLocale};

    std::vector<std::wstring> alerts;
    bool bagFull = false;
    MUHelper::g_MuHelper.SetTestHooksForTesting({
        .isBagFull = [&bagFull] { return bagFull; },
        .onAlert = [&alerts](const std::wstring& msg) { alerts.push_back(msg); },
    });
    MUHelper::HnmoState().Settings().alertOnBagFull = true;

    GameConfig::GetInstance().SetUILocale(L"en");
    bagFull = true;
    fixture.Tick();
    REQUIRE(alerts.size() == 1);
    CHECK(alerts[0] == L"Auto play: your bag is full.");

    bagFull = false;
    fixture.Tick();
    GameConfig::GetInstance().SetUILocale(L"vi");
    bagFull = true;
    fixture.Tick();
    REQUIRE(alerts.size() == 2);
    CHECK(alerts[1] == L"Tự động: túi đồ của bạn đã đầy.");

    bagFull = false;
    fixture.Tick();
    GameConfig::GetInstance().SetUILocale(L"en");
    bagFull = true;
    fixture.Tick();
    REQUIRE(alerts.size() == 3);
    CHECK(alerts[2] == L"Auto play: your bag is full.");
}
