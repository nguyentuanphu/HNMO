// Tests of the trial quests' steps and texts and of the entrances of Season 9.

#include "doctest.h"

#include "GameLogic/Quests/TrialQuestTexts.h"
#include "World/MapInfra/SeasonNineGates.h"

namespace
{
struct Step
{
    unsigned char m_byUIType;
    int m_nNPCWords;
    int m_nPlayerWords;
    int m_anAnswer[5];
    int m_nSubject;
    int m_nSummary;
};
} // namespace

TEST_CASE("every step of the trial quest has its subject and words [gamelogic][data]")
{
    std::map<int, std::wstring> words;
    std::map<unsigned long, Step> steps;
    GameLogic::Quests::AddTrialQuestWords(words);
    GameLogic::Quests::AddTrialQuestSteps(steps);

    REQUIRE(steps.size() == 3);
    for (const auto& [index, step] : steps)
    {
        CHECK((index >> 16) == 40);
        CHECK(words.at(step.m_nSubject) == L"Trial of Strength");
        CHECK(words.count(step.m_nSummary) == 1);
        CHECK(words.count(step.m_nNPCWords) == 1);
    }
    CHECK(words.at(steps.at(40 << 16).m_anAnswer[0]) == L"I will take the trial.");
    CHECK(steps.at((40 << 16) + 1).m_anAnswer[0] == 0);
}

TEST_CASE("the four shortcuts of the Dungeon belong to Season 9 only, the old entrances to every season [gamelogic][data]")
{
    for (const int gate : {475, 477, 479, 481, 435, 450})
    {
        CHECK(World::SeasonNineGates::IsSeasonNineOnly(gate));
    }
    CHECK_FALSE(World::SeasonNineGates::IsSeasonNineOnly(28));
    CHECK_FALSE(World::SeasonNineGates::IsSeasonNineOnly(476));
}
