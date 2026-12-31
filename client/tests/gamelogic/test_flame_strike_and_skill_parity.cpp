// Regression tests for MG Flame Strike (236 / 492 / 494) casting, walking, late 0x1E VFX,
// and sibling S6.3 / S9 / Rank 6-9 Master skill parity fixes.

#include "stdafx.h"
#include "doctest.h"

#include "Character/CharacterManager.h"
#include "Core/Globals/_enum.h"
#include "Data/GameData/ItemData/ItemDatabase.h"
#include "Data/GameData/ItemData/ItemDefinition.h"
#include "Data/GameData/ItemData/ItemModelSlots.h"
#include "Data/GameData/ItemData/ItemType.h"
#include "Engine/AI/ZzzAI.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInfomation.h"
#include "Engine/Object/ZzzInterface.h"
#include "GameLogic/Combat/ClassAttack.h"
#include "GameLogic/Combat/SkillCast.h"
#include "GameLogic/Combat/SkillExecution.h"
#include "GameLogic/Items/ItemAddOptioninfo.h"
#include "GameLogic/Pets/w_PetProcess.h"
#include "GameLogic/Skills/SkillManager.h"
#include "GameLogic/Social/MonkSystem.h"
#include "Network/Server/WSclient.h"
#include "Render/Effects/Behaviors/MoveHandlers.h"
#include "Render/Effects/ZzzEffect.h"
#include "Render/Models/ZzzBMD.h"
#include "Render/Sprites/GpuUploadSkip.h"
#include "Render/Terrain/ZzzLodTerrain.h"
#include "Scenes/SceneCore.h"
#include "UI/Core/UIManager.h"
#include "UI/Core/WindowSystem.h"
#include "UI/Inventory/UIJewelHarmony.h"
#include "UI/MuHelper/MuHelperSkillPicker.h"
#include "UI/Options/OptionWindow.h"
#include "World/MapInfra/MapManager.h"
#include "World/MapInfra/w_MapProcess.h"

#include <algorithm>
#include <array>
#include <filesystem>
#include <memory>
#include <string>
#include <vector>

extern std::wstring g_strSelectedML;

bool AttackStage(CHARACTER* c, OBJECT* o);
void MoveCharacter(CHARACTER* c, OBJECT* o);
BOOL ReceiveMagic(const BYTE* ReceiveBuffer, int Size, BOOL bEncrypted);
BOOL ReceiveMagicContinue(const BYTE* ReceiveBuffer, int Size, BOOL bEncrypted);

extern int HeroIndex;
extern int AttackPlayer;
extern int SelectedCharacter;
extern MovementSkill g_MovementSkill;
extern int TargetX;
extern int TargetY;
extern int g_iLimitAttackTime;
extern OBJECT Effects[];

namespace
{
constexpr int HeroSlot = 0;
constexpr int OtherSlot = 1;
constexpr int TargetSlot = 2;
constexpr int HeroKeyVal = 0x0400;
constexpr int OtherKeyVal = 0x0401;
constexpr int TargetKeyVal = 0x0402;
constexpr int TileX = 120;
constexpr int TileY = 120;

struct SkillParityFixture
{
    std::unique_ptr<CHARACTER[]> characters = std::make_unique<CHARACTER[]>(MAX_CHARACTERS_CLIENT + 1);
    std::unique_ptr<BMD[]> models = std::make_unique<BMD[]>(MAX_MODELS);
    std::unique_ptr<CHARACTER_MACHINE> machine = std::make_unique<CHARACTER_MACHINE>();
    std::vector<ITEM_ATTRIBUTE> itemAttributes = std::vector<ITEM_ATTRIBUTE>(MAX_ITEM);
    std::array<SKILL_ATTRIBUTE, MAX_SKILLS> attributes{};
    std::vector<Data::Items::ItemDefinition> previousItems;
    std::vector<int> clearedTerrainIndices;
    std::vector<WORD> previousTerrainWalls;

