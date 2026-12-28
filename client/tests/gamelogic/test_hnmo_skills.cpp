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

TEST_CASE("Season 9 skills 618-621 are Season 9-only and localized EN/VI [gamelogic][skills][i536]")
{
    using namespace GameLogic::Skills::Hnmo;

    std::vector<SKILL_ATTRIBUTE> table(MAX_SKILLS);
    SKILL_ATTRIBUTE* prev = SkillAttribute;
    SkillAttribute = table.data();

    // Non-Season 9 realms (Season 6.3, Arena, Classic) must leave 618-621 blank.
    PopulateGlobalSkillAttributes(false, false);
    for (int id = 618; id <= 621; ++id)
    {
        CHECK(table[id].Name[0] == L'\0');
    }

    // Season 9 (English) populates 618-621 names (fixing Data_S9's "Shied-Burn" typo at 621) and delays.
    table[619].Magic_Icon = 123;
    std::wcsncpy(table[621].Name, L"Shied-Burn", 31);
    PopulateGlobalSkillAttributes(true, false);
    CHECK(std::wcscmp(table[618].Name, L"Spell of Protection") == 0);
    CHECK(std::wcscmp(table[619].Name, L"Spell of Restriction") == 0);
    CHECK(std::wcscmp(table[620].Name, L"Spell of Pursuit") == 0);
    CHECK(std::wcscmp(table[621].Name, L"Shield-Burn") == 0);
    CHECK(table[619].Magic_Icon == 123);
    CHECK(table[619].Mana == 30);
    CHECK(table[619].Distance == 3);
    CHECK(table[618].Delay == 60000);
    CHECK(table[619].Delay == 60000);
    CHECK(table[620].Delay == 120000);
    CHECK(table[621].Delay == 60000);
    CHECK(table[619].RequireClass[1] == 1);
    CHECK(table[619].RequireClass[6] == 0);

    // Season 9 (Vietnamese) populates localized Vietnamese names for 618-621.
    PopulateGlobalSkillAttributes(true, true);
    CHECK(std::wcscmp(table[618].Name, L"Ph\u00e9p thu\u1eadt b\u1ea3o v\u1ec7") == 0);
    CHECK(std::wcscmp(table[619].Name, L"Ph\u00e9p thu\u1eadt h\u1ea1n ch\u1ebf") == 0);
    CHECK(std::wcscmp(table[620].Name, L"Ph\u00e9p thu\u1eadt truy \u0111u\u1ed5i") == 0);
    CHECK(std::wcscmp(table[621].Name, L"Thi\u00eau Khi\u00ean") == 0);

    SkillAttribute = prev;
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
