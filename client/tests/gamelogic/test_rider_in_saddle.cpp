// Tests that mounted riders stay in the saddle for every skill on all 4 mounts outside safe zones,
// that magic keeps 155 on Uniria/Dinorant while using 86 on Dark Horse and 97 on Fenrir, that
// YDG_ADD_SKILL_RIDING_ANIMATIONS stays off, and that Rage Fighter hits hang on the skill rather
// than on the shown pose (CurrentAction).

#include "stdafx.h"
#include "doctest.h"

#include "Core/Globals/_enum.h"
#include "Core/Utilities/Random.h"
#include "Data/GameData/ItemData/ItemDatabase.h"
#include "Data/GameData/ItemData/ItemDefinition.h"
#include "Data/GameData/ItemData/ItemModelSlots.h"
#include "Engine/AI/ZzzAI.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInterface.h"
#include "GameLogic/Combat/ClassAttack.h"
#include "GameLogic/Combat/HnmoSkillCast.h"
#include "GameLogic/Combat/MasterActiveSkillCast.h"
#include "GameLogic/Combat/SkillCast.h"
#include "GameLogic/Skills/SkillManager.h"
#include "GameLogic/Skills/SummonSystem.h"
#include "GameLogic/Social/MonkSystem.h"
#include "Network/Server/WSclient.h"
#include "Render/Effects/Behaviors/MoveHandlers.h"
#include "Render/Effects/EffectBlurs.h"
#include "Render/Effects/ZzzEffect.h"
#include "Render/Models/ZzzBMD.h"
#include "Render/Terrain/ZzzLodTerrain.h"
#include "Scenes/SceneCore.h"
#include "World/MapInfra/MapManager.h"
#include "World/MapInfra/w_MapProcess.h"

#include <algorithm>
#include <array>
#include <memory>
#include <vector>

void ReceiveAction(const BYTE* receiveBuffer, int size);
BOOL ReceiveMagic(const BYTE* ReceiveBuffer, int Size, BOOL bEncrypted);
BOOL ReceiveMagicContinue(const BYTE* ReceiveBuffer, int Size, BOOL bEncrypted);
void ReceiveChainMagic(const BYTE* ReceiveBuffer);
BOOL ReceiveStraightAttack(const BYTE* ReceiveBuffer, int Size, BOOL bEncrypted);
void SetPlayerBow(CHARACTER* c);
void SetPlayerHighBow(CHARACTER* c);
void CreateWeaponBlur(CHARACTER* c, OBJECT* o, BMD* b);

extern int HeroIndex;
extern int AttackPlayer;
extern int SelectedCharacter;
extern MovementSkill g_MovementSkill;
extern int TargetX;
extern int TargetY;

namespace
{
constexpr int HeroSlot = 0;
constexpr int OtherSlot = 1;
constexpr int TargetSlot = 2;
constexpr int HeroKeyVal = 0x0300;
constexpr int OtherKeyVal = 0x0301;
constexpr int TargetKeyVal = 0x0302;
constexpr int TileX = 120;
constexpr int TileY = 120;

struct MountCase
{
    int helperModel;
    int expectedGenericPose;
    const char* name;
};

constexpr std::array<MountCase, 4> AllMounts = {{
    {MODEL_HORN_OF_FENRIR, 97, "Fenrir"},
    {MODEL_HORN_OF_UNIRIA, 68, "Uniria"},
    {MODEL_HORN_OF_DINORANT, 69, "Dinorant"},
    {MODEL_DARK_HORSE_ITEM, 86, "Dark Horse"},
}};

struct RiderSaddleFixture
{
    std::unique_ptr<CHARACTER[]> characters = std::make_unique<CHARACTER[]>(MAX_CHARACTERS_CLIENT + 1);
    std::unique_ptr<BMD[]> models = std::make_unique<BMD[]>(MAX_MODELS);
    std::unique_ptr<CHARACTER_MACHINE> machine = std::make_unique<CHARACTER_MACHINE>();
    std::array<SKILL_ATTRIBUTE, MAX_SKILLS> attributes{};
    std::vector<Data::Items::ItemDefinition> previousItems;
    std::array<WORD, 9> previousWalls{};

    CHARACTER_MACHINE* previousMachine = CharacterMachine;
    CHARACTER_ATTRIBUTE* previousAttribute = CharacterAttribute;
    CHARACTER* previousCharacters = CharactersClient;
    CHARACTER* previousHero = Hero;
    BMD* previousModels = Models;
    SKILL_ATTRIBUTE* previousSkillAttributes = SkillAttribute;
    int previousHeroIndex = HeroIndex;
    int previousHeroKey = HeroKey;
    int previousAttacker = AttackPlayer;
    int previousSelected = SelectedCharacter;
    MovementSkill previousMovementSkill = g_MovementSkill;
    int previousTargetX = TargetX;
    int previousTargetY = TargetY;
    float previousFrameFactor = FPS_ANIMATION_FACTOR;
    EGameScene previousScene = SceneFlag;
    int previousWorld = gMapManager.WorldActive;
    MapProcessPtr previousMapProcess = g_MapProcess;

