#pragma once

#include <map>
#include <string>

// HNMO's trial quests (group 40 at the Elf Soldier, from level 250): their steps and texts aren't in the game's files.
// The web client has the same words (client/web/src/game/questData.ts); a unit test there compares them.
namespace GameLogic::Quests
{
inline constexpr int TrialQuestGroup = 40;
inline constexpr int TrialWordsFirst = 9'400'000;

inline constexpr const wchar_t* TrialQuestWords[] = {
    L"Trial of Strength",
    L"Defeat 200 of the monsters I name and bring me five Jewels of Chaos. Then I will teach you the hidden skill of your class.",
    L"You have grown strong. Strong enough to learn what few of your kind ever learn. Will you take the trial?",
    L"I will take the trial.",
    L"Not now.",
    L"Have you done what I asked? Show me the proof of your strength.",
    L"Come back when you are ready for it.",
    L"I am ready.",
};

inline void AddTrialQuestWords(std::map<int, std::wstring>& words)
{
    int index = TrialWordsFirst;
    for (const wchar_t* text : TrialQuestWords)
    {
        words.emplace(index++, text);
    }
}

// Step 0 starts the quest, 1 is the quest itself, 2 is the answer to a refusal. Entry is SQuestProgress.
template <typename Entry>
void AddTrialQuestSteps(std::map<unsigned long, Entry>& progress)
{
    const auto add = [&progress](int step, int npcWords, int playerWords, int firstAnswer, int secondAnswer)
    {
        const auto word = [](int offset) { return offset < 0 ? 0 : TrialWordsFirst + offset; };
        Entry entry{};
        entry.m_byUIType = 0;
        entry.m_nNPCWords = word(npcWords);
        entry.m_nPlayerWords = word(playerWords);
        entry.m_anAnswer[0] = word(firstAnswer);
        entry.m_anAnswer[1] = word(secondAnswer);
        entry.m_nSubject = word(0);
        entry.m_nSummary = word(1);
        progress.emplace(static_cast<unsigned long>(TrialQuestGroup * 0x10000 + step), entry);
    };
    add(0, 2, 7, 3, 4);
    add(1, 5, -1, -1, -1);
    add(2, 6, -1, -1, -1);
}
} // namespace GameLogic::Quests
