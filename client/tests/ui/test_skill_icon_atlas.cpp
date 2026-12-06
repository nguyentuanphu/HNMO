#include <doctest.h>

#include "Core/Platform/WinCompat.h" // BYTE, used by _enum.h
#include "Core/Globals/_enum.h"
#include "UI/HUD/Skills/SkillIconAtlas.h"
#include "UI/HUD/Skills/MasterSkillTreeLayout.h"
#include "GameLogic/Skills/MasterActiveSkills.h"
#include "GameLogic/Skills/SkillHotkeyConfiguration.h"

#include <array>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <string>
#include <vector>

using namespace UI::Skills::Icon;

namespace
{
SkillIconSource Plain(int skillType)
{
    return {.skillType = skillType, .skillUseType = SKILL_USE_TYPE_NONE, .magicIcon = 0, .usable = true};
}

SkillIconSource Grey(int skillType)
{
    return {.skillType = skillType, .skillUseType = SKILL_USE_TYPE_NONE, .magicIcon = 0, .usable = false};
}

void CheckCell(const SkillIcon& icon, Atlas atlas, int column, int row)
{
    CHECK(icon.atlas == atlas);
    CHECK(icon.column == column);
    CHECK(icon.row == row);
}
} // namespace

TEST_CASE("skill 0 has no icon [ui][skills]")
{
    const SkillIcon icon = ResolveSkillIcon(Plain(0));
    CHECK(icon.atlas == Atlas::None);
    CHECK(IconSpriteName(icon).empty());
}

TEST_CASE("early skills count through the first atlas eight per row [ui][skills]")
{
    // Falling Slash 19 -> cell 18, Death Stab 43 -> cell 42.
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_FALLING_SLASH)), Atlas::Skill1, 2, 2);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_DEATHSTAB)), Atlas::Skill1, 2, 5);
    CHECK(IconSpriteName(ResolveSkillIcon(Plain(AT_SKILL_FALLING_SLASH))) == "skill-icon-skill1-lit-2-2");
    CHECK(IconSpriteName(ResolveSkillIcon(Grey(AT_SKILL_FALLING_SLASH))) == "skill-icon-skill1-grey-2-2");
}

TEST_CASE("master strengtheners draw their Magic_Icon cell from the master atlas [ui][skills]")
{
    const SkillIcon cyclone = ResolveSkillIcon(
        {.skillType = AT_SKILL_CYCLONE_STR, .skillUseType = SKILL_USE_TYPE_MASTER, .magicIcon = 137, .usable = true});
    CheckCell(cyclone, Atlas::Master, 12, 5);
    CHECK(IconSpriteName(cyclone) == "master-icon-lit-137");

    const SkillIcon twisting = ResolveSkillIcon({.skillType = AT_SKILL_TWISTING_SLASH_STR,
                                                 .skillUseType = SKILL_USE_TYPE_MASTER,
                                                 .magicIcon = 26,
                                                 .usable = false});
    CHECK(IconSpriteName(twisting) == "master-icon-grey-26");
}

TEST_CASE("pet commands and the Fenrir storm use the command atlas [ui][skills]")
{
    CheckCell(ResolveSkillIcon(Plain(AT_PET_COMMAND_DEFAULT)), Atlas::Command, 0, 0);
    CheckCell(ResolveSkillIcon(Plain(AT_PET_COMMAND_DEFAULT + 3)), Atlas::Command, 3, 0);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_PLASMA_STORM_FENRIR)), Atlas::Command, 4, 0);
    CHECK(IconSpriteName(ResolveSkillIcon(Grey(AT_PET_COMMAND_DEFAULT + 1))) == "skill-icon-command-grey-1-0");
}

TEST_CASE("summoner skills sit on the second atlas's fourth row [ui][skills]")
{
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_ALICE_DRAINLIFE)), Atlas::Skill2, 0, 3);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_ALICE_SLEEP)), Atlas::Skill2, 4, 3);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_ALICE_BERSERKER)), Atlas::Skill2, 10, 3);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_ALICE_ENERVATION)), Atlas::Skill2, 9, 3);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_SUMMON_EXPLOSION)), Atlas::Skill2, 6, 3);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_SUMMON_POLLUTION)), Atlas::Skill2, 11, 3);
}

TEST_CASE("Strike of Destruction has its own cell, not its number's [ui][skills]")
{
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_STRIKE_OF_DESTRUCTION)), Atlas::Skill2, 7, 2);
}