    RiderSaddleFixture()
    {
        for (const Data::Items::ItemDefinition& slot : g_ItemDatabase.GetAllSlots())
        {
            if (slot.Exists())
            {
                previousItems.push_back(slot);
            }
        }
        InstallTestItems();

        FPS_ANIMATION_FACTOR = 1.f;
        SceneFlag = MAIN_SCENE;
        gMapManager.WorldActive = WD_0LORENCIA;
        g_MapProcess = MapProcess::Make();
        CharactersClient = characters.get();
        Models = models.get();
        Models[MODEL_PLAYER].Actions = new Action_t[MAX_PLAYER_ACTION]{};
        Models[MODEL_PLAYER].NumActions = MAX_PLAYER_ACTION;
        for (int i = 0; i < MAX_PLAYER_ACTION; ++i)
        {
            Models[MODEL_PLAYER].Actions[i].NumAnimationKeys = 100;
            Models[MODEL_PLAYER].Actions[i].PlaySpeed = 0.3f;
        }
        Models[MODEL_PLAYER].Bones = new Bone_t[MAX_BONES]{};
        Models[MODEL_PLAYER].NumBones = MAX_BONES;
        for (int i = 0; i < MAX_BONES; ++i)
        {
            Models[MODEL_PLAYER].Bones[i].Dummy = true;
        }
        Models[MODEL_EFFECT_FLAME_STRIKE].Actions = new Action_t[1]{};
        Models[MODEL_EFFECT_FLAME_STRIKE].NumActions = 1;
        Models[MODEL_EFFECT_FLAME_STRIKE].Actions[0].NumAnimationKeys = 20;
        Models[MODEL_EFFECT_FLAME_STRIKE].Actions[0].PlaySpeed = 0.5f;
        Models[MODEL_EFFECT_FLAME_STRIKE].Bones = new Bone_t[16]{};
        Models[MODEL_EFFECT_FLAME_STRIKE].NumBones = 16;
        for (int i = 0; i < 16; ++i)
        {
            Models[MODEL_EFFECT_FLAME_STRIKE].Bones[i].Dummy = true;
        }
        CharacterMachine = machine.get();
        CharacterAttribute = &machine->Character;
        SkillAttribute = attributes.data();
        CharacterAttribute->AttackSpeed = 50;
        CharacterAttribute->MagicSpeed = 50;

        HeroIndex = HeroSlot;
        HeroKey = HeroKeyVal;
        Hero = &characters[HeroSlot];
        SelectedCharacter = TargetSlot;
        TargetX = TileX;
        TargetY = TileY;
        g_MovementSkill = {};

        for (int slot = HeroSlot; slot <= TargetSlot; ++slot)
        {
            CHARACTER& ch = characters[slot];
            ch.Key = static_cast<short>(HeroKeyVal + slot);
            ch.Object.Live = true;
            ch.Object.Visible = true;
            ch.Object.Kind = KIND_PLAYER;
            ch.Object.Type = MODEL_PLAYER;
            ch.Object.CurrentAction = PLAYER_STOP_MALE;
            ch.Object.OwnsBoneTransform = true;
            ch.Object.BoneTransform = new vec34_t[MAX_BONES]{};
            ch.PositionX = TileX;
            ch.PositionY = TileY;
            ch.TargetX = TileX;
            ch.TargetY = TileY;
            ch.Object.Position[0] = (TileX + 0.5f) * TERRAIN_SCALE;
            ch.Object.Position[1] = (TileY + 0.5f) * TERRAIN_SCALE;
            ch.TargetPosition[0] = ch.Object.Position[0] + TERRAIN_SCALE;
            ch.TargetPosition[1] = ch.Object.Position[1];
            ch.Helper.Type = -1;
            ch.SafeZone = false;
            ch.Weapon[0].Type = -1;
            ch.Weapon[1].Type = -1;
            ch.Wing.Type = -1;
            ch.m_iDeleteTime = -128;
        }

        int wallIdx = 0;
        for (int dy = -1; dy <= 1; ++dy)
        {
            for (int dx = -1; dx <= 1; ++dx)
            {
                auto& wall = TerrainWall[TERRAIN_INDEX(TileX + dx, TileY + dy)];
                previousWalls[wallIdx++] = wall;
                wall = 0;
            }
        }

        g_CMonkSystem.InitConsecutiveState();
        g_CMonkSystem.InitEffectOnce();
        g_CMonkSystem.InitDarksideTarget();
    }

    ~RiderSaddleFixture()
    {
        g_CMonkSystem.InitConsecutiveState();
        g_CMonkSystem.InitEffectOnce();
        g_CMonkSystem.InitDarksideTarget();

        for (int slot = HeroSlot; slot <= TargetSlot; ++slot)
        {
            delete[] characters[slot].Object.BoneTransform;
            characters[slot].Object.BoneTransform = nullptr;
            characters[slot].Object.OwnsBoneTransform = false;
        }

        int wallIdx = 0;
        for (int dy = -1; dy <= 1; ++dy)
        {
            for (int dx = -1; dx <= 1; ++dx)
            {
                TerrainWall[TERRAIN_INDEX(TileX + dx, TileY + dy)] = previousWalls[wallIdx++];
            }
        }

        g_ItemDatabase.Build(previousItems);
        g_MapProcess = previousMapProcess;
        gMapManager.WorldActive = previousWorld;
        SceneFlag = previousScene;
        FPS_ANIMATION_FACTOR = previousFrameFactor;
        TargetX = previousTargetX;
        TargetY = previousTargetY;
        g_MovementSkill = previousMovementSkill;
        SelectedCharacter = previousSelected;
        AttackPlayer = previousAttacker;
        HeroKey = previousHeroKey;
        HeroIndex = previousHeroIndex;
        SkillAttribute = previousSkillAttributes;
        CharacterAttribute = previousAttribute;
        CharacterMachine = previousMachine;
        Models = previousModels;
        Hero = previousHero;
        CharactersClient = previousCharacters;
    }

    void InstallTestItems()
    {
        auto makeMount = [](int number, const char* name)
        {
            Data::Items::ItemDefinition def;
            def.group = 13;
            def.number = number;
            def.names.Set("en", name);
            def.slot = Data::Items::ItemSlot::Pet;
            def.tags.Set(Data::Items::ItemTag::Mount);
            if (number == 2 || number == 3 || number == 37)
            {
                def.tags.Set(Data::Items::ItemTag::HornMount);
            }
            return def;
        };

        Data::Items::ItemDefinition bow;
        bow.group = 4;
        bow.number = 0;
        bow.names.Set("en", "Short Bow");
        bow.slot = Data::Items::ItemSlot::OffHand;
        bow.weaponKind = Data::Items::WeaponKind::Bow;
        bow.twoHanded = true;

        Data::Items::ItemDefinition crossbow;
        crossbow.group = 4;
        crossbow.number = 8;
        crossbow.names.Set("en", "Crossbow");
        crossbow.slot = Data::Items::ItemSlot::MainHand;
        crossbow.weaponKind = Data::Items::WeaponKind::Crossbow;
        crossbow.twoHanded = true;

        Data::Items::ItemDefinition staff;
        staff.group = 5;
        staff.number = 0;
        staff.names.Set("en", "Skull Staff");
        staff.slot = Data::Items::ItemSlot::MainHand;
        staff.weaponKind = Data::Items::WeaponKind::Staff;

        g_ItemDatabase.Build(std::array{
            makeMount(2, "Horn of Uniria"),
            makeMount(3, "Horn of Dinorant"),
            makeMount(4, "Dark Horse"),
            makeMount(37, "Horn of Fenrir"),
            bow,
            crossbow,
            staff,
        });
    }

    CHARACTER& Other()
    {
        return characters[OtherSlot];
    }

    void ResetAction(CHARACTER& c)
    {
        c.Object.CurrentAction = PLAYER_STOP_MALE;
        c.Object.AnimationFrame = 0.f;
        c.Object.Teleport = TELEPORT_NONE;
        c.Skill = 0;
        c.AttackTime = 0;
    }

    void SendMagicPacket(WORD skill, int sourceKey, int targetKey)
    {
        const std::array<BYTE, 9> packet{
            0xC1,
            9,
            0x19,
            static_cast<BYTE>(skill >> 8),
            static_cast<BYTE>(skill & 0xFF),
            static_cast<BYTE>(sourceKey >> 8),
            static_cast<BYTE>(sourceKey & 0xFF),
            static_cast<BYTE>(targetKey >> 8),
            static_cast<BYTE>(targetKey & 0xFF),
        };
        ReceiveMagic(packet.data(), static_cast<int>(packet.size()), FALSE);
    }

    void SendMagicContinuePacket(WORD skill, int sourceKey, BYTE x = TileX, BYTE y = TileY)
    {
        const std::array<BYTE, 10> packet{
            0xC1,
            10,
            0x1E,
            static_cast<BYTE>(skill >> 8),
            static_cast<BYTE>(skill & 0xFF),
            static_cast<BYTE>(sourceKey >> 8),
            static_cast<BYTE>(sourceKey & 0xFF),
            x,
            y,
            0,
        };
        ReceiveMagicContinue(packet.data(), static_cast<int>(packet.size()), FALSE);
    }

