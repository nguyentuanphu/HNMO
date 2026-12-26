#include "App/stdafx.h"

#include <doctest.h>
#include "json.hpp"

#include <array>
#include <clocale>
#include <cstring>
#include <cwchar>
#include <memory>
#include <string>
#include <vector>

#include "Core/Platform/ProcessLocale.h"
#include "Data/GameData/SkillData/SkillStructs.h"
#include "Engine/Object/ZzzCharacter.h"
#include "Character/CharacterManager.h"
#include "GameLogic/Quests/QuestMng.h"
#include "GameLogic/Skills/HnmoSkills.h"
#include "I18N/All.h"
#include "Network/Server/WSclient.h"
#include "ServerAnswer.h"
#include "UI/Inventory/ItemMng.h"

extern SKILL_ATTRIBUTE* SkillAttribute;
extern CHARACTER* Hero;

namespace
{
struct QuestRewardTestScope
{
    std::unique_ptr<SKILL_ATTRIBUTE[]> ownedSkills;
    SKILL_ATTRIBUTE* previousSkills = nullptr;
    CHARACTER heroStorage{};
    CHARACTER* previousHero = nullptr;

    QuestRewardTestScope()
    {
        previousSkills = SkillAttribute;
        ownedSkills = std::make_unique<SKILL_ATTRIBUTE[]>(MAX_SKILLS);
        SkillAttribute = ownedSkills.get();
        GameLogic::Skills::Hnmo::PopulateGlobalSkillAttributes();

        previousHero = Hero;
        Hero = &heroStorage;
    }

    ~QuestRewardTestScope()
    {
        Hero = previousHero;
        SkillAttribute = previousSkills;
    }
};

std::vector<BYTE> BuildGroup40RequestRewardPacket()
{
    const size_t totalSize = sizeof(PMSG_NPC_QUESTEXP_INFO) + sizeof(NPC_QUESTEXP_INFO);
    std::vector<BYTE> buffer(totalSize, 0);
    auto* header = reinterpret_cast<PMSG_NPC_QUESTEXP_INFO*>(buffer.data());
    header->m_dwQuestIndex = (40u << 16) | 1u;
    header->m_byRequestCount = 0;
    header->m_byRewardCount = 0;
    header->m_byRandRewardCount = 0;
    return buffer;
}
} // namespace

TEST_CASE("Group 40 skill-only quest shows the skill name instead of None in EN and VI [ui][i18n]")
{
    const std::string previousProcessLocale = std::setlocale(LC_ALL, nullptr);
    Core::Platform::ApplyProcessLocale();
    const std::string previousLocale = I18N::GetCurrentLocale();

    QuestRewardTestScope scope;
    struct ClassCase
    {
        CLASS_TYPE classType;
        const wchar_t* expectedSkillName;
    };
    const std::array<ClassCase, 7> cases = {{
        {CLASS_WIZARD, L"Mana Shield"},
        {CLASS_KNIGHT, L"Charge"},
        {CLASS_ELF, L"Spirit Wolf"},
        {CLASS_DARK, L"Heaven Sword"},
        {CLASS_DARK_LORD, L"Royal Beam"},
        {CLASS_SUMMONER, L"Soul Drain"},
        {CLASS_RAGEFIGHTER, L"Quake Fist"},
    }};

    for (const char* locale : {"en", "vi"})
    {
        CAPTURE(locale);
        I18N::SetLocale(locale);
        const wchar_t* expectedPrefix = std::strcmp(locale, "vi") == 0 ? L"K\x1EF9 n\x0103ng: " : L"Skill: ";

        for (const auto& entry : cases)
        {
            CAPTURE(static_cast<int>(entry.classType));
            Hero->Class = entry.classType;
            auto packet = BuildGroup40RequestRewardPacket();
            g_QuestMng.SetQuestRequestReward(packet.data());

            std::array<SRequestRewardText, 16> lines{};
            g_QuestMng.GetRequestRewardText(lines.data(), static_cast<int>(lines.size()), (40u << 16) | 1u);

            bool foundSkillLine = false;
            bool foundNoneLine = false;
            for (const auto& line : lines)
            {
                if (line.m_eKind == RRTK_REWARD)
                {
                    if (std::wcsstr(line.m_szText, expectedPrefix) != nullptr
                        && std::wcsstr(line.m_szText, entry.expectedSkillName) != nullptr)
                    {
                        foundSkillLine = true;
                    }
                    if (std::wcscmp(line.m_szText, I18N::Game::None) == 0)
                    {
                        foundNoneLine = true;
                    }
                }
            }
            CHECK(foundSkillLine);
            CHECK_FALSE(foundNoneLine);
        }
    }

    I18N::SetLocale(previousLocale.c_str());
    std::setlocale(LC_ALL, previousProcessLocale.c_str());
}

// The quest windows showed "Item:  x 0": the reward's item was read in the layout of the old item packet.
TEST_CASE("The item of a quest reward is read in the layout which the server sends [ui][quest]")
{
    // The server's own test writes these bytes, so neither side can change the layout alone.
    const auto sent = nlohmann::json::parse(UI::Tests::Answer("quest-item-reward"))["bytes"].get<std::vector<BYTE>>();
    REQUIRE(sent.size() == sizeof(NPC_QUESTEXP_REWARD_INFO));
    NPC_QUESTEXP_REWARD_INFO reward{};
    std::memcpy(&reward, sent.data(), sent.size());

    CHECK(reward.m_dwType == QUEST_REWARD_ITEM);
    CHECK(reward.m_dwValue == 20);
    const ItemCreationParams item = ParseItemData(reward.m_byItemInfo);
    CHECK(item.Group == 14);
    CHECK(item.Number == 37);
    CHECK(item.Level == 3);
    CHECK(item.Durability == 20);
}
