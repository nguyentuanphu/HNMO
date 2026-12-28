// doctest unit tests for the control socket's `target` field.
//
// Run: ctest --test-dir <build directory> --build-config Release -R "Control targets"

#include "stdafx.h"

#include "doctest.h"

#include "App/Control/ControlProtocol.h"
#include "App/Control/ControlCommands.h"
#include "App/Control/ControlTargets.h"
#include "Engine/AI/ZzzAI.h"
#include "Engine/Object/ZzzCharacter.h"

#include "json.hpp"

#include <cstddef>
#include <cwchar>
#include <map>
#include <string>
#include <vector>

using App::Control::Request;
using App::Control::Targets::ReadMonsterNumber;
using App::Control::Targets::ResolveTarget;
using App::Control::Targets::TargetLookup;

namespace
{
constexpr int HeroKey = 1;
constexpr int HeroX = 100;
constexpr int HeroY = 100;

// The fields of the request's `target` object, as the commands read them.
std::map<std::string, std::string> TargetFields(const char* line)
{
    const Request request = Request::Parse(line);
    std::map<std::string, std::string> fields;
    REQUIRE(request.GetStringMap("target", fields));
    return fields;
}

// The lookup of an attack on {"monster": <number>}, with the key it found.
TargetLookup ResolveMonster(int number, int& key)
{
    const std::string line = R"({"cmd":"attack","target":{"monster":)" + std::to_string(number) + "}}";
    return ResolveTarget(Request::Parse(line), key);
}

// A character table of the test's own in place of the game's, with the hero
// in its first slot.
class CharacterTableScope
{
public:
    CharacterTableScope()
        : m_characters(MAX_CHARACTERS_CLIENT), m_previousCharacters(CharactersClient), m_previousHero(Hero)
    {
        CharactersClient = m_characters.data();
        CHARACTER& hero = Place(HeroKey, HeroX, HeroY);
        hero.Object.Kind = KIND_PLAYER;
        Hero = &hero;
    }

    ~CharacterTableScope()
    {
        CharactersClient = m_previousCharacters;
        Hero = m_previousHero;
    }

    CharacterTableScope(const CharacterTableScope&) = delete;
    CharacterTableScope& operator=(const CharacterTableScope&) = delete;

    // A living character of this object kind and monster number, `x` and `y`
    // tiles away from the hero.
    CHARACTER& Add(int key, int kind, EMonsterType number, int x, int y)
    {
        CHARACTER& character = Place(key, HeroX + x, HeroY + y);
        character.Object.Kind = kind;
        character.MonsterIndex = number;
        return character;
    }

private:
    CHARACTER& Place(int key, int x, int y)
    {
        CHARACTER& character = m_characters[m_count++];
        character.Key = static_cast<SHORT>(key);
        character.Object.Live = true;
        character.PositionX = x;
        character.PositionY = y;
        return character;
    }

    std::vector<CHARACTER> m_characters;
    CHARACTER* m_previousCharacters;
    CHARACTER* m_previousHero;
    std::size_t m_count = 0;
};
} // namespace

TEST_CASE("Control targets read a monster number [network][control-targets]")
{
    int number = -1;

    CHECK(ReadMonsterNumber(TargetFields(R"({"cmd":"attack","target":{"monster":251}})"), number));
    CHECK(number == 251);
    CHECK(ReadMonsterNumber(TargetFields(R"({"cmd":"attack","target":{"monster":0}})"), number));
    CHECK(number == 0);
    CHECK(ReadMonsterNumber(TargetFields(R"({"cmd":"attack","target":{"monster":1023}})"), number));
    CHECK(number == 1023);
    // Python's json writes a float like this; the id form (GetInt) takes it too.
    CHECK(ReadMonsterNumber(TargetFields(R"({"cmd":"attack","target":{"monster":251.0}})"), number));
    CHECK(number == 251);
    // The fields keep a JSON string as it is, so it reads like the number.
    CHECK(ReadMonsterNumber(TargetFields(R"({"cmd":"attack","target":{"monster":"235"}})"), number));
    CHECK(number == 235);
}