    CHARACTER_MACHINE* previousMachine = CharacterMachine;
    CHARACTER_ATTRIBUTE* previousAttribute = CharacterAttribute;
    CHARACTER* previousCharacters = CharactersClient;
    CHARACTER* previousHero = Hero;
    BMD* previousModels = Models;
    ITEM_ATTRIBUTE* previousItemAttributes = ItemAttribute;
    SKILL_ATTRIBUTE* previousSkillAttributes = SkillAttribute;
    JewelHarmonyInfo* previousHarmony = g_pUIJewelHarmonyinfo;
    ItemAddOptioninfo* previousAddOption = g_pItemAddOptioninfo;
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
    PetProcessPtr previousPetProcess = g_petProcess;
    int previousAttackLimit = g_iLimitAttackTime;
    std::wstring previousLanguage = g_strSelectedML;
    std::filesystem::path previousDirectory = std::filesystem::current_path();

    SkillParityFixture()
    {
        for (const Data::Items::ItemDefinition& slot : g_ItemDatabase.GetAllSlots())
        {
            if (slot.Exists())
            {
                previousItems.push_back(slot);
            }
        }
        InstallTestItems();

        std::filesystem::current_path(MU_BIN_DIR);
        REQUIRE(std::filesystem::is_regular_file("Data/Local/Eng/Slide_Eng.bmd"));
        g_strSelectedML = L"Eng";
        FPS_ANIMATION_FACTOR = 1.f;
        SceneFlag = MAIN_SCENE;
        gMapManager.WorldActive = WD_0LORENCIA;
        g_MapProcess = MapProcess::Make();
        if (!g_petProcess)
        {
            g_petProcess = PetProcess::Make();
        }
        Render::Sprites::SetGpuUploadsSkipped(true);
        REQUIRE(g_pNewUISystem->Create());
        REQUIRE(g_pNewUISystem->LoadMainSceneInterface());
        g_pOption->SetAutoAttack(false);
        CharactersClient = characters.get();
        Models = models.get();

        Models[MODEL_PLAYER].Actions = new Action_t[MAX_PLAYER_ACTION]{};
        Models[MODEL_PLAYER].NumActions = MAX_PLAYER_ACTION;
        for (int i = 0; i < MAX_PLAYER_ACTION; ++i)
        {
            Models[MODEL_PLAYER].Actions[i].NumAnimationKeys = 24;
            Models[MODEL_PLAYER].Actions[i].PlaySpeed = 0.5f;
        }
        Models[MODEL_PLAYER].Actions[PLAYER_SKILL_FLAMESTRIKE].NumAnimationKeys = 14;
        Models[MODEL_PLAYER].Actions[PLAYER_SKILL_FLAMESTRIKE].PlaySpeed = 0.69f;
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

        Models[MODEL_PHOENIX_SHOT].Actions = new Action_t[1]{};
        Models[MODEL_PHOENIX_SHOT].NumActions = 1;
        Models[MODEL_PHOENIX_SHOT].Actions[0].NumAnimationKeys = 20;

        CharacterMachine = machine.get();
        CharacterAttribute = &machine->Character;
        machine->Init();
        ItemAttribute = itemAttributes.data();
        SkillAttribute = attributes.data();
        g_pUIJewelHarmonyinfo = JewelHarmonyInfo::MakeInfo();
        g_pItemAddOptioninfo = ItemAddOptioninfo::MakeInfo();
        CharacterAttribute->Level = 400;
        CharacterAttribute->Strength = 1000;
        CharacterAttribute->Dexterity = 1000;
        CharacterAttribute->Vitality = 1000;
        CharacterAttribute->Energy = 1000;
        CharacterAttribute->Charisma = 1000;
        CharacterAttribute->Mana = 5000;
        CharacterAttribute->SkillMana = 5000;
        CharacterAttribute->AttackSpeed = 50;
        CharacterAttribute->MagicSpeed = 50;

        // Provide reasonable distances and mana costs for the skills tested here.
        for (auto& attr : attributes)
        {
            attr.Mana = 10;
            attr.AbilityGuage = 0;
            attr.Distance = 3;
            attr.Delay = 0;
        }
        attributes[AT_SKILL_PENETRATION].Distance = 6;
        attributes[AT_SKILL_PENETRATION_STR].Distance = 6;
        attributes[AT_SKILL_PHOENIX_SHOT].Distance = 6;

        HeroIndex = HeroSlot;
        HeroKey = HeroKeyVal;
        Hero = &characters[HeroSlot];
        SelectedCharacter = TargetSlot;
        TargetX = TileX + 1;
        TargetY = TileY;
        g_MovementSkill = {};

        for (int slot = HeroSlot; slot <= TargetSlot; ++slot)
        {
            CHARACTER& ch = characters[slot];
            ch.Key = static_cast<short>(HeroKeyVal + slot);
            ch.Object.Live = true;
            ch.Object.Visible = true;
            ch.Object.Kind = (slot == TargetSlot) ? KIND_MONSTER : KIND_PLAYER;
            ch.Object.Type = (slot == TargetSlot) ? MODEL_PLAYER : MODEL_PLAYER;
            ch.Object.CurrentAction = PLAYER_STOP_MALE;
            ch.Object.OwnsBoneTransform = true;
            ch.Object.BoneTransform = new vec34_t[MAX_BONES]{};
            const int tx = (slot == TargetSlot) ? (TileX + 1) : TileX;
            ch.PositionX = tx;
            ch.PositionY = TileY;
            ch.TargetX = tx;
            ch.TargetY = TileY;
            ch.Object.Position[0] = (tx + 0.5f) * TERRAIN_SCALE;
            ch.Object.Position[1] = (TileY + 0.5f) * TERRAIN_SCALE;
            ch.TargetPosition[0] = (TileX + 1.5f) * TERRAIN_SCALE;
            ch.TargetPosition[1] = (TileY + 0.5f) * TERRAIN_SCALE;
            ch.Helper.Type = -1;
            ch.SafeZone = false;
            ch.Dead = 0;
            ch.Weapon[0].Type = -1;
            ch.Weapon[1].Type = -1;
            ch.Wing.Type = -1;
            ch.m_iDeleteTime = -128;
        }

        for (int i = 0; i < MAX_EFFECTS; ++i)
        {
            Effects[i].Live = false;
        }

        ClearWalkArea(TileX, TileY, 12);
        InitPath();
        CharacterMachine->Equipment[EQUIPMENT_HELPER].Type = -1;
        CharacterMachine->Equipment[EQUIPMENT_RING_LEFT].Type = -1;
        CharacterMachine->Equipment[EQUIPMENT_RING_RIGHT].Type = -1;
        CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT].Type = static_cast<short>(ITEM_SWORD + 0);
        CharacterMachine->Equipment[EQUIPMENT_WEAPON_LEFT].Type = -1;

