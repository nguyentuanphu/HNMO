#pragma once

#include "Core/Utilities/StringUtils.h"
#include "json.hpp"

#include <algorithm>
#include <map>
#include <string>
#include <string_view>

namespace GameLogic::Quests
{
// One file for the desktop and the web client (questData.ts): the texts of the quests and the names of the class change quests.
inline constexpr const wchar_t* VietnameseWordsFile = L"Data\\Local\\QuestWords_vi.json";

// The words which the translation file (a JSON object: English text -> translated text, UTF-8) knows, by their index.
// Words it lacks are left out, so that they stay English; a file which can't be read gives none.
inline std::map<int, std::wstring> TranslateWords(const std::map<int, std::wstring>& words, std::string_view fileText)
{
    std::map<int, std::wstring> translated;
    const nlohmann::json file = nlohmann::json::parse(fileText.begin(), fileText.end(), nullptr, false);
    if (!file.is_object())
        return translated;

    for (const auto& [index, english] : words)
    {
        const auto entry = file.find(StringUtils::WideToNarrow(english.c_str()));
        if (entry == file.end() || !entry->is_string())
            continue;
        const std::string text = entry->get<std::string>();
        if (!text.empty())
            translated.emplace(index, StringUtils::NarrowToWide(text));
    }
    return translated;
}

// A text for a window which wraps it itself: ';' is the line break of the windows which cut their lines on their own.
inline std::wstring WithoutLineMarks(const wchar_t* words)
{
    std::wstring text = words != nullptr ? words : L"";
    std::replace(text.begin(), text.end(), L';', L' ');
    return text;
}
} // namespace GameLogic::Quests