TEST_CASE("Control targets refuse anything else as a monster number [network][control-targets]")
{
    int number = 7;
    for (const char* line : {
             R"({"cmd":"attack","target":{"monster":1024}})",
             R"({"cmd":"attack","target":{"monster":-1}})",
             R"({"cmd":"attack","target":{"monster":251.5}})",
             R"({"cmd":"attack","target":{"monster":"251."}})",
             R"({"cmd":"attack","target":{"monster":"251x"}})",
             R"({"cmd":"attack","target":{"monster":"Hanzo"}})",
             R"({"cmd":"attack","target":{"monster":null}})",
             R"({"cmd":"attack","target":{"monster":251,"name":"Hanzo"}})",
             R"({"cmd":"attack","target":{"number":251}})",
             R"({"cmd":"attack","target":{}})",
         })
    {
        CAPTURE(line);
        CHECK_FALSE(ReadMonsterNumber(TargetFields(line), number));
        CHECK(number == 7);
    }
}

TEST_CASE("Control targets answer a malformed monster target as malformed [network][control-targets]")
{
    const Request request = Request::Parse(R"({"cmd":"attack","target":{"monster":5000}})");
    int key = 0;

    CHECK(App::Control::Targets::ResolveTarget(request, key) == App::Control::Targets::TargetLookup::Malformed);
    CHECK(key == -1);
}

TEST_CASE("Control targets find a monster and an NPC by their number [network][control-targets]")
{
    CharacterTableScope characters;
    characters.Add(101, KIND_MONSTER, MONSTER_SPIDER, 3, 0);
    characters.Add(102, KIND_NPC, MONSTER_HANZO_THE_BLACKSMITH, 0, 2);
    int key = 0;

    CHECK(ResolveMonster(MONSTER_SPIDER, key) == TargetLookup::Found);
    CHECK(key == 101);
    CHECK(ResolveMonster(MONSTER_HANZO_THE_BLACKSMITH, key) == TargetLookup::Found);
    CHECK(key == 102);
    CHECK(ResolveMonster(MONSTER_BUDGE_DRAGON, key) == TargetLookup::NotInView);
    CHECK(key == -1);
}

TEST_CASE("Control targets do not find traps, other objects or players by their number [network][control-targets]")
{
    CharacterTableScope characters;
    characters.Add(101, KIND_TRAP, MONSTER_LANCE_TRAP, 1, 0);
    characters.Add(102, KIND_TMP, MONSTER_CHERRY_BLOSSOM_TREE, 2, 0);
    // A summon is a player with the monster number of what it looks like.
    characters.Add(103, KIND_PLAYER, MONSTER_GOBLIN, 3, 0);

    for (const EMonsterType number : {MONSTER_LANCE_TRAP, MONSTER_CHERRY_BLOSSOM_TREE, MONSTER_GOBLIN})
    {
        CAPTURE(number);
        int key = 0;
        CHECK(ResolveMonster(number, key) == TargetLookup::NotInView);
        CHECK(key == -1);
    }
}

TEST_CASE("Control targets do not find a dead monster [network][control-targets]")
{
    CharacterTableScope characters;
    characters.Add(101, KIND_MONSTER, MONSTER_SPIDER, 1, 0).Dead = 1.0f;
    int key = 0;

    CHECK(ResolveMonster(MONSTER_SPIDER, key) == TargetLookup::NotInView);
    CHECK(key == -1);

    // A living one further away is the target instead.
    characters.Add(102, KIND_MONSTER, MONSTER_SPIDER, 5, 0);
    CHECK(ResolveMonster(MONSTER_SPIDER, key) == TargetLookup::Found);
    CHECK(key == 102);
}

TEST_CASE("Control targets find the nearest monster of a number in tiles [network][control-targets]")
{
    CharacterTableScope characters;
    characters.Add(101, KIND_MONSTER, MONSTER_SPIDER, 8, 0);
    // Six tiles away on the diagonal, although further in a straight line.
    characters.Add(102, KIND_MONSTER, MONSTER_SPIDER, -6, 6);
    characters.Add(103, KIND_MONSTER, MONSTER_SPIDER, 0, -7);
    int key = 0;

    CHECK(ResolveMonster(MONSTER_SPIDER, key) == TargetLookup::Found);
    CHECK(key == 102);
}

TEST_CASE("Control targets take the first monster in the table on a tie [network][control-targets]")
{
    CharacterTableScope characters;
    characters.Add(101, KIND_MONSTER, MONSTER_SPIDER, 9, 0);
    characters.Add(102, KIND_MONSTER, MONSTER_SPIDER, -4, 0);
    characters.Add(103, KIND_MONSTER, MONSTER_SPIDER, 0, 4);
    int key = 0;

    CHECK(ResolveMonster(MONSTER_SPIDER, key) == TargetLookup::Found);
    CHECK(key == 102);
}

