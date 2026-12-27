#include "stdafx.h"

#include "GameLogic/Combat/MasterActiveSkillCast.h"

#include "Audio/DSPlaySound.h"
#include "Audio/SoundPlaces.h"
#include "Character/CharacterManager.h"
#include "Core/Utilities/Random.h"
#include "Engine/AI/ZzzAI.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInterface.h"
#include "Engine/Object/ZzzInventory.h"
#include "Engine/Pathing/ZzzPath.h"
#include "GameLogic/Combat/CombatTarget.h"
#include "GameLogic/Events/Cinematic/CDirection.h"
#include "GameLogic/Items/ItemCategories.h"
#include "GameLogic/Skills/MasterActiveSkills.h"
#include "GameLogic/Skills/SkillManager.h"
#include "Network/Server/WSclient.h"
#include "Render/Effects/ZzzEffect.h"
#include "Render/Terrain/ZzzLodTerrain.h"
#include "UI/Core/WindowSystem.h"
#include "World/MapInfra/MapManager.h"

#include <optional>

// File-scope state still owned by ZzzInterface.cpp (no shared header yet).
extern MovementSkill g_MovementSkill;
extern int SelectedCharacter;
extern int TargetX, TargetY;

namespace GameLogic::Combat
{
namespace
{
namespace Actives = GameLogic::Skills::MasterActives;

bool IsCharacterIndex(int index)
{
    return index >= 0 && index < MAX_CHARACTERS_CLIENT;
}

// Spends nothing: whether the hero has the mana and AG (asks for a mana potion when the mana is short) and the energy.
bool HasResourcesFor(ActionSkillType skill)
{
    int mana = 0;
    int ag = 0;
    gSkillManager.GetSkillInformation(skill, 1, nullptr, &mana, nullptr, &ag);
    if (CharacterAttribute->Mana < mana)
    {
        const int index = g_pMyInventory->FindManaItemIndex();
        if (index != -1)
        {
            SendRequestUse(index, 0);
        }
        return false;
    }

    if (ag > CharacterAttribute->SkillMana)
    {
        return false;
    }

    int energy = 0;
    gSkillManager.GetSkillInformation_Energy(skill, &energy);
    return energy <= CharacterAttribute->Energy + CharacterAttribute->AddEnergy;
}

bool HasWeaponFor(ActionSkillType skill)
{
    if (Actives::NeedsMeleeWeapon(skill))
    {
        const int right = CharacterMachine->Equipment[EQUIPMENT_WEAPON_RIGHT].Type;
        const int left = CharacterMachine->Equipment[EQUIPMENT_WEAPON_LEFT].Type;
        return right != -1 && !GameLogic::Items::IsStaffOrBookType(right) && !GameLogic::Items::IsStaffOrBookType(left);
    }

    if (Actives::NeedsBow(skill))
    {
        return gCharacterManager.GetEquipedBowType(Hero) != BOWTYPE_NONE && CheckArrow();
    }

    return true;
}

// Walks toward the cell when it is out of range and remembers the cast, so the walk's end casts it
// (ZzzInterface's MOVEMENT_SKILL). Returns whether the hero is in range now.
bool InRangeOrWalk(CHARACTER* c, int targetIndex, float range)
{
    OBJECT* o = &c->Object;
    ZeroMemory(&g_MovementSkill, sizeof(g_MovementSkill));
    g_MovementSkill.m_bMagic = TRUE;
    g_MovementSkill.m_iSkill = Hero->CurrentSkill;
    g_MovementSkill.m_iTarget = targetIndex;

    if (CheckTile(c, o, range))
    {
        return true;
    }

    if (PathFinding2(c->PositionX, c->PositionY, TargetX, TargetY, &c->Path, range))
    {
        c->Movement = true;
        c->MovementType = MOVEMENT_SKILL;
        SendMove(c, o);
    }
    return false;
}

// The caster's action, the same for the hero's cast and another player's.
void PlayCasterAction(CHARACTER* c, int skill)
{
    OBJECT* o = &c->Object;
    if (o->Type != MODEL_PLAYER)
    {
        SetPlayerAttack(c);
        return;
    }

    switch (Actives::ActionOf(skill))
    {
    case Actives::CasterAction::Wheel:
        // A knight skill with Twisting Slash's whirl.
        SetAttackSpeed();
        SetRiderAwareAction(c, PLAYER_ATTACK_SKILL_WHEEL);
        break;
    case Actives::CasterAction::Vitality:
        if (GameLogic::Items::IsRideableMountModel(c->Helper.Type) && !c->SafeZone)
        {
            SetPlayerMagic(c);
        }
        else
        {
            SetAction(o, PLAYER_SKILL_VITALITY);
        }
        break;
    case Actives::CasterAction::Roar:
        SetRiderAwareAction(c, PLAYER_SKILL_HP_UP_OURFORCES);
        break;
    case Actives::CasterAction::BowShot:
        if (GameLogic::Items::IsRideableMountModel(c->Helper.Type) && !c->SafeZone)
        {
            SetRiderAwareAction(c, PLAYER_ATTACK_BOW);
        }
        else
        {
            SetPlayerAttack(c);
        }
        break;
    case Actives::CasterAction::Curse:
        // The Summoner's curse action, as her Blind and Sleep.
        SetRiderAwareAction(c, PLAYER_SKILL_SLEEP, PLAYER_SKILL_SLEEP_FENRIR, PLAYER_SKILL_SLEEP_UNI,
                            PLAYER_SKILL_SLEEP_DINO);
        break;
    default:
        // CasterAction::Magic (Earth Prison, Cure, Party Healing, Bless, Summon Satyros): the class's spell pose.
        SetPlayerMagic(c);
        break;
    }
}

void FinishCast(CHARACTER* c, ActionSkillType skill)
{
    PlayCasterAction(c, skill);
    LetHeroStop();
    c->Movement = false;
    c->SkillSuccess = true;
}

void CastAtArea(CHARACTER* c, ActionSkillType skill, float range, bool resumed)
{
    OBJECT* o = &c->Object;

    // The aim: the selected monster or player when it can be attacked, else the clicked ground. A walk that ends
    // aims at the target it walked to, else at the ground the cast first aimed at.
    int target = -1;
    if (resumed)
    {
        target = IsCharacterIndex(g_MovementSkill.m_iTarget) && CharactersClient[g_MovementSkill.m_iTarget].Dead == 0
            ? g_MovementSkill.m_iTarget
            : -1;
        if (target >= 0)
        {
            VectorCopy(CharactersClient[target].Object.Position, c->TargetPosition);
        }
        TargetX = static_cast<int>(c->TargetPosition[0] / TERRAIN_SCALE);
        TargetY = static_cast<int>(c->TargetPosition[1] / TERRAIN_SCALE);
    }
    else
    {
        if (!CheckTarget(c))
        {
            return;
        }
        target = CheckAttack() && IsCharacterIndex(SelectedCharacter) ? SelectedCharacter : -1;
    }

    if (!InRangeOrWalk(c, target, range))
    {
        return;
    }

    if (!CheckWall(c->PositionX, c->PositionY, TargetX, TargetY) || !gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
    {
        return;
    }

    o->Angle[2] = CreateAngle2D(o->Position, c->TargetPosition);
    const WORD targetKey = target >= 0 ? static_cast<WORD>(getTargetCharacterKey(c, target)) : 0xffff;
    SendRequestMagicContinue(skill, TargetX, TargetY, static_cast<BYTE>(o->Angle[2] / 360.f * 256.f), 0, 0, targetKey, nullptr);
    FinishCast(c, skill);
}

void CastOnSelf(CHARACTER* c, ActionSkillType skill)
{
    if (!gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
    {
        return;
    }

    SendRequestMagic(skill, HeroKey);
    FinishCast(c, skill);
}

void CastSummon(CHARACTER* c, ActionSkillType skill)
{
    // Where the elf's other summons can't be called, nor can the Satyros.
    if (gMapManager.WorldActive == WD_10HEAVEN || gMapManager.InChaosCastle() || g_Direction.m_CKanturu.IsMayaScene())
    {
        return;
    }

    CastOnSelf(c, skill);
}

void CastOnFriend(CHARACTER* c, ActionSkillType skill, float range, bool resumed)
{
    OBJECT* o = &c->Object;
    const int chosen = resumed ? g_MovementSkill.m_iTarget : SelectedCharacter;
    const bool livePlayer = IsCharacterIndex(chosen) && CharactersClient[chosen].Object.Kind == KIND_PLAYER &&
                            CharactersClient[chosen].Dead == 0;
    const int key = Actives::TargetKeyFor(skill, HeroKey, livePlayer, false, livePlayer ? CharactersClient[chosen].Key : -1);
    if (key == HeroKey)
    {
        // No player chosen (or the elf herself): she casts it on herself.
        CastOnSelf(c, skill);
        return;
    }

    TargetX = static_cast<int>(CharactersClient[chosen].Object.Position[0] / TERRAIN_SCALE);
    TargetY = static_cast<int>(CharactersClient[chosen].Object.Position[1] / TERRAIN_SCALE);
    VectorCopy(CharactersClient[chosen].Object.Position, c->TargetPosition);
    c->TargetCharacter = chosen;
    if (!InRangeOrWalk(c, chosen, range) || !gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
    {
        return;
    }

    if (&CharactersClient[chosen] != c)
    {
        o->Angle[2] = CreateAngle2D(o->Position, c->TargetPosition);
    }
    SendRequestMagic(skill, key);
    FinishCast(c, skill);
}

void CastOnEnemy(CHARACTER* c, ActionSkillType skill, float range, bool resumed)
{
    OBJECT* o = &c->Object;
    const int target = resumed ? g_MovementSkill.m_iTarget : (CheckAttack() ? SelectedCharacter : -1);
    if (!IsCharacterIndex(target) || CharactersClient[target].Dead > 0)
    {
        return;
    }

    TargetX = static_cast<int>(CharactersClient[target].Object.Position[0] / TERRAIN_SCALE);
    TargetY = static_cast<int>(CharactersClient[target].Object.Position[1] / TERRAIN_SCALE);
    VectorCopy(CharactersClient[target].Object.Position, c->TargetPosition);
    c->TargetCharacter = target;
    if (!InRangeOrWalk(c, target, range))
    {
        return;
    }

    if (!CheckWall(c->PositionX, c->PositionY, TargetX, TargetY) || !gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
    {
        return;
    }

    o->Angle[2] = CreateAngle2D(o->Position, c->TargetPosition);
    SendRequestMagic(skill, CharactersClient[target].Key);
    FinishCast(c, skill);
}

vec3_t* CellCentre(int cellX, int cellY, vec3_t& out)
{
    out[0] = (static_cast<float>(cellX) + 0.5f) * TERRAIN_SCALE;
    out[1] = (static_cast<float>(cellY) + 0.5f) * TERRAIN_SCALE;
    out[2] = RequestTerrainHeight(out[0], out[1]);
    return &out;
}

// A crater with shock waves where an area skill lands (the impact of the Crywolf boss's blow).
void SpawnImpact(vec3_t position, vec3_t angle, vec3_t light, int waves)
{
    vec3_t white = {1.f, 1.f, 1.f};
    vec3_t at;
    VectorCopy(position, at);
    CreateEffect(BITMAP_CRATER, at, angle, white, 2);
    for (int i = 0; i < waves; ++i)
    {
        CreateEffect(BITMAP_SHOCK_WAVE, at, angle, light, 8);
    }
}

// Blood Storm: blood-red meteors (Meteor's falling rock) rain into the aimed cell, which bursts in red shock waves.
void ShowBloodStorm(OBJECT* caster, vec3_t cell)
{
    vec3_t red = {1.f, 0.15f, 0.1f};
    for (int i = 0; i < 5; ++i)
    {
        vec3_t at;
        VectorCopy(cell, at);
        if (i > 0)
        {
            at[0] += static_cast<float>(Random::Rand() % 240 - 120);
            at[1] += static_cast<float>(Random::Rand() % 240 - 120);
        }
        CreateEffect(MODEL_FIRE, at, caster->Angle, red);
    }
    SpawnImpact(cell, caster->Angle, red, 4);
    for (int i = 0; i < 12; ++i)
    {
        vec3_t at;
        VectorCopy(cell, at);
        at[2] += 40.f;
        CreateParticle(BITMAP_FIRE, at, caster->Angle, red, 2, 1.5f);
    }
    PlayBuffer(SOUND_SKILL_SWORD4);
    PlayBuffer(SOUND_METEORITE01);
}

// Earth Prison: the ground of the aimed cell breaks (Rageful Blow's earthquake), stones burst out of a crater and the
// screen shakes.
void ShowEarthPrison(OBJECT* caster, vec3_t cell)
{
    vec3_t earth = {0.9f, 0.65f, 0.35f};
    vec3_t at;
    VectorCopy(cell, at);
    CreateEffect(MODEL_SKILL_FURY_STRIKE, at, caster->Angle, earth, 0, caster, -1, 0, 2);
    SpawnImpact(cell, caster->Angle, earth, 5);
    for (int i = 0; i < 4; ++i)
    {
        CreateEffect(MODEL_BIG_STONE1, at, caster->Angle, caster->Light, 10);
        CreateEffect(MODEL_STONE2, at, caster->Angle, caster->Light);
    }
    for (int i = 0; i < 6; ++i)
    {
        CreateParticle(BITMAP_SMOKE, at, caster->Angle, earth, 1);
    }
    RequestEarthQuake(Random::RangeFloat(-5, -3) * 0.1f);
    PlayBuffer(SOUND_EARTH_QUAKE);
}

// A ring of spirit trails rising around a character (Swell Life's), with a magic circle under him.
void SpawnSpiritRing(OBJECT* o, vec3_t light, int ringSubType)
{
    vec3_t angle = {0.f, 0.f, 0.f};
    for (int i = 0; i < 36; ++i)
    {
        angle[0] = -10.f;
        angle[2] = i * 10.f;
        vec3_t at;
        VectorCopy(o->Position, at);
        at[2] += 100.f;
        CreateJoint(BITMAP_JOINT_SPIRIT, at, at, angle, 2, o, 60.f, 0, 0);
    }
    CreateEffect(BITMAP_MAGIC + 1, o->Position, o->Angle, light, ringSubType, o);
}

// Iron Defense: Greater Defense's circle and a rising ring of spirit trails around the lord, steel-blue.
void ShowIronDefense(OBJECT* o)
{
    vec3_t steel = {0.55f, 0.7f, 1.f};
    SpawnSpiritRing(o, steel, 2);
    CreateEffect(BITMAP_SHOCK_WAVE, o->Position, o->Angle, steel, 8);
    PlayBuffer(SOUND_SWELLLIFE);
}

// Blood Howling: the fighter's red buff glow, a red shock wave and red sparks around him.
void ShowBloodHowling(OBJECT* o)
{
    vec3_t red = {1.f, 0.1f, 0.1f};
    CreateEffect(BITMAP_SHOCK_WAVE, o->Position, o->Angle, red, 8);
    CreateEffect(BITMAP_SHOCK_WAVE, o->Position, o->Angle, red, 8);
    for (int i = 0; i < 16; ++i)
    {
        vec3_t at;
        VectorCopy(o->Position, at);
        at[0] += static_cast<float>(Random::Rand() % 120 - 60);
        at[1] += static_cast<float>(Random::Rand() % 120 - 60);
        at[2] += 60.f + static_cast<float>(Random::Rand() % 80);
        CreateParticle(BITMAP_FIRE, at, o->Angle, red, 2, 1.2f);
    }
    CreateEffect(BITMAP_MAGIC + 1, o->Position, o->Angle, red, 4, o);
    PlayBuffer(SOUND_RAGESKILL_BUFF_2);
}

// Cure: the Summoner's Recover burst of light on the cured player.
void ShowCure(OBJECT* to)
{
    vec3_t light = {0.4f, 0.6f, 1.f};
    vec3_t at;
    VectorCopy(to->Position, at);
    for (int i = 0; i < 12; ++i)
    {
        CreateJoint(BITMAP_FLARE, at, at, to->Angle, 47, to, 40, 2);
    }
    vec3_t dim = {0.3f, 0.2f, 0.1f};
    CreateEffect(BITMAP_TWLIGHT, at, to->Angle, dim, 0);
    CreateEffect(BITMAP_TWLIGHT, at, to->Angle, dim, 1);
    CreateEffect(BITMAP_TWLIGHT, at, to->Angle, dim, 2);
    CreateEffect(BITMAP_MAGIC + 1, to->Position, to->Angle, light, 1, to);
    PlayBuffer(SOUND_SKILL_RECOVER);
}

// Party Healing: Heal's circle on the healed player and a green wave widening from the elf.
void ShowPartyHealing(OBJECT* caster, OBJECT* to)
{
    vec3_t green = {0.3f, 1.f, 0.4f};
    CreateEffect(BITMAP_MAGIC + 1, to->Position, to->Angle, to->Light, 1, to);
    CreateEffect(BITMAP_SHOCK_WAVE, caster->Position, caster->Angle, green, 8);
    CreateEffect(BITMAP_SHOCK_WAVE, caster->Position, caster->Angle, green, 8);
    PlayBuffer(SOUND_SKILL_DEFENSE);
}

// Bless: a golden shell (the Summoner's buff ring) and a ring of spirit trails around the blessed player.
void ShowBless(OBJECT* to)
{
    vec3_t gold = {1.f, 0.85f, 0.4f};
    CreateEffect(MODEL_ALICE_BUFFSKILL_EFFECT, to->Position, to->Angle, gold, 2, to);
    CreateEffect(MODEL_ALICE_BUFFSKILL_EFFECT2, to->Position, to->Angle, gold, 2, to);
    SpawnSpiritRing(to, gold, 3);
    PlayBuffer(SOUND_SKILL_DEFENSE);
}

// Poison Arrow: an arrow at the target, which a poison cloud wraps (Poison's).
void ShowPoisonArrow(CHARACTER* caster, OBJECT* to)
{
    CreateArrows(caster, &caster->Object, to, 0, 0, 0);
    CreateEffect(MODEL_POISON, to->Position, caster->Object.Angle, caster->Object.Light);
    vec3_t green = {0.4f, 1.f, 0.4f};
    for (int i = 0; i < 6; ++i)
    {
        CreateParticle(BITMAP_SMOKE, to->Position, caster->Object.Angle, green, 1);
    }
    PlayBuffer(SOUND_HEART);
}

// Summon Satyros: the summon circle of the elf's other summons.
void ShowSummon(OBJECT* caster)
{
    CreateEffect(BITMAP_MAGIC + 1, caster->Position, caster->Angle, caster->Light, 3, caster);
    PlayBuffer(SOUND_SKILL_DEFENSE);
}

// Blind: the Summoner's Blind (her circle, the white shell on the target).
void ShowBlind(OBJECT* caster, OBJECT* to)
{
    vec3_t white = {1.f, 1.f, 1.f};
    CreateEffect(BITMAP_MAGIC + 1, caster->Position, caster->Angle, white, 12, caster);
    if (to != nullptr)
    {
        CreateEffect(MODEL_ALICE_BUFFSKILL_EFFECT, to->Position, to->Angle, white, 1, to);
        CreateEffect(MODEL_ALICE_BUFFSKILL_EFFECT2, to->Position, to->Angle, white, 1, to);
    }
    PlayBuffer(SOUND_SUMMON_SKILL_BLIND);
}
} // namespace

int ResolveRiderAwareAction(const CHARACTER* c, int onFoot, int fenrir, int uniria, int dinorant, int darkHorse)
{
    if (c == nullptr || c->SafeZone)
    {
        return onFoot;
    }

    switch (c->Helper.Type)
    {
    case MODEL_HORN_OF_FENRIR:
        return fenrir >= 0 ? fenrir : PLAYER_FENRIR_ATTACK_MAGIC;
    case MODEL_HORN_OF_UNIRIA:
        return uniria >= 0 ? uniria : PLAYER_SKILL_RIDER;
    case MODEL_HORN_OF_DINORANT:
        return dinorant >= 0 ? dinorant : PLAYER_SKILL_RIDER_FLY;
    case MODEL_DARK_HORSE_ITEM:
        return darkHorse >= 0 ? darkHorse : PLAYER_ATTACK_RIDE_ATTACK_MAGIC;
    default:
        return onFoot;
    }
}

void SetRiderAwareAction(CHARACTER* c, int onFoot, int fenrir, int uniria, int dinorant, int darkHorse)
{
    if (c == nullptr)
    {
        return;
    }

    const int shownAction = ResolveRiderAwareAction(c, onFoot, fenrir, uniria, dinorant, darkHorse);
    SetAction(&c->Object, shownAction);

    if (shownAction != onFoot && onFoot >= 0 && c->Object.CurrentAction == shownAction)
    {
        c->Object.SkillPose.Active = true;
        c->Object.SkillPose.Action = static_cast<unsigned short>(onFoot);
        c->Object.SkillPose.ShownAction = static_cast<unsigned short>(shownAction);
        c->Object.SkillPose.AnimationFrame = 0.0f;
    }
    else
    {
        Engine::Object::ClearSkillPose(&c->Object);
    }
}

BYTE RageBuffAnimationAction(const CHARACTER* c)
{
    if (c == nullptr)
    {
        return AT_RAGEBUFF_2;
    }

    const int footAction =
        c->LastRageBuffFootAction != 0 ? c->LastRageBuffFootAction : Engine::Object::EffectiveSkillAction(&c->Object);
    return footAction == PLAYER_SKILL_ATT_UP_OURFORCES ? AT_RAGEBUFF_1 : AT_RAGEBUFF_2;
}

void CastMasterActiveSkill(CHARACTER* c, ActionSkillType skill, float distance, bool resumed)
{
    if (c == nullptr || !Actives::IsMasterActive(skill))
    {
        return;
    }

    c->SkillSuccess = false;
    if (!Actives::IsLearnedBy(skill, gCharacterManager.GetBaseClass(c->Class)) || !HasResourcesFor(skill) || !HasWeaponFor(skill))
    {
        return;
    }

    const float range = Actives::CastRange(skill, distance);

    switch (Actives::ShapeOf(skill))
    {
    case Actives::CastShape::AreaAtTarget:
        CastAtArea(c, skill, range, resumed);
        break;
    case Actives::CastShape::SelfBuff:
        CastOnSelf(c, skill);
        break;
    case Actives::CastShape::Summon:
        CastSummon(c, skill);
        break;
    case Actives::CastShape::FriendlyOrSelf:
        CastOnFriend(c, skill, range, resumed);
        break;
    case Actives::CastShape::EnemyTarget:
        CastOnEnemy(c, skill, range, resumed);
        break;
    case Actives::CastShape::None:
        break;
    }
}

void ShowMasterActiveSkill(CHARACTER* caster, CHARACTER* target, int skill, int cellX, int cellY)
{
    if (caster == nullptr || !Actives::IsMasterActive(skill))
    {
        return;
    }

    OBJECT* so = &caster->Object;
    // The skill's sounds play for the caster (Q-SM13).
    std::optional<Audio::ScopedSoundPlace> casterPlace;
    Audio::PlaceCharacter(casterPlace, *caster);

    // The hero's own action was played when he cast it; only another caster's is played here.
    if (caster != Hero)
    {
        PlayCasterAction(caster, skill);
        so->AnimationFrame = 0;
    }

    OBJECT* to = target != nullptr ? &target->Object : so;
    vec3_t cell;
    switch (Actives::LookOf(skill))
    {
    case Actives::Look::BloodStorm:
        ShowBloodStorm(so, *CellCentre(cellX, cellY, cell));
        break;
    case Actives::Look::EarthPrison:
        ShowEarthPrison(so, *CellCentre(cellX, cellY, cell));
        break;
    case Actives::Look::IronDefense:
        ShowIronDefense(so);
        break;
    case Actives::Look::BloodHowling:
        ShowBloodHowling(so);
        break;
    case Actives::Look::Cure:
        ShowCure(to);
        break;
    case Actives::Look::PartyHealing:
        ShowPartyHealing(so, to);
        break;
    case Actives::Look::Bless:
        ShowBless(to);
        break;
    case Actives::Look::PoisonArrow:
        if (target != nullptr && target != caster)
        {
            ShowPoisonArrow(caster, to);
        }
        break;
    case Actives::Look::Summon:
        ShowSummon(so);
        break;
    case Actives::Look::Blind:
        ShowBlind(so, target != nullptr && target != caster ? to : nullptr);
        break;
    case Actives::Look::None:
        break;
    }
}
} // namespace GameLogic::Combat