    void SendChainMagicPacket(WORD skill, int sourceKey)
    {
        PRECEIVE_CHAIN_MAGIC packet{};
        packet.Header.m_Header.Code = 0xC1;
        packet.Header.m_Header.Size = sizeof(PRECEIVE_CHAIN_MAGIC);
        packet.Header.m_Header.HeadCode = 0xBF;
        packet.Header.m_bySubCode = 0x0A;
        packet.MagicH = static_cast<BYTE>(skill >> 8);
        packet.MagicL = static_cast<BYTE>(skill & 0xFF);
        packet.wUserIndex = static_cast<WORD>(sourceKey);
        packet.byCount = 0;
        ReceiveChainMagic(reinterpret_cast<const BYTE*>(&packet));
    }

    void SendStraightAttackPacket(WORD skill, int sourceKey, int targetKey)
    {
        const std::array<BYTE, 9> packet{
            0xC1,
            9,
            0x4A,
            static_cast<BYTE>(skill >> 8),
            static_cast<BYTE>(skill & 0xFF),
            static_cast<BYTE>(sourceKey >> 8),
            static_cast<BYTE>(sourceKey & 0xFF),
            static_cast<BYTE>(targetKey >> 8),
            static_cast<BYTE>(targetKey & 0xFF),
        };
        ReceiveStraightAttack(packet.data(), static_cast<int>(packet.size()), FALSE);
    }

    void SendActionPacket(int sourceKey, BYTE action)
    {
        const std::array<BYTE, 9> packet{
            0xC1,
            9,
            0x18,
            static_cast<BYTE>(sourceKey >> 8),
            static_cast<BYTE>(sourceKey & 0xFF),
            1,
            action,
            static_cast<BYTE>(TargetKeyVal >> 8),
            static_cast<BYTE>(TargetKeyVal & 0xFF),
        };
        ReceiveAction(packet.data(), static_cast<int>(packet.size()));
    }
};
} // namespace

TEST_CASE("YDG_ADD_SKILL_RIDING_ANIMATIONS stays off [gamelogic][combat][rider]")
{
#ifdef YDG_ADD_SKILL_RIDING_ANIMATIONS
    FAIL("YDG_ADD_SKILL_RIDING_ANIMATIONS must stay off");
#endif
    CHECK(PLAYER_SKILL_RIDER == 68);
    CHECK(PLAYER_SKILL_RIDER_FLY == 69);
    CHECK(PLAYER_ATTACK_RIDE_ATTACK_MAGIC == 86);
    CHECK(PLAYER_FENRIR_ATTACK_MAGIC == 97);
    CHECK(PLAYER_RIDE_SKILL == 155);
}

TEST_CASE("SetRiderAwareAction maps all four mounts outside safe zones and respects safe zones "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& c = fx.Other();

    for (const MountCase& mount : AllMounts)
    {
        CAPTURE(mount.name);
        c.Helper.Type = static_cast<short>(mount.helperModel);

        c.SafeZone = false;
        fx.ResetAction(c);
        GameLogic::Combat::SetRiderAwareAction(&c, PLAYER_ATTACK_SKILL_WHEEL);
        CHECK(c.Object.CurrentAction == mount.expectedGenericPose);

        c.SafeZone = true;
        fx.ResetAction(c);
        GameLogic::Combat::SetRiderAwareAction(&c, PLAYER_ATTACK_SKILL_WHEEL);
        CHECK(c.Object.CurrentAction == PLAYER_ATTACK_SKILL_WHEEL);
    }

    c.Helper.Type = -1;
    c.SafeZone = false;
    fx.ResetAction(c);
    GameLogic::Combat::SetRiderAwareAction(&c, PLAYER_ATTACK_SKILL_WHEEL);
    CHECK(c.Object.CurrentAction == PLAYER_ATTACK_SKILL_WHEEL);
}

TEST_CASE("SetPlayerMagic keeps 155 on Uniria and Dinorant while using 97 on Fenrir and 86 on Dark Horse "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& c = fx.Other();
    c.Class = CLASS_SUMMONER;
    c.SafeZone = false;

    c.Helper.Type = MODEL_HORN_OF_UNIRIA;
    fx.ResetAction(c);
    SetPlayerMagic(&c);
    CHECK(c.Object.CurrentAction == 155);

    c.Helper.Type = MODEL_HORN_OF_DINORANT;
    fx.ResetAction(c);
    SetPlayerMagic(&c);
    CHECK(c.Object.CurrentAction == 155);

    c.Helper.Type = MODEL_HORN_OF_FENRIR;
    fx.ResetAction(c);
    SetPlayerMagic(&c);
    CHECK(c.Object.CurrentAction == 97);

    c.Helper.Type = MODEL_DARK_HORSE_ITEM;
    fx.ResetAction(c);
    SetPlayerMagic(&c);
    CHECK(c.Object.CurrentAction == 86);

    c.SafeZone = true;
    fx.ResetAction(c);
    SetPlayerMagic(&c);
    CHECK(c.Object.CurrentAction == PLAYER_SKILL_ELF1);
}

TEST_CASE("Summoner on Dark Horse stays in saddle 86 across own and remote casts "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;

    // Own Summoner (Hero) casting via SkillCast.cpp + SummonSystem.cpp
    CHARACTER& hero = *Hero;
    hero.Class = CLASS_SUMMONER;
    hero.Helper.Type = MODEL_DARK_HORSE_ITEM;
    hero.SafeZone = false;
    g_MovementSkill.m_bMagic = TRUE;
    g_MovementSkill.m_iSkill = 0;
    g_MovementSkill.m_iTarget = TargetSlot;

    for (const ActionSkillType skill : {AT_SKILL_ALICE_DRAINLIFE, AT_SKILL_ALICE_LIGHTNINGORB,
                                        AT_SKILL_ALICE_CHAINLIGHTNING, AT_SKILL_ALICE_BERSERKER,
                                        AT_SKILL_ALICE_WEAKNESS, AT_SKILL_ALICE_ENERVATION})
    {
        CAPTURE(skill);
        CharacterAttribute->Skill[0] = skill;
        fx.ResetAction(hero);
        GameLogic::Combat::UseSkillSummon(&hero, &hero.Object);
        CHECK(hero.Object.CurrentAction == 86);
    }

    fx.ResetAction(hero);
    g_SummonSystem.CastSummonSkill(AT_SKILL_SUMMON_EXPLOSION, &hero, &hero.Object, TileX, TileY);
    CHECK(hero.Object.CurrentAction == 86);

    // Other Summoner on Dark Horse via MasterActiveSkillCast, HnmoSkillCast, and WSclient
    CHARACTER& other = fx.Other();
    other.Class = CLASS_SUMMONER;
    other.Helper.Type = MODEL_DARK_HORSE_ITEM;
    other.SafeZone = false;

    fx.ResetAction(other);
    GameLogic::Combat::ShowMasterActiveSkill(&other, &fx.characters[TargetSlot], AT_SKILL_BLIND, TileX, TileY);
    CHECK(other.Object.CurrentAction == 86);

    fx.ResetAction(other);
    GameLogic::Combat::ShowHnmoSkill(&other, &fx.characters[TargetSlot], 716, TileX, TileY); // Shadow Ravens (Curse)
    CHECK(other.Object.CurrentAction == 86);

    fx.ResetAction(other);
    GameLogic::Combat::ShowHnmoSkill(&other, &fx.characters[TargetSlot], 720, TileX, TileY); // Poison Soul (Magic)
    CHECK(other.Object.CurrentAction == 86);

    for (const WORD skill : {AT_SKILL_ALICE_SLEEP, AT_SKILL_ALICE_BLIND, AT_SKILL_ALICE_THORNS,
                             AT_SKILL_ALICE_BERSERKER})
    {
        CAPTURE(skill);
        fx.ResetAction(other);
        fx.SendMagicPacket(skill, OtherKeyVal, TargetKeyVal);
        CHECK(other.Object.CurrentAction == 86);
    }

    for (const WORD skill : {AT_SKILL_ALICE_LIGHTNINGORB, AT_SKILL_ALICE_DRAINLIFE, AT_SKILL_ALICE_WEAKNESS,
                             AT_SKILL_ALICE_ENERVATION, AT_SKILL_LIGHTNING_SHOCK})
    {
        CAPTURE(skill);
        fx.ResetAction(other);
        fx.SendMagicContinuePacket(skill, OtherKeyVal);
        CHECK(other.Object.CurrentAction == 86);
    }

    fx.ResetAction(other);
    fx.SendChainMagicPacket(AT_SKILL_ALICE_CHAINLIGHTNING, OtherKeyVal);
    CHECK(other.Object.CurrentAction == 86);
}

