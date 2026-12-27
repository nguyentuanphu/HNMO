#include "stdafx.h"

#include "GameLogic/Combat/HnmoSkillCast.h"
#include "GameLogic/Combat/MasterActiveSkillCast.h"

#include "Audio/DSPlaySound.h"
#include "Audio/SoundPlaces.h"
#include "Character/CharacterManager.h"
#include "Engine/AI/ZzzAI.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Engine/Object/ZzzInterface.h"
#include "Engine/Object/ZzzInventory.h"
#include "Engine/Pathing/ZzzPath.h"
#include "GameLogic/Combat/CombatTarget.h"
#include "GameLogic/Events/Cinematic/CDirection.h"
#include "GameLogic/Items/ItemCategories.h"
#include "GameLogic/Skills/HnmoSkills.h"
#include "GameLogic/Skills/SkillManager.h"
#include "Network/Server/WSclient.h"
#include "Render/Effects/ZzzEffect.h"
#include "Render/Terrain/ZzzLodTerrain.h"
#include "UI/Core/WindowSystem.h"
#include "World/MapInfra/MapManager.h"

#include <optional>

extern MovementSkill g_MovementSkill;
extern int SelectedCharacter;
extern int TargetX, TargetY;

namespace GameLogic::Combat
{
namespace
{
namespace Hnmo = GameLogic::Skills::Hnmo;

bool IsCharacterIndex(int index)
{
    return index >= 0 && index < MAX_CHARACTERS_CLIENT;
}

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
    return ag <= CharacterAttribute->SkillMana;
}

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

void PlayCasterAction(CHARACTER* c, Hnmo::CasterAction action)
{
    OBJECT* o = &c->Object;
    if (o->Type != MODEL_PLAYER)
    {
        SetPlayerAttack(c);
        return;
    }

    switch (action)
    {
    case Hnmo::CasterAction::Wheel:
        SetAttackSpeed();
        SetRiderAwareAction(c, PLAYER_ATTACK_SKILL_WHEEL);
        break;
    case Hnmo::CasterAction::Sword:
    case Hnmo::CasterAction::BowShot:
    case Hnmo::CasterAction::Fist:
        if (GameLogic::Items::IsRideableMountModel(c->Helper.Type) && !c->SafeZone)
            SetRiderAwareAction(c, PLAYER_ATTACK_FIST);
        else
            SetPlayerAttack(c);
        break;
    case Hnmo::CasterAction::Vitality:
        if (GameLogic::Items::IsRideableMountModel(c->Helper.Type) && !c->SafeZone)
            SetPlayerMagic(c);
        else
            SetAction(o, PLAYER_SKILL_VITALITY);
        break;
    case Hnmo::CasterAction::Roar:
        SetRiderAwareAction(c, PLAYER_SKILL_HP_UP_OURFORCES);
        break;
    case Hnmo::CasterAction::Curse:
        SetRiderAwareAction(c, PLAYER_SKILL_SLEEP, PLAYER_SKILL_SLEEP_FENRIR, PLAYER_SKILL_SLEEP_UNI,
                            PLAYER_SKILL_SLEEP_DINO);
        break;
    case Hnmo::CasterAction::Magic:
    default:
        SetPlayerMagic(c);
        break;
    }
}

void FinishCast(CHARACTER* c, Hnmo::CasterAction action)
{
    PlayCasterAction(c, action);
    LetHeroStop();
    c->Movement = false;
    c->SkillSuccess = true;
}

vec3_t* CellCentre(int cellX, int cellY, vec3_t& out)
{
    out[0] = (static_cast<float>(cellX) + 0.5f) * TERRAIN_SCALE;
    out[1] = (static_cast<float>(cellY) + 0.5f) * TERRAIN_SCALE;
    out[2] = RequestTerrainHeight(out[0], out[1]);
    return &out;
}
} // namespace

