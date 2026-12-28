#include "Core/Platform/WinCompat.h"
#include "GameLogic/Skills/HnmoSkills.h"
#include "Data/GameData/SkillData/SkillStructs.h"

extern SKILL_ATTRIBUTE* SkillAttribute;

namespace GameLogic::Skills::Hnmo
{
void PopulateGlobalSkillAttributes(bool isSeasonNine, bool isVietnamese)
{
    SKILL_ATTRIBUTE* table = SkillAttribute;
    const int capacity = MAX_SKILLS;
    if (table == nullptr)
        return;

    for (const HnmoSkillDef& def : kHnmoSkills)
    {
        if (def.number < 0 || def.number >= capacity)
            continue;

        SKILL_ATTRIBUTE& dst = table[def.number];
        dst = SKILL_ATTRIBUTE{};
        for (size_t i = 0; i < 31 && def.name[i] != L'\0'; ++i)
        {
            dst.Name[i] = def.name[i];
            dst.Name[i + 1] = L'\0';
        }
        dst.Level = static_cast<WORD>(def.level);
        dst.Damage = static_cast<WORD>(def.damage);
        dst.Mana = static_cast<WORD>(def.mana);
        dst.AbilityGuage = static_cast<WORD>(def.ag);
        dst.Distance = static_cast<DWORD>(def.distance);
        dst.Delay = def.delayMs;
        if (def.requireClass >= 0 && def.requireClass < MAX_CLASS)
            dst.RequireClass[def.requireClass] = 1;
        dst.SkillUseType = 0;
        dst.Magic_Icon = static_cast<WORD>(def.iconSkill);
    }

    if (!isSeasonNine)
        return;

    for (const SeasonNineSkillDef& def : kSeasonNineSkills)
    {
        if (def.number < 0 || def.number >= capacity)
            continue;

        SKILL_ATTRIBUTE& dst = table[def.number];
        const wchar_t* localized = isVietnamese ? def.nameVi : def.nameEn;
        if (dst.Name[0] == L'\0' || isVietnamese)
        {
            for (size_t i = 0; i < 31 && localized[i] != L'\0'; ++i)
            {
                dst.Name[i] = localized[i];
                dst.Name[i + 1] = L'\0';
            }
        }
        if (dst.Level == 0)
            dst.Level = static_cast<WORD>(def.level);
        if (dst.Damage == 0)
            dst.Damage = static_cast<WORD>(def.damage);
        if (dst.Mana == 0)
            dst.Mana = static_cast<WORD>(def.mana);
        if (dst.AbilityGuage == 0)
            dst.AbilityGuage = static_cast<WORD>(def.ag);
        if (dst.Distance == 0)
            dst.Distance = static_cast<DWORD>(def.distance);
        if (dst.Delay == 0)
            dst.Delay = def.delayMs;
        bool hasAnyClass = false;
        for (int c = 0; c < MAX_CLASS; ++c)
        {
            if (dst.RequireClass[c] != 0)
            {
                hasAnyClass = true;
                break;
            }
        }
        if (!hasAnyClass)
        {
            for (int c = 0; c < MAX_CLASS - 1; ++c)
                dst.RequireClass[c] = 1; // All classes except Rage Fighter
        }
        dst.SkillUseType = 0;
    }
}
} // namespace GameLogic::Skills::Hnmo