TEST_CASE("Deep Impact and Multi Shot keep riders in the saddle across all four mounts "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& other = fx.Other();
    other.Class = CLASS_ELF;
    other.SafeZone = false;
    other.Weapon[0].Type = -1;
    other.Weapon[1].Type = MODEL_SHORT_BOW;

    // Deep Impact: own character (SetPlayerHighBowAttack) and other player (SetPlayerHighBow / ReceiveMagic)
    struct ExpectedBowCase
    {
        int helperModel;
        int deepImpactBow;
        int multiShotBow;
    };
    const std::array<ExpectedBowCase, 4> cases = {{
        {MODEL_HORN_OF_FENRIR, 97, PLAYER_FENRIR_ATTACK_BOW},
        {MODEL_HORN_OF_UNIRIA, PLAYER_ATTACK_RIDE_BOW_UP, PLAYER_ATTACK_RIDE_BOW},
        {MODEL_HORN_OF_DINORANT, PLAYER_ATTACK_RIDE_BOW_UP, PLAYER_ATTACK_RIDE_BOW},
        {MODEL_DARK_HORSE_ITEM, 86, 86},
    }};

    for (const ExpectedBowCase& c : cases)
    {
        CAPTURE(c.helperModel);
        other.Helper.Type = static_cast<short>(c.helperModel);

        fx.ResetAction(other);
        SetPlayerHighBowAttack(&other);
        CHECK(other.Object.CurrentAction == c.deepImpactBow);

        fx.ResetAction(other);
        fx.SendMagicPacket(AT_SKILL_DEEPIMPACT, OtherKeyVal, TargetKeyVal);
        CHECK(other.Object.CurrentAction == c.deepImpactBow);

        fx.ResetAction(other);
        SetPlayerBow(&other);
        CHECK(other.Object.CurrentAction == c.multiShotBow);

        fx.ResetAction(other);
        fx.SendMagicPacket(AT_SKILL_MULTI_SHOT, OtherKeyVal, TargetKeyVal);
        CHECK(other.Object.CurrentAction == c.multiShotBow);

        fx.ResetAction(other);
        fx.SendMagicContinuePacket(AT_SKILL_MULTI_SHOT, OtherKeyVal);
        CHECK(other.Object.CurrentAction == c.multiShotBow);
    }

    // Crossbow variant for Deep Impact and Multi Shot on all 4 mounts
    other.Weapon[0].Type = MODEL_CROSSBOW;
    other.Weapon[1].Type = -1;
    const std::array<ExpectedBowCase, 4> xbowCases = {{
        {MODEL_HORN_OF_FENRIR, 97, PLAYER_FENRIR_ATTACK_CROSSBOW},
        {MODEL_HORN_OF_UNIRIA, PLAYER_ATTACK_RIDE_CROSSBOW_UP, PLAYER_ATTACK_RIDE_CROSSBOW},
        {MODEL_HORN_OF_DINORANT, PLAYER_ATTACK_RIDE_CROSSBOW_UP, PLAYER_ATTACK_RIDE_CROSSBOW},
        {MODEL_DARK_HORSE_ITEM, 86, 86},
    }};

    for (const ExpectedBowCase& c : xbowCases)
    {
        CAPTURE(c.helperModel);
        other.Helper.Type = static_cast<short>(c.helperModel);

        fx.ResetAction(other);
        SetPlayerHighBowAttack(&other);
        CHECK(other.Object.CurrentAction == c.deepImpactBow);

        fx.ResetAction(other);
        SetPlayerHighBow(&other);
        CHECK(other.Object.CurrentAction == c.deepImpactBow);

        fx.ResetAction(other);
        SetPlayerBow(&other);
        CHECK(other.Object.CurrentAction == c.multiShotBow);
    }
}

TEST_CASE("Teleport keeps riders in the saddle across all four mounts for own and remote casts "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& other = fx.Other();
    other.Class = CLASS_WIZARD;

    for (const MountCase& mount : AllMounts)
    {
        CAPTURE(mount.name);
        other.Helper.Type = static_cast<short>(mount.helperModel);
        other.SafeZone = false;

        fx.ResetAction(other);
        SetPlayerTeleport(&other);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        CreateTeleportBegin(&other.Object, &other);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        CreateTeleportEnd(&other.Object, &other);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendMagicPacket(AT_SKILL_TELEPORT, OtherKeyVal, TargetKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);
    }

    other.Helper.Type = MODEL_HORN_OF_FENRIR;
    other.SafeZone = true;
    fx.ResetAction(other);
    SetPlayerTeleport(&other);
    CHECK(other.Object.CurrentAction == PLAYER_SKILL_TELEPORT);
}

