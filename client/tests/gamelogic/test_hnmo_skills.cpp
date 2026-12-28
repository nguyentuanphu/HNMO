#include <doctest.h>

#include "Core/Platform/WinCompat.h"
#include "GameLogic/Skills/HnmoSkills.h"
#include "GameLogic/Skills/SkillDataRange.h"
#include "Data/GameData/SkillData/SkillStructs.h"
#include "UI/HUD/Skills/SkillIconAtlas.h"

SKILL_ATTRIBUTE* SkillAttribute = nullptr;

#include <cwchar>
#include <vector>

TEST_CASE("HNMO skills 700-727 are within MAX_SKILLS and populate SkillAttribute [gamelogic][skills]")
{
    using namespace GameLogic::Skills::Hnmo;

    CHECK(MAX_BMD_SKILLS == 650);
    CHECK(MAX_SKILLS >= 728);
    CHECK(kHnmoSkills.size() == 28);

    std::vector<SKILL_ATTRIBUTE> table(MAX_SKILLS);
    SKILL_ATTRIBUTE* prev = SkillAttribute;
    SkillAttribute = table.data();
    PopulateGlobalSkillAttributes();
    SkillAttribute = prev;

    for (int id = 700; id <= 727; ++id)
    {
        CHECK(IsHnmoSkill(id));
        CHECK(GameLogic::Skills::HasClientSkillData(id, MAX_SKILLS));
        const HnmoSkillDef* def = FindHnmoSkill(id);
        CHECK(def != nullptr);
        if (def == nullptr)
            continue;
        CHECK(table[id].Name[0] != L'\0');
        CHECK(table[id].Mana == def->mana);
        CHECK(table[id].AbilityGuage == def->ag);
        CHECK(table[id].Distance == static_cast<DWORD>(def->distance));
        CHECK(table[id].Delay == def->delayMs);
        CHECK(table[id].Damage == def->damage);
        CHECK(table[id].Level == def->level);
    }

    // Spot-check key values against new-skills.json
    CHECK(std::wcscmp(table[700].Name, L"Earth Splitter") == 0);
    CHECK(table[700].Mana == 30);
    CHECK(table[700].Delay == 3000);
    CHECK(std::wcscmp(table[718].Name, L"Earth Stomp") == 0);
    CHECK(FindHnmoSkill(718)->needsHorse == true);
    CHECK(std::wcscmp(table[727].Name, L"Quake Fist") == 0);
    CHECK(table[727].Mana == 80);
    CHECK(table[727].Delay == 8000);
}

TEST_CASE("Season 9 skills 618-621 populate missing names without overwriting BMD fields [gamelogic][skills][i536]")
{
    using namespace GameLogic::Skills::Hnmo;

    std::vector<SKILL_ATTRIBUTE> table(MAX_SKILLS);
    // Simulate Season 6.3 BMD having icons/class flags but blank names for 618-621, plus a localized 618 override.
    table[619].Magic_Icon = 123;
    table[619].RequireClass[1] = 1;
    std::wcsncpy(table[618].Name, L"Custom Protection", 31);

    SKILL_ATTRIBUTE* prev = SkillAttribute;
    SkillAttribute = table.data();
    PopulateGlobalSkillAttributes();
    SkillAttribute = prev;

    CHECK(std::wcscmp(table[618].Name, L"Custom Protection") == 0);
    CHECK(std::wcscmp(table[619].Name, L"Spell of Restriction") == 0);
    CHECK(std::wcscmp(table[620].Name, L"Spell of Pursuit") == 0);
    CHECK(std::wcscmp(table[621].Name, L"Shield-Burn") == 0);
    CHECK(table[619].Magic_Icon == 123);
    CHECK(table[619].RequireClass[1] == 1);
    CHECK(table[619].Mana == 30);
    CHECK(table[619].Distance == 3);
    CHECK(table[620].Mana == 30);
    CHECK(table[620].Distance == 0);
}

TEST_CASE("HNMO skills 700-727 resolve non-Master icons in SkillIconAtlas [gamelogic][skills]")
{
    using UI::Skills::Icon::Atlas;
    using UI::Skills::Icon::ResolveSkillIcon;
    using UI::Skills::Icon::SkillIcon;

    for (int id = 700; id <= 727; ++id)
    {
        const SkillIcon icon = ResolveSkillIcon({id, id, true});
        CHECK(icon.atlas != Atlas::None);
        CHECK(icon.atlas != Atlas::Master);
    }
}
