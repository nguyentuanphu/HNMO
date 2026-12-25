// doctest unit tests for the cash shop's texts from its script files in the player's language.

#include <doctest.h>

#include <algorithm>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <set>
#include <string>
#include <vector>

#include "GameShop/ScriptText.h"

using GameShop::ScriptText;

namespace
{
// A script file's fields; its bytes are ASCII but for the apostrophe, A1 AF, which the client's reader makes a plain
// one.
std::vector<std::vector<std::wstring>> ReadFields(const std::filesystem::path& file)
{
    std::ifstream in(file, std::ios::binary);
    REQUIRE(in.good());
    std::vector<std::vector<std::wstring>> rows(1, {L""});
    for (std::istreambuf_iterator<char> it(in), end; it != end; ++it)
    {
        const auto byte = static_cast<unsigned char>(*it);
        if (byte == '\n')
            rows.push_back({L""});
        else if (byte == '@')
            rows.back().emplace_back();
        else if (byte == 0xA1)
            rows.back().back().push_back(L'\'');
        else if (byte != '\r' && byte != 0xAF)
            rows.back().back().push_back(static_cast<wchar_t>(byte));
    }
    return rows;
}

bool HasWord(const std::wstring& text)
{
    const auto isLetter = [](wchar_t c) { return (c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z'); };
    return std::adjacent_find(text.begin(), text.end(),
                              [&](wchar_t a, wchar_t b) { return isLetter(a) && isLetter(b); }) != text.end();
}
} // namespace

TEST_CASE("a text of the shop's script is said in Vietnamese, and as written in any other language [ui][ingameshop]")
{
    CHECK(ScriptText(L"Panda Ring", "vi") == L"Nhẫn Biến Hình Gấu Trúc");
    CHECK(ScriptText(L" Panda Ring ", "vi") == L"Nhẫn Biến Hình Gấu Trúc");
    CHECK(ScriptText(L"Scroll of Mana_P", "vi") == L"Cuộn Mana");
    CHECK(ScriptText(L"Panda Ring", "en") == L"Panda Ring");
    CHECK(ScriptText(L"Panda Ring", "") == L"Panda Ring");
    CHECK(ScriptText(L"Not in the script", "vi") == L"Not in the script");
    CHECK(ScriptText(L"", "vi").empty());
    CHECK(ScriptText(nullptr, "vi").empty());
}

TEST_CASE("each line of a description is said by itself [ui][ingameshop]")
{
    CHECK(ScriptText(L"Panda Ring#Not in the script##Enables entrance into Devil Square", "vi") ==
          L"Nhẫn Biến Hình Gấu Trúc#Not in the script##Cho phép vào Quảng Trường Quỷ");
}

TEST_CASE("the script's empty unit is no text [ui][ingameshop]")
{
    CHECK(ScriptText(L"&nbsp;", "en").empty());
    CHECK(ScriptText(L"&nbsp;", "vi").empty());
}

TEST_CASE(
    "every package, description and category of the shipped scripts has a Vietnamese text that fits [ui][ingameshop]")
{
    int folders = 0;
    for (const auto& folder :
         std::filesystem::directory_iterator(std::filesystem::path(MU_TEST_DATA_DIR) / "InGameShopScript"))
    {
        if (!std::filesystem::exists(folder.path() / "IBSPackage.txt"))
            continue;
        ++folders;
        std::set<std::wstring> texts;
        for (const auto& row : ReadFields(folder.path() / "IBSPackage.txt"))
        {
            if (row.size() < 16)
                continue;
            texts.insert(row[3]);
            for (std::size_t begin = 0; begin <= row[6].size();)
            {
                const std::size_t end = std::min(row[6].find(L'#', begin), row[6].size());
                texts.insert(row[6].substr(begin, end - begin));
                begin = end + 1;
            }
        }
        for (const auto& row : ReadFields(folder.path() / "IBSProduct.txt"))
        {
            // A row of the storage holds 255 characters.
            if (row.size() > 4)
                CHECK(ScriptText(row[1].c_str(), "vi").size() < 255);
        }
        CHECK(texts.size() > 100);
        std::size_t same = 0;
        for (const std::wstring& text : texts)
        {
            CHECK(ScriptText(text.c_str(), "vi").size() < 255);
            if (HasWord(text) && ScriptText(text.c_str(), "vi") == ScriptText(text.c_str(), "en"))
                ++same;
        }
        // A name may be the same in both languages.
        CHECK(same < texts.size() / 20);
    }
    CHECK(folders > 0);
}