TEST_CASE("MasterActiveSkillCast, HnmoSkillCast, SkillCast, and WSclient keep riders in saddle across all mounts "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& hero = *Hero;
    CHARACTER& other = fx.Other();

    g_MovementSkill.m_bMagic = TRUE;
    g_MovementSkill.m_iSkill = 0;
    g_MovementSkill.m_iTarget = TargetSlot;

    for (const MountCase& mount : AllMounts)
    {
        CAPTURE(mount.name);

        hero.Helper.Type = static_cast<short>(mount.helperModel);
        hero.SafeZone = false;

        // SkillCast: UseSkillWarrior (Twisting Slash, Deathstab, Rush, Cyclone)
        for (const ActionSkillType warriorSkill :
             {AT_SKILL_TWISTING_SLASH, AT_SKILL_DEATHSTAB, AT_SKILL_RUSH, AT_SKILL_CYCLONE})
        {
            CharacterAttribute->Skill[0] = warriorSkill;
            fx.ResetAction(hero);
            GameLogic::Combat::UseSkillWarrior(&hero, &hero.Object);
            CHECK(hero.Object.CurrentAction == mount.expectedGenericPose);
        }

        // SkillCast: UseSkillWizard (Death Cannon)
        CharacterAttribute->Skill[0] = AT_SKILL_DEATH_CANNON;
        fx.ResetAction(hero);
        hero.Weapon[0].Type = MODEL_SKULL_STAFF;
        GameLogic::Combat::UseSkillWizard(&hero, &hero.Object);
        hero.Weapon[0].Type = -1;
        CHECK(hero.Object.CurrentAction == mount.expectedGenericPose);

        // Other players via MasterActiveSkillCast, HnmoSkillCast, and WSclient
        other.Helper.Type = static_cast<short>(mount.helperModel);
        other.SafeZone = false;
        other.Class = CLASS_RAGEFIGHTER;

        fx.ResetAction(other);
        GameLogic::Combat::ShowMasterActiveSkill(&other, &fx.characters[TargetSlot], AT_SKILL_BLOOD_HOWLING, TileX,
                                                 TileY);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        GameLogic::Combat::ShowMasterActiveSkill(&other, &fx.characters[TargetSlot], AT_SKILL_BLOOD_STORM, TileX,
                                                 TileY);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        GameLogic::Combat::ShowHnmoSkill(&other, &fx.characters[TargetSlot], 700, TileX, TileY); // Wheel
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        GameLogic::Combat::ShowHnmoSkill(&other, &fx.characters[TargetSlot], 727, TileX, TileY); // Roar
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendMagicContinuePacket(AT_SKILL_TWISTING_SLASH, OtherKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendMagicContinuePacket(AT_SKILL_FIRE_SLASH, OtherKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendMagicContinuePacket(AT_SKILL_HELL_FIRE, OtherKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendMagicPacket(AT_SKILL_SWELL_LIFE, OtherKeyVal, OtherKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendMagicPacket(AT_SKILL_EXPANSION_OF_WIZARDRY, OtherKeyVal, OtherKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        // Rage Fighter skills via SetRageSkillAni + WSclient
        for (const int rfSkill : {AT_SKILL_KILLING_BLOW, AT_SKILL_BEAST_UPPERCUT, AT_SKILL_CHAIN_DRIVE,
                                  AT_SKILL_DARKSIDE, AT_SKILL_DRAGON_ROAR, AT_SKILL_DRAGON_KICK})
        {
            CAPTURE(rfSkill);
            fx.ResetAction(other);
            CHECK(g_CMonkSystem.SetRageSkillAni(rfSkill, &other));
            CHECK(other.Object.CurrentAction == mount.expectedGenericPose);
        }

        fx.ResetAction(other);
        fx.SendMagicPacket(AT_SKILL_KILLING_BLOW, OtherKeyVal, TargetKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendMagicPacket(AT_SKILL_OCCUPY, OtherKeyVal, TargetKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendMagicContinuePacket(AT_SKILL_DRAGON_ROAR, OtherKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendStraightAttackPacket(AT_SKILL_CHAIN_DRIVE, OtherKeyVal, TargetKeyVal);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);

        fx.ResetAction(other);
        fx.SendActionPacket(OtherKeyVal, AT_RAGEBUFF_1);
        CHECK(other.Object.CurrentAction == mount.expectedGenericPose);
    }
}

TEST_CASE("Rage Fighter hits hang on the skill and never on the shown pose [gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& hero = *Hero;
    hero.Class = CLASS_RAGEFIGHTER;
    hero.SafeZone = false;
    g_MovementSkill.m_bMagic = TRUE;
    g_MovementSkill.m_iSkill = 0;
    g_MovementSkill.m_iTarget = TargetSlot;

    // 1. Mounted poses (97/68/69/86/155) must NEVER drop Chain Drive / Beast Uppercut / Dragon Kick hits.
    for (const int pose : {97, 68, 69, 86, 155})
    {
        CAPTURE(pose);
        hero.Skill = AT_SKILL_CHAIN_DRIVE;
        CharacterAttribute->Skill[0] = AT_SKILL_CHAIN_DRIVE;
        hero.Object.CurrentAction = pose;
        g_CMonkSystem.InitConsecutiveState(3.0f, 12.0f);

        hero.Object.AnimationFrame = 3.5f;
        CHECK(GameLogic::Combat::UseSkillRagePosition(&hero));

        hero.Object.AnimationFrame = 12.5f;
        CHECK(GameLogic::Combat::UseSkillRagePosition(&hero));
    }

    // 2. Mounted poses must NEVER drop Dark Side hits.
    for (const int pose : {97, 68, 69, 86, 155})
    {
        CAPTURE(pose);
        g_CMonkSystem.InitDarksideTarget();
        WORD targets[DARKSIDE_TARGET_MAX] = {static_cast<WORD>(TargetKeyVal), NUMOFMON, NUMOFMON, NUMOFMON, NUMOFMON};
        g_CMonkSystem.SetDarksideTargetIndex(targets, AT_SKILL_DARKSIDE);

        hero.Skill = AT_SKILL_DARKSIDE;
        CharacterAttribute->Skill[0] = AT_SKILL_DARKSIDE;
        hero.Object.CurrentAction = pose;
        hero.AttackTime = 20;

        CHECK(GameLogic::Combat::UseSkillRagePosition(&hero));
        CHECK(hero.AttackTime == 1);
    }

    // 3. Converse: on-foot RF pose (PLAYER_SKILL_GIANTSWING) with a non-RF skill must NOT fire RF hits.
    hero.Skill = AT_SKILL_TWISTING_SLASH;
    CharacterAttribute->Skill[0] = AT_SKILL_TWISTING_SLASH;
    hero.Object.CurrentAction = PLAYER_SKILL_GIANTSWING;
    g_CMonkSystem.InitConsecutiveState(3.0f, 12.0f);
    hero.Object.AnimationFrame = 3.5f;
    CHECK_FALSE(GameLogic::Combat::UseSkillRagePosition(&hero));

    // 4. SendAttackPacket second-hit facing freeze hangs on Chain Drive skill, not PLAYER_SKILL_GIANTSWING pose.
    hero.Object.CurrentAction = PLAYER_FENRIR_ATTACK_MAGIC;
    hero.Object.Angle[2] = 42.f;
    g_CMonkSystem.InitConsecutiveState(3.0f, 12.0f);
    REQUIRE(g_CMonkSystem.IsConsecutiveAtt(3.5f));
    REQUIRE(g_CMonkSystem.IsConsecutiveAtt(12.5f)); // m_btAttState == FRAME_SECONDATT
    CHECK(g_CMonkSystem.SendAttackPacket(&hero, TargetSlot, AT_SKILL_CHAIN_DRIVE));
    CHECK(hero.Object.Angle[2] == doctest::Approx(42.f));
}

TEST_CASE("Impale uses 68 on Uniria, 69 on Dinorant, 86 on Dark Horse, and 99 on Fenrir "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& hero = *Hero;
    CHARACTER& other = fx.Other();

    g_MovementSkill.m_bMagic = TRUE;
    g_MovementSkill.m_iSkill = 0;
    g_MovementSkill.m_iTarget = TargetSlot;
    CharacterAttribute->Skill[0] = AT_SKILL_IMPALE;

    struct ImpaleExpectation
    {
        int helperModel;
        int expectedAction;
        const char* name;
    };
    const std::array<ImpaleExpectation, 4> cases = {{
        {MODEL_HORN_OF_FENRIR, PLAYER_FENRIR_ATTACK_SPEAR, "Fenrir"},
        {MODEL_HORN_OF_UNIRIA, 68, "Uniria"},
        {MODEL_HORN_OF_DINORANT, 69, "Dinorant"},
        {MODEL_DARK_HORSE_ITEM, 86, "Dark Horse"},
    }};

    for (const ImpaleExpectation& entry : cases)
    {
        CAPTURE(entry.name);
        hero.Helper.Type = static_cast<short>(entry.helperModel);
        hero.SafeZone = false;
        fx.ResetAction(hero);
        GameLogic::Combat::UseSkillWarrior(&hero, &hero.Object);
        CHECK(hero.Object.CurrentAction == entry.expectedAction);

        other.Helper.Type = static_cast<short>(entry.helperModel);
        other.SafeZone = false;
        fx.ResetAction(other);
        fx.SendMagicPacket(AT_SKILL_IMPALE, OtherKeyVal, TargetKeyVal);
        CHECK(other.Object.CurrentAction == entry.expectedAction);

        fx.ResetAction(other);
        fx.SendMagicContinuePacket(AT_SKILL_IMPALE, OtherKeyVal);
        CHECK(other.Object.CurrentAction == entry.expectedAction);
    }

    hero.Helper.Type = MODEL_HORN_OF_UNIRIA;
    hero.SafeZone = true;
    fx.ResetAction(hero);
    GameLogic::Combat::UseSkillWarrior(&hero, &hero.Object);
    CHECK(hero.Object.CurrentAction == PLAYER_ATTACK_SKILL_SPEAR);
}

TEST_CASE("Rage Fighter party buffs alternate AT_RAGEBUFF_1 and AT_RAGEBUFF_2 while mounted "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& hero = *Hero;
    hero.Class = CLASS_RAGEFIGHTER;
    g_MovementSkill.m_bMagic = TRUE;
    g_MovementSkill.m_iSkill = 0;
    g_MovementSkill.m_iTarget = TargetSlot;
    CharacterAttribute->Skill[0] = AT_SKILL_ATT_UP_OURFORCES;

    Random::Seed(12345u);
    for (const MountCase& mount : AllMounts)
    {
        CAPTURE(mount.name);
        hero.Helper.Type = static_cast<short>(mount.helperModel);
        hero.SafeZone = false;
        hero.LastRageBuffFootAction = 0;

        int buff1Count = 0;
        int buff2Count = 0;
        for (int attempt = 0; attempt < 24; ++attempt)
        {
            fx.ResetAction(hero);
            GameLogic::Combat::UseSkillRagefighter(&hero, &hero.Object);
            CHECK(hero.Object.CurrentAction == mount.expectedGenericPose);

            const BYTE serverAnim = GameLogic::Combat::RageBuffAnimationAction(&hero);
            if (serverAnim == AT_RAGEBUFF_1)
            {
                ++buff1Count;
            }
            else if (serverAnim == AT_RAGEBUFF_2)
            {
                ++buff2Count;
            }
            // ReceiveMagic for Hero must also complete safely without falling back to AT_RAGEBUFF_2 only.
            fx.SendMagicPacket(AT_SKILL_ATT_UP_OURFORCES, HeroKeyVal, HeroKeyVal);
        }

        CHECK(buff1Count > 0);
        CHECK(buff2Count > 0);
    }

    hero.LastRageBuffFootAction = PLAYER_SKILL_ATT_UP_OURFORCES;
    CreateCharacterPointer(&hero, MODEL_PLAYER, TileX, TileY, 0.f);
    CHECK(hero.LastRageBuffFootAction == 0);
}

TEST_CASE("SkillPose advances past seven-key mount clips and clears on walk or death "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& other = fx.Other();
    other.Class = CLASS_RAGEFIGHTER;
    other.SafeZone = false;

    struct PoseMountCase
    {
        int helperModel;
        int shownAction;
        int expectedStandAction;
        int onFootAction;
        int onFootKeys;
        const char* name;
    };
    const std::array<PoseMountCase, 5> cases = {{
        {MODEL_HORN_OF_FENRIR, 97, PLAYER_RAGE_FENRIR_STAND, PLAYER_SKILL_DRAGONKICK, 19, "Fenrir DragonKick"},
        {MODEL_HORN_OF_UNIRIA, 68, PLAYER_STOP_RIDE, PLAYER_SKILL_GIANTSWING, 15, "Uniria ChainDrive"},
        {MODEL_HORN_OF_DINORANT, 69, PLAYER_STOP_RIDE, PLAYER_SKILL_DRAGONLORE, 15, "Dinorant DragonRoar"},
        {MODEL_DARK_HORSE_ITEM, 86, PLAYER_STOP_RIDE_HORSE, PLAYER_SKILL_FLAMESTRIKE, 14, "DarkHorse FlameStrike"},
        {MODEL_HORN_OF_UNIRIA, 155, PLAYER_STOP_RIDE, PLAYER_SKILL_HAND1, 12, "Uniria Magic 155"},
    }};

    for (const PoseMountCase& tc : cases)
    {
        CAPTURE(tc.name);
        Models[MODEL_PLAYER].Actions[tc.shownAction].NumAnimationKeys = 7;
        Models[MODEL_PLAYER].Actions[tc.shownAction].PlaySpeed = 1.0f;
        Models[MODEL_PLAYER].Actions[tc.shownAction].Loop = false;
        Models[MODEL_PLAYER].Actions[tc.onFootAction].NumAnimationKeys = static_cast<short>(tc.onFootKeys);
        Models[MODEL_PLAYER].Actions[tc.onFootAction].PlaySpeed = 1.0f;
        Models[MODEL_PLAYER].Actions[tc.onFootAction].Loop = false;

        other.Helper.Type = static_cast<short>(tc.helperModel);
        other.Weapon[0].Type = -1;
        other.Weapon[1].Type = -1;
        other.Dead = 0;
        fx.ResetAction(other);

        if (tc.shownAction == 155)
        {
            SetPlayerMagic(&other);
        }
        else
        {
            GameLogic::Combat::SetRiderAwareAction(&other, tc.onFootAction);
        }

        CHECK(other.Object.CurrentAction == tc.shownAction);
        REQUIRE(other.Object.SkillPose.Active);
        CHECK(other.Object.SkillPose.ShownAction == tc.shownAction);
        CHECK(Engine::Object::EffectiveSkillFrame(&other.Object) == doctest::Approx(0.0f));

        // Apply deterministic key counts/speeds after SetPlayerMagic (whose SetAttackSpeed overrides PlaySpeed).
        Models[MODEL_PLAYER].Actions[tc.shownAction].NumAnimationKeys = 7;
        Models[MODEL_PLAYER].Actions[tc.shownAction].PlaySpeed = 1.0f;
        Models[MODEL_PLAYER].Actions[tc.shownAction].Loop = false;
        Models[MODEL_PLAYER].Actions[other.Object.SkillPose.Action].NumAnimationKeys = static_cast<short>(tc.onFootKeys);
        Models[MODEL_PLAYER].Actions[other.Object.SkillPose.Action].PlaySpeed = 1.0f;
        Models[MODEL_PLAYER].Actions[other.Object.SkillPose.Action].Loop = false;

        // After 7 ticks the 7-key seated clip finishes and transitions to mounted stand,
        // while SkillPose keeps advancing through the full on-foot key count.
        for (int tick = 0; tick < 7; ++tick)
        {
            if (!CharacterAnimation(&other, &other.Object))
            {
                SetPlayerStop(&other);
            }
        }

        CHECK(other.Object.CurrentAction == tc.expectedStandAction);
        CHECK(other.Object.SkillPose.Active);
        CHECK(Engine::Object::EffectiveSkillFrame(&other.Object) == doctest::Approx(7.0f));

        for (int tick = 7; tick < tc.onFootKeys - 1; ++tick)
        {
            CHECK(CharacterAnimation(&other, &other.Object));
            CHECK(other.Object.CurrentAction == tc.expectedStandAction);
            CHECK(other.Object.SkillPose.Active);
        }
        CHECK(Engine::Object::EffectiveSkillFrame(&other.Object) ==
              doctest::Approx(static_cast<float>(tc.onFootKeys - 1)));

        // One final tick completes the on-foot clip and clears SkillPose.
        CharacterAnimation(&other, &other.Object);
        CHECK_FALSE(other.Object.SkillPose.Active);
    }

    // Walking cancels SkillPose immediately via SetAction.
    other.Helper.Type = MODEL_HORN_OF_FENRIR;
    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_GIANTSWING);
    REQUIRE(other.Object.SkillPose.Active);
    SetAction(&other.Object, PLAYER_FENRIR_RUN);
    CHECK_FALSE(other.Object.SkillPose.Active);

    // Death clears SkillPose in CharacterAnimation.
    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_GIANTSWING);
    REQUIRE(other.Object.SkillPose.Active);
    other.Dead = 1.0f;
    CharacterAnimation(&other, &other.Object);
    CHECK_FALSE(other.Object.SkillPose.Active);
    other.Dead = 0.0f;

    // Viewport slot reuse (CreateCharacterPointer) clears SkillPose.
    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_GIANTSWING);
    REQUIRE(other.Object.SkillPose.Active);
    CreateCharacterPointer(&other, MODEL_PLAYER, TileX, TileY, 0.f);
    CHECK_FALSE(other.Object.SkillPose.Active);
}

TEST_CASE("Mounted effect and state gates follow SkillPose on-foot action and frame "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& other = fx.Other();
    other.Class = CLASS_SUMMONER;
    other.Helper.Type = MODEL_DARK_HORSE_ITEM;
    other.SafeZone = false;

    // Summoner Lightning Orb on Dark Horse keeps visual action 86 while EffectiveSkillAction sees LIGHTNING_ORB.
    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_LIGHTNING_ORB, PLAYER_SKILL_LIGHTNING_ORB_FENRIR,
                                           PLAYER_SKILL_LIGHTNING_ORB_UNI, PLAYER_SKILL_LIGHTNING_ORB_DINO);
    CHECK(other.Object.CurrentAction == 86);
    CHECK(Engine::Object::EffectiveSkillAction(&other.Object) == PLAYER_SKILL_LIGHTNING_ORB);

    // Flame Strike, Power Slash, Dark Side, RF Buffs preserve their on-foot skill identity cleanly.
    other.Class = CLASS_RAGEFIGHTER;
    other.Helper.Type = MODEL_HORN_OF_FENRIR;
    for (const int footAction : {PLAYER_SKILL_FLAMESTRIKE, PLAYER_ATTACK_TWO_HAND_SWORD_TWO,
                                 PLAYER_SKILL_DARKSIDE_READY, PLAYER_SKILL_DARKSIDE_ATTACK,
                                 PLAYER_SKILL_ATT_UP_OURFORCES, PLAYER_SKILL_HP_UP_OURFORCES})
    {
        CAPTURE(footAction);
        fx.ResetAction(other);
        GameLogic::Combat::SetRiderAwareAction(&other, footAction);
        CHECK(other.Object.CurrentAction == 97);
        CHECK(Engine::Object::EffectiveSkillAction(&other.Object) == footAction);
    }

    // CreateTeleportEnd advances both AnimationFrame and SkillPose.AnimationFrame to 5.f.
    fx.ResetAction(other);
    CreateTeleportEnd(&other.Object, &other);
    CHECK(other.Object.CurrentAction == 97);
    CHECK(other.Object.AnimationFrame == doctest::Approx(5.0f));
    CHECK(Engine::Object::EffectiveSkillAction(&other.Object) == PLAYER_SKILL_TELEPORT);
    CHECK(Engine::Object::EffectiveSkillFrame(&other.Object) == doctest::Approx(5.0f));

    // Dragon Kick and Dragon Roar effect move handlers stay alive past key 7 while mounted on Fenrir stand,
    // and retire once SkillPose completes.
    Models[MODEL_PLAYER].Actions[PLAYER_SKILL_DRAGONKICK].NumAnimationKeys = 19;
    Models[MODEL_PLAYER].Actions[PLAYER_SKILL_DRAGONLORE].NumAnimationKeys = 15;
    other.Object.m_sTargetIndex = -1;

    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_DRAGONKICK);
    SetAction(&other.Object, PLAYER_FENRIR_STAND);
    other.Object.SkillPose.AnimationFrame = 9.0f;

    OBJECT kickDummy{};
    kickDummy.Live = true;
    kickDummy.Type = MODEL_DRAGON_KICK_DUMMY;
    kickDummy.Owner = &other.Object;
    kickDummy.LifeTime = 100.0f;
    Render::Effects::Behaviors::Move_MODEL_DRAGON_KICK_DUMMY(&kickDummy, 0, 1.0f);
    CHECK(kickDummy.Live);

    Engine::Object::ClearSkillPose(&other.Object);
    Render::Effects::Behaviors::Move_MODEL_DRAGON_KICK_DUMMY(&kickDummy, 0, 1.0f);
    CHECK_FALSE(kickDummy.Live);

    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_DRAGONLORE);
    SetAction(&other.Object, PLAYER_FENRIR_STAND);
    other.Object.SkillPose.AnimationFrame = 6.0f;

    OBJECT lavaFx{};
    lavaFx.Live = true;
    lavaFx.Type = BITMAP_LAVA;
    lavaFx.Owner = &other.Object;
    lavaFx.LifeTime = 120.0f;
    lavaFx.Velocity = 0.3f;
    lavaFx.Scale = 1.0f;
    Render::Effects::Behaviors::Move_BITMAP_LAVA(&lavaFx, 0, 1.0f);
    CHECK(lavaFx.Live);
    // Shockwave gates (> 5.0f) read SkillPose.AnimationFrame even while visual CurrentAction is stand (frame 0):
    // both >100 (-> 95) and >80 (-> 80) fire cleanly on this frame.
    CHECK(lavaFx.LifeTime == doctest::Approx(80.0f));

    Engine::Object::ClearSkillPose(&other.Object);
    Render::Effects::Behaviors::Move_BITMAP_LAVA(&lavaFx, 0, 1.0f);
    CHECK_FALSE(lavaFx.Live);

    // Move_BITMAP_SWORDEFF (Chain Drive) stays alive and fires > 6 shockwave while on mounted stand past key 7.
    Models[MODEL_PLAYER].Actions[PLAYER_SKILL_GIANTSWING].NumAnimationKeys = 15;
    fx.ResetAction(other);
    other.Object.m_sTargetIndex = TargetSlot;
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_GIANTSWING);
    SetAction(&other.Object, PLAYER_FENRIR_STAND);
    other.Object.SkillPose.AnimationFrame = 9.0f;

    OBJECT swordEff{};
    swordEff.Live = true;
    swordEff.Type = BITMAP_SWORDEFF;
    swordEff.Owner = &other.Object;
    swordEff.LifeTime = 100.0f;
    Render::Effects::Behaviors::Move_BITMAP_SWORDEFF(&swordEff, 0, 1.0f);
    CHECK(swordEff.Live);
    CHECK(swordEff.LifeTime == doctest::Approx(45.0f));
    other.Object.m_sTargetIndex = -1;

    Engine::Object::ClearSkillPose(&other.Object);
    Render::Effects::Behaviors::Move_BITMAP_SWORDEFF(&swordEff, 0, 1.0f);
    CHECK_FALSE(swordEff.Live);

    // Move_MODEL_EFFECT_FLAME_STRIKE tracks SkillPose across frames 5..13 while seated/standing on mount.
    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_FLAMESTRIKE);
    SetAction(&other.Object, PLAYER_FENRIR_STAND);
    other.Object.SkillPose.AnimationFrame = 8.0f;

    OBJECT flameFx{};
    flameFx.Live = true;
    flameFx.SubType = 0;
    flameFx.AI = 0;
    flameFx.Alpha = 1.0f;
    flameFx.LifeTime = 30.0f;
    flameFx.Velocity = 0.5f;
    flameFx.Type = MODEL_EFFECT_FLAME_STRIKE;
    flameFx.Owner = &other.Object;
    Render::Effects::Behaviors::Move_MODEL_EFFECT_FLAME_STRIKE(&flameFx, 0, 1.0f);
    CHECK(flameFx.AI == 0);
    CHECK(flameFx.AnimationFrame == doctest::Approx(8.0f));
    CHECK(Models[MODEL_PLAYER].CurrentAction == PLAYER_SKILL_FLAMESTRIKE);

    other.Object.SkillPose.AnimationFrame = 14.0f;
    Render::Effects::Behaviors::Move_MODEL_EFFECT_FLAME_STRIKE(&flameFx, 0, 1.0f);
    CHECK(flameFx.AI == 1);

    // CreateWeaponBlur emits a weapon trail from SkillPose and restores Models[MODEL_PLAYER].CurrentAction.
    for (auto& blur : Render::Effects::g_blurs)
    {
        if (blur.Owner == &other)
        {
            blur.Live = false;
        }
    }
    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_BLOW_OF_DESTRUCTION);
    SetAction(&other.Object, PLAYER_FENRIR_STAND);
    other.Object.SkillPose.AnimationFrame = 5.0f;
    other.Weapon[0].Type = MODEL_LIGHTING_SWORD;
    other.Weapon[0].LinkBone = 0;
    other.Weapon[0].Level = 7;
    Models[MODEL_PLAYER].CurrentAction = PLAYER_FENRIR_STAND;
    CreateWeaponBlur(&other, &other.Object, &Models[MODEL_PLAYER]);
    CHECK(Models[MODEL_PLAYER].CurrentAction == PLAYER_FENRIR_STAND);
    const bool emittedMountedBlur = std::any_of(
        Render::Effects::g_blurs.begin(), Render::Effects::g_blurs.end(),
        [&other](const Render::Effects::Blur& blur) { return blur.Live && blur.Owner == &other; });
    CHECK(emittedMountedBlur);

    // MoveHero walk-lock blocks ground movement while SkillPose holds an active skill, even when CurrentAction is stand.
    CHARACTER& hero = *Hero;
    hero.Helper.Type = MODEL_HORN_OF_FENRIR;
    hero.SafeZone = false;
    fx.ResetAction(hero);
    GameLogic::Combat::SetRiderAwareAction(&hero, PLAYER_SKILL_GIANTSWING);
    SetAction(&hero.Object, PLAYER_FENRIR_STAND);
    hero.Object.SkillPose.AnimationFrame = 9.0f;
    CHECK_FALSE(CanStartHeroGroundMove(&hero.Object));
    Engine::Object::ClearSkillPose(&hero.Object);
    CHECK(CanStartHeroGroundMove(&hero.Object));
}