TEST_CASE("master active skills count Magic_Icon twelve per row from row four [ui][skills]")
{
    CheckCell(ResolveSkillIcon({.skillType = AT_SKILL_SPIRAL_SLASH,
                                .skillUseType = SKILL_USE_TYPE_MASTERACTIVE,
                                .magicIcon = 13,
                                .usable = true}),
              Atlas::Skill2, 1, 5);
}

TEST_CASE("rage fighter skills use the third atlas twelve per row [ui][skills]")
{
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_KILLING_BLOW)), Atlas::Skill3, 0, 0);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_KILLING_BLOW + 13)), Atlas::Skill3, 1, 1);
}

TEST_CASE("skills from Spiral Slash on use the second atlas eight per row [ui][skills]")
{
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_SPIRAL_SLASH)), Atlas::Skill2, 0, 0);
    CheckCell(ResolveSkillIcon(Plain(AT_SKILL_SPIRAL_SLASH + 10)), Atlas::Skill2, 2, 1);
}

namespace
{
std::string ReadText(const std::filesystem::path& path)
{
    std::ifstream file(path, std::ios::binary);
    return {std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>()};
}

// SKILL_ATTRIBUTE::Magic_Icon of a skill in Data/Local/Eng/skill_eng.bmd: 650 records of 108 bytes, each XORed with
// the 3-byte BuxConvert key restarting at the record, the icon a 16-bit value at byte 92 (SkillStructs.h).
int MagicIconInSkillData(const std::string& data, int skill)
{
    constexpr int kRecord = 108;
    constexpr unsigned char kKey[3] = {0xFC, 0xCF, 0xAB};
    const auto at = [&](int offset)
    { return static_cast<unsigned char>(data[skill * kRecord + offset]) ^ kKey[offset % 3]; };
    return at(92) | (at(93) << 8);
}
} // namespace

TEST_CASE("every rank 6-9 active skill names a sprite with art in both bundled themes [ui][skills]")
{
    // The Season 6.3 atlas prints "463", "524", "565" and "567" in these skills' cells instead of an icon; their
    // sprites come from the Season 9 atlas.
    const std::string skillData = ReadText(std::filesystem::path(MU_BIN_DIR) / "Data/Local/Eng/skill_eng.bmd");
    REQUIRE(skillData.size() == 650u * 108u + 4u);

    const std::filesystem::path rmlui(MU_RMLUI_DIR);
    const std::array<std::string, 2> sheets = {ReadText(rmlui / "themes/legacy/master_skill_icons.rcss"),
                                               ReadText(rmlui / "themes/modern/master_skill_icons.rcss")};
    // The sheets' src paths are relative to the theme folder.
    CHECK(std::filesystem::exists(std::filesystem::path(MU_BIN_DIR) / "Data_S9/Interface/new_Master_Icon.OZJ"));
    CHECK(std::filesystem::exists(std::filesystem::path(MU_BIN_DIR) / "Data_S9/Interface/new_Master_non_Icon.OZJ"));

    constexpr int skills[] = {344, 346, 495, 497, 521, 524, 425, 426, 429, 430, 433, 427, 434, 432, 461, 463, 565, 567};
    for (const int skill : skills)
    {
        CAPTURE(skill);
        const int magicIcon = MagicIconInSkillData(skillData, skill);
        for (const bool usable : {true, false})
        {
            const std::string sprite = IconSpriteName(ResolveSkillIcon(
                {.skillType = skill, .skillUseType = SKILL_USE_TYPE_MASTERACTIVE, .magicIcon = magicIcon, .usable = usable}));
            CAPTURE(sprite);
            for (const std::string& sheet : sheets)
            {
                CHECK(sheet.find("\t" + sprite + ":") != std::string::npos);
            }
        }
    }

    CHECK(UI::Skills::MasterTree::IsSeasonNineOnlyIconCell(MagicIconInSkillData(skillData, 463)));
    CHECK(UI::Skills::MasterTree::IsSeasonNineOnlyIconCell(MagicIconInSkillData(skillData, 524)));
    CHECK(UI::Skills::MasterTree::IsSeasonNineOnlyIconCell(MagicIconInSkillData(skillData, 567)));
    CHECK_FALSE(UI::Skills::MasterTree::IsSeasonNineOnlyIconCell(MagicIconInSkillData(skillData, 344)));
}

namespace
{
// A little-endian field of a skill's record in skill_eng.bmd (same XOR key as MagicIconInSkillData).
int SkillDataField(const std::string& data, int skill, int offset, int bytes)
{
    constexpr int kRecord = 108;
    constexpr unsigned char kKey[3] = {0xFC, 0xCF, 0xAB};
    int value = 0;
    for (int i = bytes - 1; i >= 0; --i)
        value = (value << 8) | (static_cast<unsigned char>(data[skill * kRecord + offset + i]) ^ kKey[(offset + i) % 3]);
    return value;
}
} // namespace

