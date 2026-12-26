#include <doctest.h>

#include "GameLogic/Quests/QuestWordsTranslation.h"

using GameLogic::Quests::TranslateWords;
using GameLogic::Quests::WithoutLineMarks;

TEST_CASE("the quest words get their translation by the English text")
{
    const std::map<int, std::wstring> words{ { 1, L"Yes." }, { 2, L"Defeat 10 Spiders.;Then return." }, { 3, L"No." } };

    const auto translated = TranslateWords(
        words, R"({"Yes.": "V\u00e2ng.", "Defeat 10 Spiders.;Then return.": "H\u1ea1 10 Spider.;R\u1ed3i quay l\u1ea1i.", "Other.": "x"})");

    REQUIRE(translated.size() == 2);
    CHECK(translated.at(1) == L"V\u00e2ng.");
    CHECK(translated.at(2) == L"H\u1ea1 10 Spider.;R\u1ed3i quay l\u1ea1i.");
}

TEST_CASE("an answer shows no line marks, which only the windows that cut their own lines know")
{
    CHECK(WithoutLineMarks(L"I know.;To each his own!") == L"I know. To each his own!");
    CHECK(WithoutLineMarks(L"Yes.") == L"Yes.");
    CHECK(WithoutLineMarks(nullptr).empty());
}

TEST_CASE("a word without a translation is left out, so that it stays English")
{
    const std::map<int, std::wstring> words{ { 1, L"Yes." }, { 2, L"No." }, { 3, L"Maybe." } };

    CHECK(TranslateWords(words, R"({"No.": "", "Maybe.": 3})").empty());
}

TEST_CASE("a translation file which can't be read leaves every word English")
{
    const std::map<int, std::wstring> words{ { 1, L"Yes." } };

    CHECK(TranslateWords(words, "").empty());
    CHECK(TranslateWords(words, "{\"Yes.\": ").empty());
    CHECK(TranslateWords(words, "[\"Yes.\"]").empty());
}