TEST_CASE("SetPlayerShock suppresses Fenrir flinch during mounted Rage Fighter and Nova skills "
          "[gamelogic][combat][rider]")
{
    RiderSaddleFixture fx;
    CHARACTER& other = fx.Other();
    other.Class = CLASS_RAGEFIGHTER;
    other.Helper.Type = MODEL_HORN_OF_FENRIR;
    other.SafeZone = false;
    other.Dead = 0;

    for (const int shieldedSkill : {PLAYER_ATTACK_SKILL_FURY_STRIKE, PLAYER_SKILL_VITALITY,
                                    PLAYER_SKILL_HELL_BEGIN, PLAYER_SKILL_ATT_UP_OURFORCES,
                                    PLAYER_SKILL_HP_UP_OURFORCES, PLAYER_SKILL_GIANTSWING,
                                    PLAYER_SKILL_DRAGONLORE})
    {
        CAPTURE(shieldedSkill);
        fx.ResetAction(other);
        GameLogic::Combat::SetRiderAwareAction(&other, shieldedSkill);
        REQUIRE(other.Object.CurrentAction == 97);
        REQUIRE(other.Object.SkillPose.Active);

        SetPlayerShock(&other, 50);
        CHECK(other.Object.CurrentAction == 97);
        CHECK(other.Object.SkillPose.Active);
    }

    // Outside those protected skills, Fenrir shock still plays normally and clears any unrelated SkillPose.
    fx.ResetAction(other);
    GameLogic::Combat::SetRiderAwareAction(&other, PLAYER_SKILL_FLAMESTRIKE);
    SetPlayerShock(&other, 50);
    CHECK(other.Object.CurrentAction != 97);
    CHECK_FALSE(other.Object.SkillPose.Active);
}