TEST_CASE("the 18 rank 6-9 active skills: skill data, base skill, cooldown and hotkey number agree [ui][skills]")
{
    // The desktop client loads Data/Local/<lang>/Skill_<lang>.bmd in both Realms (OpenBasicData()), so these are the
    // numbers its tooltip (name, cooldown) and the hotbar's cooldown sweep (SkillAttribute::Delay) use.
    const std::string skillData = ReadText(std::filesystem::path(MU_BIN_DIR) / "Data/Local/Eng/skill_eng.bmd");
    REQUIRE(skillData.size() == 650u * 108u + 4u);

    struct Expected
    {
        int skill;
        // The server's SkillDelays (server/src/GameLogic/SkillDelays.cs); Summon Satyros has none. Cure's own plug-in
        // (CureSkillPlugIn) also holds it back for 20 s, which the skill data doesn't know: see the hotbar audit.
        int delayMs;
        // The mana and AG the server charges at level 0 (SkillsInitializer.RankEightActives.cs, the server suites'
        // ManaUsage and BPUsage): the tooltip shows them and the client checks them before a cast.
        int mana;
        int ag;
    };
    constexpr Expected skills[] = {
        {344, 10'000, 87, 29},   {346, 10'000, 87, 29},   {495, 10'000, 180, 15},   {497, 10'000, 198, 17},
        {521, 60'000, 64, 29},   {524, 60'000, 70, 31},   {425, 3'000, 72, 10},     {426, 10'000, 66, 12},
        {429, 10'000, 72, 13},   {430, 3'000, 108, 18},   {433, 3'000, 118, 20},    {427, 10'000, 22, 27},
        {434, 10'000, 24, 29},   {432, 0, 525, 52},       {461, 10'000, 115, 25},   {463, 10'000, 126, 27},
        {565, 120'000, 100, 200}, {567, 120'000, 110, 220},
    };
    REQUIRE(std::size(skills) == GameLogic::Skills::MasterActives::Table.size());

    for (const Expected& expected : skills)
    {
        CAPTURE(expected.skill);
        const auto* entry = GameLogic::Skills::MasterActives::Find(expected.skill);
        REQUIRE(entry != nullptr);

        // SkillUseType (byte 75) is the master active type, so the icon comes from the master atlas.
        CHECK(SkillDataField(skillData, expected.skill, 75, 1) == SKILL_USE_TYPE_MASTERACTIVE);
        // SkillBrand (byte 76) names the base skill of a strengthener, the same base the cast table uses.
        const int brand = SkillDataField(skillData, expected.skill, 76, 4);
        if (entry->base == entry->number)
            CHECK(brand == 0);
        else
            CHECK(brand == static_cast<int>(entry->base));
        // Delay (byte 64): the tooltip's cooldown line and the hotbar sweep match the server's skill delay.
        CHECK(SkillDataField(skillData, expected.skill, 64, 4) == expected.delayMs);
        // Mana (byte 54) and AG (byte 56): the client's numbers are the server's (Blood Storm Strengthener's data said
        // 95 / 31 while the server charged 87 / 29).
        CHECK(SkillDataField(skillData, expected.skill, 54, 2) == expected.mana);
        CHECK(SkillDataField(skillData, expected.skill, 56, 2) == expected.ag);

        // The skill keeps its full 16-bit number through the hotkey configuration the server stores.
        namespace Hotkeys = GameLogic::Skills::HotkeyConfiguration;
        const auto bytes = Hotkeys::Encode(static_cast<std::uint16_t>(expected.skill));
        CHECK(Hotkeys::SkillNumber(bytes[0], bytes[1]) == expected.skill);
        CHECK(Hotkeys::IsAssigned(Hotkeys::SkillNumber(bytes[0], bytes[1])));

        // A strengthener has its own icon cell, not its base skill's.
        if (entry->base != entry->number)
            CHECK(MagicIconInSkillData(skillData, expected.skill) != MagicIconInSkillData(skillData, entry->base));
    }
}

TEST_CASE("an empty skill slot draws no icon and names no sprite [ui][skills]")
{
    const SkillIcon none = ResolveSkillIcon({.skillType = 0, .skillUseType = SKILL_USE_TYPE_MASTERACTIVE, .magicIcon = 163});
    CHECK(none.atlas == Atlas::None);
    CHECK(IconSpriteName(none).empty());
}