TEST_CASE("Control move waits for interpolation after logical arrival [network][control-movement]")
{
    CharacterTableScope characters;
    Hero->PositionX = HeroX - 1;
    Hero->Object.Position[0] = (HeroX - 0.5f) * TERRAIN_SCALE;
    Hero->Object.Position[1] = (HeroY + 0.5f) * TERRAIN_SCALE;
    Hero->Movement = true;
    Hero->Path.PathNum = 2;
    Hero->Path.PathX[0] = HeroX - 1;
    Hero->Path.PathX[1] = HeroX;
    Hero->Path.PathY[0] = Hero->Path.PathY[1] = HeroY;
    CHECK_FALSE(MovePath(Hero, false));
    CHECK(Hero->PositionX == HeroX);
    CHECK(Hero->Object.Position[0] < (HeroX + 0.5f) * TERRAIN_SCALE);

    std::unique_ptr<App::Control::Act> act;
    const auto request = Request::Parse(R"({"cmd":"move","x":100,"y":100})");
    CHECK(App::Control::Commands::Move(request, act).empty());
    REQUIRE(act);
    std::string response;
    CHECK(act->Tick(response) == App::Control::Act::Status::Running);
    CHECK(response.empty());

    Hero->Path.CurrentPath = Hero->Path.PathNum - 1;
    Hero->Movement = false;
    Hero->Object.Position[0] = (HeroX + 0.5f) * TERRAIN_SCALE;
    CHECK(act->Tick(response) == App::Control::Act::Status::Finished);
    CHECK_FALSE(response.empty());
}

TEST_CASE("Control character list includes canonical class and base_class [network][control-session]")
{
    CharacterTableScope characters;
    for (int slot = 0; slot < MAX_CHARACTERS_PER_ACCOUNT; ++slot)
    {
        CharactersClient[slot].ID[0] = L'\0';
        CharactersClient[slot].Level = 0;
        CharactersClient[slot].Class = CLASS_UNDEFINED;
    }

    wcscpy_s(CharactersClient[0].ID, L"ElfOne");
    CharactersClient[0].Level = 150;
    CharactersClient[0].Class = CLASS_ELF;

    // Leave slot 1 empty to verify reported slot numbers stay 1-based table indices.
    wcscpy_s(CharactersClient[2].ID, L"KnightTwo");
    CharactersClient[2].Level = 220;
    CharactersClient[2].Class = CLASS_BLADEKNIGHT;

    wcscpy_s(CharactersClient[3].ID, L"LordThree");
    CharactersClient[3].Level = 300;
    CharactersClient[3].Class = CLASS_DARK_LORD;

    const nlohmann::json list = nlohmann::json::parse(App::Control::Commands::CharacterListJson());
    REQUIRE(list.is_array());
    REQUIRE(list.size() == 3);

    CHECK(list[0]["slot"] == 1);
    CHECK(list[0]["name"] == "ElfOne");
    CHECK(list[0]["level"] == 150);
    CHECK(list[0]["class"] == "Fairy Elf");
    CHECK(list[0]["base_class"] == "Fairy Elf");
    CHECK(list[0]["class_id"] == static_cast<int>(CLASS_ELF));

    CHECK(list[1]["slot"] == 3);
    CHECK(list[1]["name"] == "KnightTwo");
    CHECK(list[1]["level"] == 220);
    CHECK(list[1]["class"] == "Blade Knight");
    CHECK(list[1]["base_class"] == "Dark Knight");
    CHECK(list[1]["class_id"] == static_cast<int>(CLASS_BLADEKNIGHT));

    CHECK(list[2]["slot"] == 4);
    CHECK(list[2]["name"] == "LordThree");
    CHECK(list[2]["level"] == 300);
    CHECK(list[2]["class"] == "Dark Lord");
    CHECK(list[2]["base_class"] == "Dark Lord");
    CHECK(list[2]["class_id"] == static_cast<int>(CLASS_DARK_LORD));

    CHECK(App::Control::Commands::CanonicalClassName(CLASS_WIZARD) == "Dark Wizard");
    CHECK(App::Control::Commands::CanonicalBaseClassName(CLASS_GRANDMASTER) == "Dark Wizard");
    CHECK(App::Control::Commands::CanonicalClassName(CLASS_RAGEFIGHTER) == "Rage Fighter");
    CHECK(App::Control::Commands::CanonicalBaseClassName(CLASS_TEMPLENIGHT) == "Rage Fighter");
    CHECK(App::Control::Commands::CanonicalClassName(CLASS_UNDEFINED) == "Unknown");
}