        g_CMonkSystem.InitConsecutiveState();
        g_CMonkSystem.InitEffectOnce();
        g_CMonkSystem.InitDarksideTarget();
        gSkillManager.InvalidateSkillAttributeRequirementsCache();
    }

    ~SkillParityFixture()
    {
        for (int i = 0; i < MAX_EFFECTS; ++i)
        {
            Effects[i].Live = false;
        }

        g_CMonkSystem.InitConsecutiveState();
        g_CMonkSystem.InitEffectOnce();
        g_CMonkSystem.InitDarksideTarget();

        g_pNewUISystem->Release();
        delete g_pUIJewelHarmonyinfo;
        delete g_pItemAddOptioninfo;
        g_pUIJewelHarmonyinfo = previousHarmony;
        g_pItemAddOptioninfo = previousAddOption;
        ItemAttribute = previousItemAttributes;
        g_petProcess = previousPetProcess;
        Render::Sprites::SetGpuUploadsSkipped(false);
        g_strSelectedML = previousLanguage;
        std::filesystem::current_path(previousDirectory);

        for (int slot = HeroSlot; slot <= TargetSlot; ++slot)
        {
            delete[] characters[slot].Object.BoneTransform;
            characters[slot].Object.BoneTransform = nullptr;
            characters[slot].Object.OwnsBoneTransform = false;
        }

        for (std::size_t i = 0; i < clearedTerrainIndices.size(); ++i)
        {
            TerrainWall[clearedTerrainIndices[i]] = previousTerrainWalls[i];
        }

        g_ItemDatabase.Build(previousItems);
        g_iLimitAttackTime = previousAttackLimit;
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

    void ClearWalkArea(int centerX, int centerY, int radius)
    {
        for (int dy = -radius; dy <= radius; ++dy)
        {
            for (int dx = -radius; dx <= radius; ++dx)
            {
                const int idx = TERRAIN_INDEX(centerX + dx, centerY + dy);
                clearedTerrainIndices.push_back(idx);
                previousTerrainWalls.push_back(TerrainWall[idx]);
                TerrainWall[idx] = 0;
            }
        }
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

        Data::Items::ItemDefinition sword;
        sword.group = 0;
        sword.number = 0;
        sword.names.Set("en", "Kris");
        sword.slot = Data::Items::ItemSlot::MainHand;
        sword.weaponKind = Data::Items::WeaponKind::Sword;

        Data::Items::ItemDefinition bow;
        bow.group = 4;
        bow.number = 0;
        bow.names.Set("en", "Short Bow");
        bow.slot = Data::Items::ItemSlot::OffHand;
        bow.weaponKind = Data::Items::WeaponKind::Bow;
        bow.twoHanded = true;

        g_ItemDatabase.Build(std::array{
            makeMount(2, "Horn of Uniria"),
            makeMount(3, "Horn of Dinorant"),
            makeMount(4, "Dark Horse"),
            makeMount(37, "Horn of Fenrir"),
            sword,
            bow,
        });
    }

    void EquipHotbarSkill(ActionSkillType skill, int slot = 0)
    {
        Hero->CurrentSkill = slot;
        CharacterAttribute->Skill[slot] = skill;
    }

    void PlaceTargetTile(int dx, int dy)
    {
        CHARACTER& target = characters[TargetSlot];
        target.PositionX = TileX + dx;
        target.PositionY = TileY + dy;
        target.TargetX = target.PositionX;
        target.TargetY = target.PositionY;
        target.Object.Position[0] = (target.PositionX + 0.5f) * TERRAIN_SCALE;
        target.Object.Position[1] = (target.PositionY + 0.5f) * TERRAIN_SCALE;
        TargetX = target.PositionX;
        TargetY = target.PositionY;
        VectorCopy(target.Object.Position, Hero->TargetPosition);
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
};
} // namespace

TEST_CASE("All rank 6-9 master IDs resolve to base skills and S9 active skills stay distinct [skills]")
{
    struct MappingCase
    {
        ActionSkillType master;
        ActionSkillType base;
    };
    const std::array<MappingCase, 31> cases = {{
        {AT_SKILL_DEATHSTAB_PROFICIENCY, AT_SKILL_DEATHSTAB},
        {AT_SKILL_DEATHSTAB_MASTERY, AT_SKILL_DEATHSTAB},
        {AT_SKILL_STRIKE_OF_DESTRUCTION_PROF, AT_SKILL_STRIKE_OF_DESTRUCTION},
        {AT_SKILL_STRIKE_OF_DESTRUCTION_MASTERY, AT_SKILL_STRIKE_OF_DESTRUCTION},
        {AT_SKILL_SWELL_LIFE_MASTERY, AT_SKILL_SWELL_LIFE},
        {AT_SKILL_METEO_STR, AT_SKILL_METEO},
        {AT_SKILL_METEO_MASTERY, AT_SKILL_METEO},
        {AT_SKILL_ICE_STORM_STR, AT_SKILL_ICE_STORM},
        {AT_SKILL_ICE_STORM_MASTERY, AT_SKILL_ICE_STORM},
        {AT_SKILL_SOUL_BARRIER_MASTERY, AT_SKILL_SOUL_BARRIER},
        {AT_SKILL_MULTI_SHOT_STR, AT_SKILL_MULTI_SHOT},
        {AT_SKILL_MULTI_SHOT_MASTERY, AT_SKILL_MULTI_SHOT},
        {AT_SKILL_ALICE_WEAKNESS_STR, AT_SKILL_ALICE_WEAKNESS},
        {AT_SKILL_ALICE_ENERVATION_STR, AT_SKILL_ALICE_ENERVATION},
        {AT_SKILL_ALICE_DRAINLIFE_MASTERY, AT_SKILL_ALICE_DRAINLIFE},
        {AT_SKILL_ALICE_BERSERKER_MASTERY, AT_SKILL_ALICE_BERSERKER},
        {AT_SKILL_ICE_MASTERY_MG, AT_SKILL_ICE},
        {AT_SKILL_FLAME_STRIKE_STR, AT_SKILL_FLAME_STRIKE},
        {AT_SKILL_FLAME_STRIKE_MASTERY, AT_SKILL_FLAME_STRIKE},
        {AT_SKILL_FIRE_SLASH_MASTERY, AT_SKILL_FIRE_SLASH},
        {AT_SKILL_GIGANTIC_STORM_STR, AT_SKILL_GIGANTIC_STORM},
        {AT_SKILL_ELECTRIC_SPARK_STR, AT_SKILL_THUNDER_STRIKE},
        {AT_SKILL_FIRE_SCREAM_MASTERY, AT_SKILL_FIRE_SCREAM},
        {AT_SKILL_ADD_CRITICAL_MASTERY, AT_SKILL_ADD_CRITICAL},
        {AT_SKILL_CHAOTIC_DISEIER_STR, AT_SKILL_CHAOTIC_DISEIER},
        {AT_SKILL_DRAGON_ROAR_MASTERY, AT_SKILL_DRAGON_ROAR},
        {AT_SKILL_CHAIN_DRIVE_MASTERY, AT_SKILL_CHAIN_DRIVE},
        {AT_SKILL_DARKSIDE_MASTERY, AT_SKILL_DARKSIDE},
        {AT_SKILL_DRAGON_KICK_STR, AT_SKILL_DRAGON_KICK},
        {AT_SKILL_DRAGON_KICK_MASTERY, AT_SKILL_DRAGON_KICK},
    }};

    for (const MappingCase& tc : cases)
    {
        CAPTURE(static_cast<int>(tc.master));
        CHECK(gSkillManager.MasterSkillToBaseSkillIndex(tc.master) == tc.base);
    }

    CHECK(gSkillManager.MasterSkillToBaseSkillIndex(AT_SKILL_SPELL_OF_PROTECTION) == AT_SKILL_SPELL_OF_PROTECTION);
    CHECK(gSkillManager.MasterSkillToBaseSkillIndex(AT_SKILL_SPELL_OF_RESTRICTION) == AT_SKILL_SPELL_OF_RESTRICTION);
    CHECK(gSkillManager.MasterSkillToBaseSkillIndex(AT_SKILL_SPELL_OF_PURSUIT) == AT_SKILL_SPELL_OF_PURSUIT);
    CHECK(gSkillManager.MasterSkillToBaseSkillIndex(AT_SKILL_SHIELD_BURN_S9) == AT_SKILL_SHIELD_BURN_S9);
}

TEST_CASE("MG Flame Strike (236, 492, 494) executes in range, walks out of range, and keeps mount targets [combat][mg]")
{
    SkillParityFixture fx;
    Hero->Class = CLASS_DARK;

    for (const ActionSkillType skill :
         {AT_SKILL_FLAME_STRIKE, AT_SKILL_FLAME_STRIKE_STR, AT_SKILL_FLAME_STRIKE_MASTERY})
    {
        CAPTURE(static_cast<int>(skill));
        fx.EquipHotbarSkill(skill);
        fx.PlaceTargetTile(2, 0);

        CHECK(GameLogic::Combat::CanExecuteSkill(Hero, skill, 3.0f));

        g_MovementSkill = {};
        Hero->Movement = false;
        Hero->MovementType = 0;
        Hero->Object.CurrentAction = PLAYER_STOP_MALE;
        Engine::Object::ClearSkillPose(&Hero->Object);

        const int result = GameLogic::Combat::ExecuteSkill(Hero, skill, 3.0f);
        CHECK(result == 1);
        CHECK(Hero->SkillSuccess);
        CHECK(g_MovementSkill.m_iTarget == TargetSlot);
        CHECK(Hero->Object.CurrentAction == PLAYER_SKILL_FLAMESTRIKE);

        // Mounted MG must also update g_MovementSkill and retain SkillPose on all 4 mounts.
        for (const int mountModel : {MODEL_HORN_OF_UNIRIA, MODEL_HORN_OF_DINORANT, MODEL_DARK_HORSE_ITEM, MODEL_HORN_OF_FENRIR})
        {
            Hero->Helper.Type = static_cast<short>(mountModel);
            g_MovementSkill = {};
            Hero->SkillSuccess = false;
            Hero->Object.CurrentAction = PLAYER_STOP_RIDE;
            Engine::Object::ClearSkillPose(&Hero->Object);

            CHECK(GameLogic::Combat::ExecuteSkill(Hero, skill, 3.0f) == 1);
            CHECK(Hero->SkillSuccess);
            CHECK(g_MovementSkill.m_iTarget == TargetSlot);
            CHECK(Engine::Object::EffectiveSkillAction(&Hero->Object) == PLAYER_SKILL_FLAMESTRIKE);
        }
        Hero->Helper.Type = -1;

        // Out of range (> 3 tiles): must initiate MOVEMENT_SKILL approach instead of dropping or falling to Wizard.
        Hero->Object.CurrentAction = PLAYER_STOP_MALE;
        Engine::Object::ClearSkillPose(&Hero->Object);
        fx.PlaceTargetTile(6, 0);
        Hero->Movement = false;
        Hero->MovementType = 0;
        Hero->SkillSuccess = false;
        GameLogic::Combat::ExecuteSkill(Hero, skill, 3.0f);
        CHECK(Hero->Movement);
        CHECK(Hero->MovementType == MOVEMENT_SKILL);
        CHECK(g_MovementSkill.m_iTarget == TargetSlot);
    }
}

TEST_CASE("Flame Strike ReceiveMagicContinue restores Hero action if cleared and spawns VFX at AttackTime limit [combat][vfx]")
{
    SkillParityFixture fx;

    for (const ActionSkillType skill :
         {AT_SKILL_FLAME_STRIKE, AT_SKILL_FLAME_STRIKE_STR, AT_SKILL_FLAME_STRIKE_MASTERY})
    {
        CAPTURE(static_cast<int>(skill));

        // 1. Late 0x1E packet arriving after Hero cast pose already returned to stop pose.
        Hero->Class = CLASS_DARK;
        Hero->Object.CurrentAction = PLAYER_STOP_MALE;
        Engine::Object::ClearSkillPose(&Hero->Object);
        fx.SendMagicContinuePacket(static_cast<WORD>(skill), HeroKeyVal);
        CHECK(Hero->Skill == static_cast<WORD>(skill));
        CHECK(Hero->AttackTime == 1);
        CHECK(Engine::Object::EffectiveSkillAction(&Hero->Object) == PLAYER_SKILL_FLAMESTRIKE);

        // Advancing AttackStage + MoveCharacter to AttackTime limit must spawn MODEL_EFFECT_FLAME_STRIKE.
        AttackStage(Hero, &Hero->Object);
        CHECK(static_cast<int>(Hero->AttackTime) == g_iLimitAttackTime);
        MoveCharacter(Hero, &Hero->Object);

        const bool spawnedHeroVfx = std::any_of(Effects, Effects + MAX_EFFECTS, [](const OBJECT& e) {
            return e.Live && e.Type == MODEL_EFFECT_FLAME_STRIKE && e.Owner == &Hero->Object;
        });
        CHECK(spawnedHeroVfx);

        for (int i = 0; i < MAX_EFFECTS; ++i)
            Effects[i].Live = false;

        // 2. Remote MG player casting Flame Strike (base or master) must also enter PLAYER_SKILL_FLAMESTRIKE.
        CHARACTER& other = fx.characters[OtherSlot];
        other.Class = CLASS_DARK;
        other.Object.CurrentAction = PLAYER_STOP_MALE;
        Engine::Object::ClearSkillPose(&other.Object);
        fx.SendMagicContinuePacket(static_cast<WORD>(skill), OtherKeyVal);
        CHECK(other.Skill == static_cast<WORD>(skill));
        CHECK(other.AttackTime == 1);
        CHECK(Engine::Object::EffectiveSkillAction(&other.Object) == PLAYER_SKILL_FLAMESTRIKE);
    }
}

TEST_CASE("RF Phoenix Shot (270) animates and spawns VFX, and glove skills cover 558/562/564/566 [combat][rf]")
{
    SkillParityFixture fx;
    CHARACTER& rf = *Hero;
    rf.Class = CLASS_RAGEFIGHTER;

    CHECK(g_CMonkSystem.SetRageSkillAni(AT_SKILL_PHOENIX_SHOT, &rf));
    CHECK(rf.Object.CurrentAction == PLAYER_SKILL_PHOENIX_SHOT);

    // Gloves required check must gate both base and new master IDs.
    CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT].Type = static_cast<short>(ITEM_SWORD + 0);
    CharacterMachine->Equipment[EQUIPMENT_WEAPON_LEFT].Type = -1;
    CHECK_FALSE(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_CHAIN_DRIVE_STR));
    CHECK_FALSE(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_CHAIN_DRIVE_MASTERY));
    CHECK_FALSE(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_DRAGON_KICK_STR));
    CHECK_FALSE(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_DRAGON_KICK_MASTERY));
    // Phoenix Shot works without swordform gloves when none of the fist-only skills apply.
    CHECK(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_PHOENIX_SHOT));

    const int sacredGloveType = Data::Items::ToItemType(MODEL_SACRED_GLOVE);
    CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT].Type = static_cast<short>(sacredGloveType);
    CHECK(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_CHAIN_DRIVE_STR));
    CHECK(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_CHAIN_DRIVE_MASTERY));
    CHECK(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_DRAGON_KICK_STR));
    CHECK(g_CMonkSystem.IsSwordformGlovesUseSkill(AT_SKILL_DRAGON_KICK_MASTERY));

    fx.EquipHotbarSkill(AT_SKILL_PHOENIX_SHOT);
    fx.PlaceTargetTile(2, 0);
    g_MovementSkill.m_bMagic = TRUE;
    g_MovementSkill.m_iSkill = 0;
    g_MovementSkill.m_iTarget = TargetSlot;

    g_CMonkSystem.InitEffectOnce();
    GameLogic::Combat::UseSkillRagefighter(&rf, &rf.Object);
    const bool spawnedLocalPhoenix = std::any_of(Effects, Effects + MAX_EFFECTS, [](const OBJECT& e) {
        return e.Live && e.Type == MODEL_PHOENIX_SHOT;
    });
    CHECK(spawnedLocalPhoenix);

    for (int i = 0; i < MAX_EFFECTS; ++i)
        Effects[i].Live = false;

    CHARACTER& other = fx.characters[OtherSlot];
    other.Class = CLASS_RAGEFIGHTER;
    other.Object.m_sTargetIndex = TargetSlot;
    g_CMonkSystem.InitEffectOnce();
    fx.SendMagicContinuePacket(AT_SKILL_PHOENIX_SHOT, OtherKeyVal);
    CHECK(other.Object.CurrentAction == PLAYER_SKILL_PHOENIX_SHOT);
    const bool spawnedRemotePhoenix = std::any_of(Effects, Effects + MAX_EFFECTS, [](const OBJECT& e) {
        return e.Live && e.Type == MODEL_PHOENIX_SHOT;
    });
    CHECK(spawnedRemotePhoenix);
}

