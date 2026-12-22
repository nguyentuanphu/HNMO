#include "GameShop/ScriptText.h"

#include <algorithm>
#include <iterator>

namespace
{
struct SaidText
{
    std::wstring_view script;
    std::wstring_view vietnamese;
};

// The web client's texts, so that both clients say the same.
constexpr SaidText Vietnamese[] = {
#include "GameShop/ScriptTexts.vi.inc"
};
static_assert(std::is_sorted(std::begin(Vietnamese), std::end(Vietnamese),
                             [](const SaidText& a, const SaidText& b) { return a.script < b.script; }));

// The script's "’" in its own code page, as the western one reads it.
constexpr std::wstring_view ScriptApostrophe = L"\u00A1\u00AF";

std::wstring_view Trim(std::wstring_view text)
{
    constexpr std::wstring_view Spaces = L" \t\r\n";
    const std::size_t begin = text.find_first_not_of(Spaces);
    if (begin == std::wstring_view::npos)
        return {};
    return text.substr(begin, text.find_last_not_of(Spaces) - begin + 1);
}

std::wstring_view SayLine(std::wstring_view line)
{
    const std::wstring_view key = Trim(line);
    const auto* said =
        std::lower_bound(std::begin(Vietnamese), std::end(Vietnamese), key,
                         [](const SaidText& entry, std::wstring_view text) { return entry.script < text; });
    return said != std::end(Vietnamese) && said->script == key ? said->vietnamese : line;
}
} // namespace

std::wstring GameShop::ScriptText(const wchar_t* text, std::string_view locale)
{
    if (text == nullptr)
        return {};

    std::wstring written(text);
    for (std::size_t at = 0; (at = written.find(ScriptApostrophe, at)) != std::wstring::npos; ++at)
        written.replace(at, ScriptApostrophe.size(), L"'");
    if (locale != "vi")
        return written;

    std::wstring said;
    for (std::size_t begin = 0; begin <= written.size();)
    {
        const std::size_t end = std::min(written.find(L'#', begin), written.size());
        said += SayLine(std::wstring_view(written).substr(begin, end - begin));
        if (end < written.size())
            said += L'#';
        begin = end + 1;
    }
    return said;
}
