#pragma once

// HNMO's own skills (700-727, four per class; client/web/public/data/new-skills.json).
// Populated into SkillAttribute[700..727] after loading skill_eng.bmd (which holds MAX_BMD_SKILLS = 650).

#include "Core/Globals/_define.h"

#include <array>

namespace GameLogic::Skills::Hnmo
{
enum class CastShape
{
    AreaAtSelf,
    AreaAtTarget,
    DirectHit,
    SelfBuff,
    PartyBuff,
    DebuffTarget,
    Summon,
};

enum class CasterAction
{
    Wheel,
    Sword,
    Magic,
    BowShot,
    Vitality,
    Curse,
    Roar,
    Fist,
};

struct HnmoSkillDef
{
    int number;
    const wchar_t* name;
    int level;
    int damage;
    int mana;
    int ag;
    int distance;
    int delayMs;
    int requireClass; // index into SKILL_ATTRIBUTE::RequireClass (0=DW,1=DK,2=Elf,3=MG,4=DL,5=Sum,6=RF)
    int iconSkill;    // base skill number whose icon is reused
    CastShape shape;
    bool needsHorse;
    CasterAction action;
};

inline constexpr std::array<HnmoSkillDef, 28> kHnmoSkills = {{
    // Dark Knight (700-703)
    {700, L"Earth Splitter",        80,  108, 30,  10, 3, 3000,  1, 42,  CastShape::AreaAtSelf,   false, CasterAction::Wheel},
    {701, L"Blood Slash",           150, 72,  25,  12, 2, 2000,  1, 41,  CastShape::AreaAtTarget, false, CasterAction::Sword},
    {702, L"Iron Guard",            220, 0,   60,  20, 0, 30000, 1, 48,  CastShape::SelfBuff,     false, CasterAction::Vitality},
    {703, L"Charge",                250, 144, 40,  15, 5, 5000,  1, 47,  CastShape::DirectHit,    false, CasterAction::Sword},
    // Dark Wizard (704-707)
    {704, L"Ice Dragon",            80,  90,  70,  8,  7, 3000,  0, 9,   CastShape::AreaAtTarget, false, CasterAction::Magic},
    {705, L"Meteor Rain",           150, 48,  110, 12, 6, 5000,  0, 14,  CastShape::AreaAtTarget, false, CasterAction::Magic},
    {706, L"Thunder Cage",          220, 72,  80,  10, 6, 4000,  0, 13,  CastShape::DirectHit,    false, CasterAction::Magic},
    {707, L"Mana Shield",           250, 0,   100, 30, 0, 60000, 0, 16,  CastShape::SelfBuff,     false, CasterAction::Magic},
    // Fairy Elf (708-711)
    {708, L"Phoenix Arrow",         80,  84,  30,  8,  7, 2000,  2, 24,  CastShape::AreaAtTarget, false, CasterAction::BowShot},
    {709, L"Frost Arrow Rain",      150, 66,  60,  12, 6, 4000,  2, 52,  CastShape::AreaAtTarget, false, CasterAction::BowShot},
    {710, L"Forest Blessing",       220, 0,   80,  20, 0, 20000, 2, 26,  CastShape::PartyBuff,    false, CasterAction::Magic},
    {711, L"Spirit Wolf",           250, 0,   150, 30, 0, 10000, 2, 30,  CastShape::Summon,       false, CasterAction::Magic},
    // Magic Gladiator (712-715)
    {712, L"Chain Lightning Blade", 80,  96,  35,  10, 4, 3000,  3, 56,  CastShape::AreaAtTarget, false, CasterAction::Sword},
    {713, L"Flame Whirl",           150, 120, 50,  15, 3, 3000,  3, 55,  CastShape::AreaAtSelf,   false, CasterAction::Wheel},
    {714, L"Twin Power",            220, 0,   60,  20, 0, 30000, 3, 57,  CastShape::SelfBuff,     false, CasterAction::Vitality},
    {715, L"Heaven Sword",          250, 156, 120, 20, 6, 6000,  3, 236, CastShape::AreaAtTarget, false, CasterAction::Magic},
    // Dark Lord (716-719)
    {716, L"Shadow Ravens",         80,  102, 40,  10, 6, 3000,  4, 61,  CastShape::AreaAtTarget, false, CasterAction::Magic},
    {717, L"War Command",           150, 0,   70,  25, 0, 30000, 4, 64,  CastShape::PartyBuff,    false, CasterAction::Vitality},
    {718, L"Earth Stomp",           220, 132, 60,  20, 3, 8000,  4, 65,  CastShape::AreaAtSelf,   true,  CasterAction::Vitality},
    {719, L"Royal Beam",            250, 192, 90,  20, 7, 5000,  4, 238, CastShape::AreaAtTarget, false, CasterAction::Magic},
    // Summoner (720-723)
    {720, L"Poison Soul",           80,  60,  70,  10, 6, 4000,  5, 215, CastShape::AreaAtTarget, false, CasterAction::Curse},
    {721, L"Little Demon",          150, 0,   120, 25, 0, 10000, 5, 218, CastShape::Summon,       false, CasterAction::Curse},
    {722, L"Weakening Curse",       220, 0,   50,  15, 6, 10000, 5, 220, CastShape::DebuffTarget, false, CasterAction::Curse},
    {723, L"Soul Drain",            250, 84,  20,  10, 6, 3000,  5, 214, CastShape::AreaAtTarget, false, CasterAction::Curse},
    // Rage Fighter (724-727)
    {724, L"Dragon Fist",           80,  108, 30,  10, 5, 2000,  6, 263, CastShape::AreaAtTarget, false, CasterAction::Fist},
    {725, L"Whirl Kicks",           150, 36,  40,  15, 2, 3000,  6, 262, CastShape::AreaAtSelf,   false, CasterAction::Fist},
    {726, L"Iron Body",             220, 0,   70,  25, 0, 30000, 6, 268, CastShape::SelfBuff,     false, CasterAction::Roar},
    {727, L"Quake Fist",            250, 180, 80,  25, 3, 8000,  6, 264, CastShape::AreaAtSelf,   false, CasterAction::Fist},
}};

inline constexpr bool IsHnmoSkill(int skill)
{
    return skill >= 700 && skill <= 727;
}

inline const HnmoSkillDef* FindHnmoSkill(int skill)
{
    if (!IsHnmoSkill(skill))
        return nullptr;
    return &kHnmoSkills[static_cast<size_t>(skill - 700)];
}

struct SeasonNineSkillDef
{
    int number;
    const wchar_t* nameEn;
    const wchar_t* nameVi;
    int level;
    int damage;
    int mana;
    int ag;
    int distance;
    int delayMs;
};

// Season 9-only skills (618-621): Season 6.3 Skill_<lang>.bmd leaves their names blank, so
// PopulateGlobalSkillAttributes(true, ...) fills localized names and attributes on Season 9 only.
inline constexpr std::array<SeasonNineSkillDef, 4> kSeasonNineSkills = {{
    {618, L"Spell of Protection",  L"Phép thuật bảo vệ",    1, 0, 30, 0, 0,  60000},
    {619, L"Spell of Restriction", L"Phép thuật hạn chế",   1, 0, 30, 0, 3,  60000},
    {620, L"Spell of Pursuit",     L"Phép thuật truy đuổi", 1, 0, 30, 0, 0, 120000},
    {621, L"Shield-Burn",          L"Thiêu Khiên",          1, 0, 30, 0, 3,  60000},
}};

void PopulateGlobalSkillAttributes(bool isSeasonNine = false, bool isVietnamese = false);
} // namespace GameLogic::Skills::Hnmo