void CastHnmoSkill(CHARACTER* c, ActionSkillType skill, float distance, bool resumed)
{
    if (c == nullptr)
        return;

    const auto* def = Hnmo::FindHnmoSkill(skill);
    if (def == nullptr)
        return;

    c->SkillSuccess = false;
    if (!HasResourcesFor(skill))
        return;

    if (def->needsHorse && c->Helper.Type != MODEL_DARK_HORSE_ITEM)
        return;

    const float range = std::max(distance, static_cast<float>(def->distance));
    OBJECT* o = &c->Object;

    switch (def->shape)
    {
    case Hnmo::CastShape::SelfBuff:
    case Hnmo::CastShape::PartyBuff:
        if (!gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
            return;
        SendRequestMagic(skill, HeroKey);
        FinishCast(c, def->action);
        break;

    case Hnmo::CastShape::Summon:
        if (gMapManager.WorldActive == WD_10HEAVEN || gMapManager.InChaosCastle() || g_Direction.m_CKanturu.IsMayaScene())
            return;
        if (!gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
            return;
        SendRequestMagic(skill, HeroKey);
        FinishCast(c, def->action);
        break;

    case Hnmo::CastShape::AreaAtSelf:
    {
        if (!gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
            return;
        const int target = CheckAttack() && IsCharacterIndex(SelectedCharacter) ? SelectedCharacter : -1;
        const WORD targetKey = target >= 0 ? static_cast<WORD>(getTargetCharacterKey(c, target)) : 0xffff;
        SendRequestMagicContinue(skill, c->PositionX, c->PositionY, static_cast<BYTE>(o->Angle[2] / 360.f * 256.f), 0, 0, targetKey, nullptr);
        FinishCast(c, def->action);
        break;
    }

    case Hnmo::CastShape::AreaAtTarget:
    {
        int target = -1;
        if (resumed)
        {
            target = IsCharacterIndex(g_MovementSkill.m_iTarget) && CharactersClient[g_MovementSkill.m_iTarget].Dead == 0
                ? g_MovementSkill.m_iTarget
                : -1;
            if (target >= 0)
                VectorCopy(CharactersClient[target].Object.Position, c->TargetPosition);
            TargetX = static_cast<int>(c->TargetPosition[0] / TERRAIN_SCALE);
            TargetY = static_cast<int>(c->TargetPosition[1] / TERRAIN_SCALE);
        }
        else
        {
            if (!CheckTarget(c))
                return;
            target = CheckAttack() && IsCharacterIndex(SelectedCharacter) ? SelectedCharacter : -1;
        }

        if (!InRangeOrWalk(c, target, range))
            return;
        if (!CheckWall(c->PositionX, c->PositionY, TargetX, TargetY) || !gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
            return;

        o->Angle[2] = CreateAngle2D(o->Position, c->TargetPosition);
        const WORD targetKey = target >= 0 ? static_cast<WORD>(getTargetCharacterKey(c, target)) : 0xffff;
        SendRequestMagicContinue(skill, TargetX, TargetY, static_cast<BYTE>(o->Angle[2] / 360.f * 256.f), 0, 0, targetKey, nullptr);
        FinishCast(c, def->action);
        break;
    }

    case Hnmo::CastShape::DirectHit:
    case Hnmo::CastShape::DebuffTarget:
    {
        const int chosen = resumed ? g_MovementSkill.m_iTarget : SelectedCharacter;
        if (!IsCharacterIndex(chosen) || CharactersClient[chosen].Dead != 0)
            return;

        TargetX = static_cast<int>(CharactersClient[chosen].Object.Position[0] / TERRAIN_SCALE);
        TargetY = static_cast<int>(CharactersClient[chosen].Object.Position[1] / TERRAIN_SCALE);
        VectorCopy(CharactersClient[chosen].Object.Position, c->TargetPosition);

        if (!InRangeOrWalk(c, chosen, range))
            return;
        if (!CheckWall(c->PositionX, c->PositionY, TargetX, TargetY) || !gSkillManager.CheckSkillDelay(Hero->CurrentSkill))
            return;

        o->Angle[2] = CreateAngle2D(o->Position, c->TargetPosition);
        SendRequestMagic(skill, CharactersClient[chosen].Key);
        FinishCast(c, def->action);
        break;
    }
    }
}

void ShowHnmoSkill(CHARACTER* caster, CHARACTER* target, int skill, int cellX, int cellY)
{
    if (caster == nullptr)
        return;
    const auto* def = Hnmo::FindHnmoSkill(skill);
    if (def == nullptr)
        return;

    OBJECT* so = &caster->Object;
    std::optional<Audio::ScopedSoundPlace> casterPlace;
    Audio::PlaceCharacter(casterPlace, *caster);

    if (caster != Hero)
    {
        PlayCasterAction(caster, def->action);
        so->AnimationFrame = 0;
    }

    OBJECT* to = target != nullptr ? &target->Object : so;
    vec3_t cell;
    CellCentre(cellX, cellY, cell);
    vec3_t iceLight = {0.5f, 0.85f, 1.f};
    vec3_t fireLight = {1.f, 0.55f, 0.25f};
    vec3_t goldLight = {1.f, 0.85f, 0.35f};
    vec3_t poisonLight = {0.4f, 0.95f, 0.35f};

    switch (skill)
    {
    case 700: // Earth Splitter
    case 718: // Earth Stomp
    case 727: // Quake Fist
        CreateEffect(BITMAP_MAGIC + 1, so->Position, so->Angle, iceLight, 0, so);
        PlayBuffer(SOUND_EARTH_QUAKE);
        break;
    case 701: // Blood Slash
    case 703: // Charge
    case 724: // Dragon Fist
    case 725: // Whirl Kicks
        CreateEffect(BITMAP_MAGIC + 1, to->Position, so->Angle, fireLight, 0, to);
        PlayBuffer(SOUND_SKILL_SWORD4);
        break;
    case 702: // Iron Guard
    case 707: // Mana Shield
    case 714: // Twin Power
    case 717: // War Command
    case 726: // Iron Body
        CreateEffect(BITMAP_MAGIC + 1, so->Position, so->Angle, goldLight, 3, so);
        PlayBuffer(SOUND_SWELLLIFE);
        break;
    case 704: // Ice Dragon
    case 709: // Frost Arrow Rain
        CreateEffect(BITMAP_MAGIC + 1, cell, so->Angle, iceLight, 0, so);
        PlayBuffer(SOUND_METEORITE01);
        break;
    case 705: // Meteor Rain
    case 708: // Phoenix Arrow
    case 713: // Flame Whirl
        CreateEffect(BITMAP_MAGIC + 1, cell, so->Angle, fireLight, 0, so);
        PlayBuffer(SOUND_METEORITE01);
        break;
    case 706: // Thunder Cage
    case 712: // Chain Lightning Blade
    case 715: // Heaven Sword
    case 719: // Royal Beam
        CreateEffect(BITMAP_MAGIC + 1, cell, so->Angle, goldLight, 0, so);
        PlayBuffer(SOUND_SKILL_SWORD4);
        break;
    case 710: // Forest Blessing
        CreateEffect(BITMAP_MAGIC + 1, to->Position, to->Angle, poisonLight, 1, to);
        PlayBuffer(SOUND_SKILL_RECOVER);
        break;
    case 711: // Spirit Wolf
    case 721: // Little Demon
        CreateEffect(BITMAP_MAGIC + 1, so->Position, so->Angle, so->Light, 1, so);
        PlayBuffer(SOUND_SKILL_DEFENSE);
        break;
    case 716: // Shadow Ravens
    case 720: // Poison Soul
    case 722: // Weakening Curse
    case 723: // Soul Drain
        CreateEffect(BITMAP_MAGIC + 1, cell, so->Angle, poisonLight, 12, so);
        PlayBuffer(SOUND_SUMMON_SKILL_BLIND);
        break;
    default:
        break;
    }
}
} // namespace GameLogic::Combat