TEST_CASE("Sibling fixes: SafeZone buff gate, DL critical master buffs, Elf monster walk, and Helper picker [combat][skills]")
{
    SkillParityFixture fx;

    // 1. SafeZone in Blood Castle keeps buffs usable while denying attack skills; Lorencia safe zone denies attacks too.
    Hero->SafeZone = true;
    gMapManager.WorldActive = WD_11BLOODCASTLE1;
    CHECK(GameLogic::Combat::CanExecuteSkill(Hero, AT_SKILL_SWELL_LIFE, 0.0f));
    CHECK_FALSE(GameLogic::Combat::CanExecuteSkill(Hero, AT_SKILL_FLAME_STRIKE, 3.0f));
    gMapManager.WorldActive = WD_0LORENCIA;
    CHECK_FALSE(GameLogic::Combat::CanExecuteSkill(Hero, AT_SKILL_FLAME_STRIKE, 3.0f));
    Hero->SafeZone = false;

    // 2. DL Add Critical master skills (511, 515, 517, 522) register eBuff_AddCriticalDamage on ReceiveMagic.
    for (const WORD skill : {static_cast<WORD>(AT_SKILL_ADD_CRITICAL_STR1),
                             static_cast<WORD>(AT_SKILL_ADD_CRITICAL_STR2),
                             static_cast<WORD>(AT_SKILL_ADD_CRITICAL_STR3),
                             static_cast<WORD>(AT_SKILL_ADD_CRITICAL_MASTERY)})
    {
        CAPTURE(skill);
        CHARACTER& target = fx.characters[OtherSlot];
        OBJECT* targetObj = &target.Object;
        g_CharacterClearBuff(targetObj);
        fx.SendMagicPacket(skill, HeroKeyVal, OtherKeyVal);
        CHECK(g_isCharacterBuff(targetObj, eBuff_AddCriticalDamage));
    }

    // 3. Elf out-of-range Penetration walks toward KIND_MONSTER targets instead of ignoring monsters.
    Hero->Class = CLASS_ELF;
    CharacterMachine->Equipment[EQUIPMENT_WEAPON_LEFT].Type = static_cast<short>(ITEM_BOW + 0);
    CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT].Type = -1;
    Hero->Weapon[1].Type = MODEL_BOW;
    fx.EquipHotbarSkill(AT_SKILL_PENETRATION);
    fx.characters[TargetSlot].Object.Kind = KIND_MONSTER;
    fx.PlaceTargetTile(10, 0);
    Hero->Movement = false;
    Hero->MovementType = 0;
    GameLogic::Combat::AttackElf(Hero, AT_SKILL_PENETRATION, 6.0f);
    CHECK(Hero->Movement);
    CHECK(Hero->MovementType == MOVEMENT_SKILL);

    // 4. MU Helper picker recognizes Attack Mastery (422), Defense Mastery (423), and Add Critical Mastery (522).
    CHECK(mu::ui::window::CMuHelperSkillPicker::IsBuffSkill(AT_SKILL_ATTACK_MASTERY));
    CHECK(mu::ui::window::CMuHelperSkillPicker::IsBuffSkill(AT_SKILL_DEFENSE_MASTERY));
    CHECK(mu::ui::window::CMuHelperSkillPicker::IsDefenseSkill(AT_SKILL_DEFENSE_MASTERY));
    CHECK(mu::ui::window::CMuHelperSkillPicker::IsBuffSkill(AT_SKILL_ADD_CRITICAL_MASTERY));
}
