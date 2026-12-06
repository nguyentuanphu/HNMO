// Tests of the rank 6-9 active master skills: which class learns each, how it is cast and which request carries it
// (the server's SkillsInitializer.RankEightActives and the web client's RANK_EIGHT_ACTIVES).

#include "stdafx.h"

#include "doctest.h"

#include "GameLogic/Party/PartyMemberSkill.h"
#include "GameLogic/Skills/MasterActiveSkills.h"
#include "GameLogic/Skills/SkillManager.h"

#include <array>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>

namespace Actives = GameLogic::Skills::MasterActives;
using Actives::CastShape;

namespace
{
struct Expected
{
    int number;
    ActionSkillType base;
    CastShape shape;
    std::vector<CLASS_TYPE> classes;
};

const std::vector<Expected>& AllActives()
{
    static const std::vector<Expected> all = {
        {344, AT_SKILL_BLOOD_STORM, CastShape::AreaAtTarget, {CLASS_KNIGHT, CLASS_DARK}},
        {346, AT_SKILL_BLOOD_STORM, CastShape::AreaAtTarget, {CLASS_KNIGHT, CLASS_DARK}},
        {495, AT_SKILL_EARTH_PRISON, CastShape::AreaAtTarget, {CLASS_WIZARD, CLASS_DARK}},
        {497, AT_SKILL_EARTH_PRISON, CastShape::AreaAtTarget, {CLASS_WIZARD, CLASS_DARK}},
        {521, AT_SKILL_IRON_DEFENSE, CastShape::SelfBuff, {CLASS_DARK_LORD}},
        {524, AT_SKILL_IRON_DEFENSE, CastShape::SelfBuff, {CLASS_DARK_LORD}},
        {425, AT_SKILL_CURE, CastShape::FriendlyOrSelf, {CLASS_ELF}},
        {426, AT_SKILL_PARTY_HEALING, CastShape::FriendlyOrSelf, {CLASS_ELF}},
        {429, AT_SKILL_PARTY_HEALING, CastShape::FriendlyOrSelf, {CLASS_ELF}},
        {430, AT_SKILL_BLESS, CastShape::FriendlyOrSelf, {CLASS_ELF}},
        {433, AT_SKILL_BLESS, CastShape::FriendlyOrSelf, {CLASS_ELF}},
        {427, AT_SKILL_POISON_ARROW, CastShape::EnemyTarget, {CLASS_ELF}},
        {434, AT_SKILL_POISON_ARROW, CastShape::EnemyTarget, {CLASS_ELF}},
        {432, AT_SKILL_SUMMON_SATYROS, CastShape::Summon, {CLASS_ELF}},
        {461, AT_SKILL_BLIND, CastShape::EnemyTarget, {CLASS_SUMMONER}},
        {463, AT_SKILL_BLIND, CastShape::EnemyTarget, {CLASS_SUMMONER}},
        {565, AT_SKILL_BLOOD_HOWLING, CastShape::SelfBuff, {CLASS_RAGEFIGHTER}},
        {567, AT_SKILL_BLOOD_HOWLING, CastShape::SelfBuff, {CLASS_RAGEFIGHTER}},
    };
    return all;
}

constexpr std::array<CLASS_TYPE, 7> BaseClasses = {
    CLASS_WIZARD, CLASS_KNIGHT, CLASS_ELF, CLASS_DARK, CLASS_DARK_LORD, CLASS_SUMMONER, CLASS_RAGEFIGHTER};

bool Contains(const std::vector<CLASS_TYPE>& classes, CLASS_TYPE c)
{
    for (const CLASS_TYPE each : classes)
    {
        if (each == c)
        {
            return true;
        }
    }
    return false;
}

// The skill names of a client skill file (each record XOR'ed with FC CF AB; the name is its first 32 bytes).
std::vector<std::string> SkillNames(const std::filesystem::path& file, std::size_t recordSize)
{
    std::ifstream in(file, std::ios::binary);
    std::vector<char> bytes((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());
    constexpr std::array<std::uint8_t, 3> key = {0xFC, 0xCF, 0xAB};
    std::vector<std::string> names;
    for (std::size_t offset = 0; offset + recordSize <= bytes.size(); offset += recordSize)
    {
        std::string name;
        for (std::size_t i = 0; i < 32; ++i)
        {
            const char ch = static_cast<char>(static_cast<std::uint8_t>(bytes[offset + i]) ^ key[i % 3]);
            if (ch == '\0')
            {
                break;
            }
            name.push_back(ch);
        }
        names.push_back(name);
    }
    return names;
}
} // namespace

TEST_CASE("every rank 6-9 active skill and strengthener casts as its active skill [gamelogic][skills]")
{
    for (const Expected& e : AllActives())
    {
        CAPTURE(e.number);
        CHECK(Actives::IsMasterActive(e.number));
        CHECK(Actives::BaseOf(e.number) == e.base);
        CHECK(Actives::ShapeOf(e.number) == e.shape);
        CHECK(gSkillManager.MasterSkillToBaseSkillIndex(static_cast<ActionSkillType>(e.number)) == e.base);
    }
}

TEST_CASE("the enum values are the server's skill numbers [gamelogic][skills]")
{
    CHECK(AT_SKILL_BLOOD_STORM == 344);
    CHECK(AT_SKILL_BLOOD_STORM_STR == 346);
    CHECK(AT_SKILL_CURE == 425);
    CHECK(AT_SKILL_PARTY_HEALING == 426);
    CHECK(AT_SKILL_POISON_ARROW == 427);
    CHECK(AT_SKILL_PARTY_HEALING_STR == 429);
    CHECK(AT_SKILL_BLESS == 430);
    CHECK(AT_SKILL_SUMMON_SATYROS == 432);
    CHECK(AT_SKILL_BLESS_STR == 433);
    CHECK(AT_SKILL_POISON_ARROW_STR == 434);
    CHECK(AT_SKILL_BLIND == 461);
    CHECK(AT_SKILL_BLIND_STR == 463);
    CHECK(AT_SKILL_EARTH_PRISON == 495);
    CHECK(AT_SKILL_EARTH_PRISON_STR == 497);
    CHECK(AT_SKILL_IRON_DEFENSE == 521);
    CHECK(AT_SKILL_IRON_DEFENSE_STR == 524);
    CHECK(AT_SKILL_BLOOD_HOWLING == 565);
    CHECK(AT_SKILL_BLOOD_HOWLING_STR == 567);
}

TEST_CASE("each rank 6-9 active skill is cast only by the classes the server gives it [gamelogic][skills]")
{
    for (const Expected& e : AllActives())
    {
        for (const CLASS_TYPE c : BaseClasses)
        {
            CAPTURE(e.number);
            CAPTURE(static_cast<int>(c));
            CHECK(Actives::IsLearnedBy(e.number, c) == Contains(e.classes, c));
        }
    }
}

TEST_CASE("only Blood Storm and Earth Prison go out as area requests [gamelogic][skills]")
{
    for (const Expected& e : AllActives())
    {
        CAPTURE(e.number);
        CHECK(Actives::UsesAreaRequest(e.number) == (e.shape == CastShape::AreaAtTarget));
    }
}

TEST_CASE("the cast range is the server's, the data's when that is larger [gamelogic][skills]")
{
    // Earth Prison's skill data says 0; the server lets it land 3 tiles away.
    CHECK(Actives::CastRange(AT_SKILL_EARTH_PRISON, 0.f) == doctest::Approx(3.f));
    CHECK(Actives::CastRange(AT_SKILL_BLOOD_STORM_STR, 3.f) == doctest::Approx(3.f));
    CHECK(Actives::CastRange(AT_SKILL_POISON_ARROW, 6.f) == doctest::Approx(6.f));
    CHECK(Actives::CastRange(AT_SKILL_BLIND, 3.f) == doctest::Approx(3.f));
    CHECK(Actives::CastRange(AT_SKILL_CURE, 6.f) == doctest::Approx(6.f));
    // A dark horse adds 2 to the data's distance.
    CHECK(Actives::CastRange(AT_SKILL_BLOOD_STORM, 5.f) == doctest::Approx(5.f));
    CHECK(Actives::ServerCastRange(AT_SKILL_IRON_DEFENSE) == 0);
    CHECK(Actives::ServerCastRange(AT_SKILL_BLOOD_HOWLING_STR) == 0);
    CHECK(Actives::ServerCastRange(AT_SKILL_SUMMON_SATYROS) == 0);
}

TEST_CASE("weapons and auto attack of the rank 6-9 active skills [gamelogic][skills]")
{
    CHECK(Actives::NeedsMeleeWeapon(AT_SKILL_BLOOD_STORM));
    CHECK(Actives::NeedsMeleeWeapon(AT_SKILL_BLOOD_STORM_STR));
    CHECK_FALSE(Actives::NeedsMeleeWeapon(AT_SKILL_EARTH_PRISON));
    CHECK(Actives::NeedsBow(AT_SKILL_POISON_ARROW));
    CHECK(Actives::NeedsBow(AT_SKILL_POISON_ARROW_STR));
    CHECK_FALSE(Actives::NeedsBow(AT_SKILL_BLESS));

    CHECK(Actives::KeepsAutoAttack(AT_SKILL_BLOOD_STORM));
    CHECK(Actives::KeepsAutoAttack(AT_SKILL_EARTH_PRISON_STR));
    CHECK(Actives::KeepsAutoAttack(AT_SKILL_POISON_ARROW));
    CHECK_FALSE(Actives::KeepsAutoAttack(AT_SKILL_IRON_DEFENSE));
    CHECK_FALSE(Actives::KeepsAutoAttack(AT_SKILL_BLIND));
    CHECK_FALSE(Actives::KeepsAutoAttack(AT_SKILL_PARTY_HEALING));
}

TEST_CASE("the elf's Cure, Party Healing and Bless can be cast through a party card [gamelogic][skills][party]")
{
    for (const Expected& e : AllActives())
    {
        CAPTURE(e.number);
        const bool friendly = e.shape == CastShape::FriendlyOrSelf;
        CHECK(Actives::TargetsPartyMember(e.number) == friendly);
        CHECK(GameLogic::Party::IsPartyMemberSkill(CLASS_ELF, static_cast<ActionSkillType>(e.number)) == friendly);
    }
}

TEST_CASE("other skills are no rank 6-9 active skill [gamelogic][skills]")
{
    for (const int other : {0, 41, 330, 343, 345, 347, 428, 431, 435, 462, 496, 520, 522, 566, 568})
    {
        CAPTURE(other);
        CHECK_FALSE(Actives::IsMasterActive(other));
        CHECK(Actives::ShapeOf(other) == CastShape::None);
        CHECK(Actives::ServerCastRange(other) == 0);
        for (const CLASS_TYPE c : BaseClasses)
        {
            CHECK_FALSE(Actives::IsLearnedBy(other, c));
        }
    }
}

TEST_CASE("both realms' skill data name every rank 6-9 active skill [gamelogic][skills][data]")
{
    // Season 6.3 data: 108-byte records; Season 9 data: 112-byte records (650 each).
    const std::filesystem::path bin = std::filesystem::path(MU_TEST_DATA_DIR).parent_path();
    struct Realm
    {
        std::filesystem::path file;
        std::size_t recordSize;
    };
    for (const Realm& realm : {Realm{bin / "Data" / "Local" / "Eng" / "skill_eng.bmd", 108},
                               Realm{bin / "Data_S9" / "Local" / "Eng" / "skill_eng.bmd", 112}})
    {
        CAPTURE(realm.file.string());
        REQUIRE(std::filesystem::exists(realm.file));
        const std::vector<std::string> names = SkillNames(realm.file, realm.recordSize);
        REQUIRE(names.size() >= 650);
        CHECK(names[AT_SKILL_BLOOD_STORM] == "Blood Storm");
        CHECK(names[AT_SKILL_EARTH_PRISON] == "Earth Prison");
        CHECK(names[AT_SKILL_CURE] == "Cure");
        CHECK(names[AT_SKILL_PARTY_HEALING] == "Party Healing");
        CHECK(names[AT_SKILL_BLESS] == "Bless");
        CHECK(names[AT_SKILL_POISON_ARROW] == "Poison Arrow");
        CHECK(names[AT_SKILL_SUMMON_SATYROS] == "Summon Satyros");
        CHECK(names[AT_SKILL_BLIND] == "Blind");
        CHECK(names[AT_SKILL_BLOOD_HOWLING] == "Blood Howling");
        // Iron Defense's name carries a trailing space in both files.
        CHECK(names[AT_SKILL_IRON_DEFENSE].rfind("Iron Defense", 0) == 0);
        for (const Expected& e : AllActives())
        {
            CAPTURE(e.number);
            CHECK_FALSE(names[e.number].empty());
        }
    }
}

TEST_CASE("a strengthener behaves exactly as its active skill but keeps its own number [gamelogic][skills]")
{
    for (const Actives::Entry& row : Actives::Table)
    {
        CAPTURE(static_cast<int>(row.number));
        const Actives::Entry* base = Actives::Find(row.base);
        REQUIRE(base != nullptr);
        CHECK(base->base == row.base);
        CHECK(row.classes == base->classes);
        CHECK(row.shape == base->shape);
        CHECK(row.weapon == base->weapon);
        CHECK(row.serverRange == base->serverRange);
        CHECK(row.keepsAutoAttack == base->keepsAutoAttack);
        CHECK(row.action == base->action);
        CHECK(row.look == base->look);
        // The learned number is what goes on the wire: it fits the requests' 16-bit SkillId and is above 255, so a
        // one-byte skill field would cut it.
        CHECK(static_cast<int>(row.number) > 255);
        CHECK(static_cast<int>(row.number) <= 0xFFFF);
    }
    CHECK(Actives::Table.size() == AllActives().size());
}

TEST_CASE("the caster's action and the effect of each rank 6-9 active skill [gamelogic][skills]")
{
    using Actives::CasterAction;
    using Actives::Look;
    CHECK(Actives::ActionOf(AT_SKILL_BLOOD_STORM_STR) == CasterAction::Wheel);
    CHECK(Actives::ActionOf(AT_SKILL_EARTH_PRISON) == CasterAction::Magic);
    CHECK(Actives::ActionOf(AT_SKILL_IRON_DEFENSE) == CasterAction::Vitality);
    CHECK(Actives::ActionOf(AT_SKILL_BLOOD_HOWLING_STR) == CasterAction::Roar);
    CHECK(Actives::ActionOf(AT_SKILL_POISON_ARROW) == CasterAction::BowShot);
    CHECK(Actives::ActionOf(AT_SKILL_BLIND_STR) == CasterAction::Curse);
    CHECK(Actives::ActionOf(AT_SKILL_CURE) == CasterAction::Magic);
    CHECK(Actives::ActionOf(41) == CasterAction::None);

    CHECK(Actives::LookOf(AT_SKILL_BLOOD_STORM) == Look::BloodStorm);
    CHECK(Actives::LookOf(AT_SKILL_EARTH_PRISON_STR) == Look::EarthPrison);
    CHECK(Actives::LookOf(AT_SKILL_IRON_DEFENSE_STR) == Look::IronDefense);
    CHECK(Actives::LookOf(AT_SKILL_CURE) == Look::Cure);
    CHECK(Actives::LookOf(AT_SKILL_PARTY_HEALING_STR) == Look::PartyHealing);
    CHECK(Actives::LookOf(AT_SKILL_BLESS_STR) == Look::Bless);
    CHECK(Actives::LookOf(AT_SKILL_POISON_ARROW_STR) == Look::PoisonArrow);
    CHECK(Actives::LookOf(AT_SKILL_SUMMON_SATYROS) == Look::Summon);
    CHECK(Actives::LookOf(AT_SKILL_BLIND) == Look::Blind);
    CHECK(Actives::LookOf(AT_SKILL_BLOOD_HOWLING) == Look::BloodHowling);
    CHECK(Actives::LookOf(41) == Look::None);
}

TEST_CASE("the key each rank 6-9 active skill is sent to [gamelogic][skills]")
{
    constexpr int hero = 100;
    constexpr int other = 200;

    // Iron Defense and Blood Howling only ever go to the caster, whatever is selected.
    for (const int skill : {AT_SKILL_IRON_DEFENSE, AT_SKILL_IRON_DEFENSE_STR, AT_SKILL_BLOOD_HOWLING, AT_SKILL_BLOOD_HOWLING_STR})
    {
        CAPTURE(skill);
        CHECK(Actives::TargetKeyFor(skill, hero, true, true, other) == hero);
        CHECK(Actives::TargetKeyFor(skill, hero, false, false, -1) == hero);
    }
    // The Satyros is called next to the elf.
    CHECK(Actives::TargetKeyFor(AT_SKILL_SUMMON_SATYROS, hero, true, false, other) == hero);

    // Cure, Party Healing and Bless go to the selected player, else to the caster: the server takes any player, the
    // caster included (TargetedSkill, Explicit / Player). (The web client's plan marks them targetSelf, but that is
    // only its fallback: a selected player wins there too, as they are party-member skills.)
    for (const int skill : {AT_SKILL_CURE, AT_SKILL_PARTY_HEALING, AT_SKILL_PARTY_HEALING_STR, AT_SKILL_BLESS, AT_SKILL_BLESS_STR})
    {
        CAPTURE(skill);
        CHECK(Actives::TargetKeyFor(skill, hero, true, false, other) == other);
        CHECK(Actives::TargetKeyFor(skill, hero, false, true, other) == hero);
        CHECK(Actives::TargetKeyFor(skill, hero, false, false, -1) == hero);
    }

    // Poison Arrow and Blind need an attackable target; without one nothing is sent.
    for (const int skill : {AT_SKILL_POISON_ARROW, AT_SKILL_POISON_ARROW_STR, AT_SKILL_BLIND, AT_SKILL_BLIND_STR})
    {
        CAPTURE(skill);
        CHECK(Actives::TargetKeyFor(skill, hero, false, true, other) == other);
        CHECK(Actives::TargetKeyFor(skill, hero, true, false, other) == -1);
        CHECK(Actives::TargetKeyFor(skill, hero, false, false, -1) == -1);
    }

    // The area skills don't go out as a TargetedSkill.
    CHECK(Actives::TargetKeyFor(AT_SKILL_BLOOD_STORM, hero, false, true, other) == -1);
    CHECK(Actives::TargetKeyFor(AT_SKILL_EARTH_PRISON_STR, hero, false, true, other) == -1);
}

TEST_CASE("the skill distance the client walks and aims by is never below the server's range [gamelogic][skills]")
{
    // GetSkillDistance passes the skill data's distance through CastRange (the skill table isn't loaded in a unit test,
    // so CastRange is what is checked). Earth Prison's data says 0: without the server's 3 the hero would walk onto the
    // target and never cast.
    for (const Actives::Entry& row : Actives::Table)
    {
        CAPTURE(static_cast<int>(row.number));
        CHECK(Actives::CastRange(row.number, 0.f) == doctest::Approx(static_cast<float>(row.serverRange)));
        CHECK(Actives::CastRange(row.number, 8.f) == doctest::Approx(8.f));
    }
    // Other skills keep the data's distance, 0 included.
    CHECK(Actives::CastRange(AT_SKILL_TELEPORT, 0.f) == doctest::Approx(0.f));
    CHECK(Actives::CastRange(41, 4.f) == doctest::Approx(4.f));
}
