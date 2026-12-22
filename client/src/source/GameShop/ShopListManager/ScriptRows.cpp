#include "stdafx.h"
#ifdef KJH_ADD_INGAMESHOP_UI_SYSTEM
#include "ScriptRows.h"

#include "Data/SeasonData/SeasonDataRoot.h"
#include "Include.h"

#include <algorithm>
#include <climits>
#include <cstdint>
#include <string_view>

namespace
{
constexpr std::string_view Utf8Mark = "\xEF\xBB\xBF";
constexpr std::string_view Utf16Mark = "\xFF\xFE";
// The apostrophe in the code page the shipped scripts were written with. Everything else in them is ASCII.
constexpr std::string_view ScriptApostrophe = "\xA1\xAF";

// Removes the byte order mark and returns the encoding it names.
FILE_ENCODE TakeEncoding(std::string_view& bytes)
{
    if (bytes.starts_with(Utf8Mark))
    {
        bytes.remove_prefix(Utf8Mark.size());
        return FE_UTF8;
    }
    if (bytes.starts_with(Utf16Mark))
    {
        bytes.remove_prefix(Utf16Mark.size());
        return FE_UNICODE;
    }
    return FE_ANSI;
}

// Where the row's line break is, or the end of the bytes. In UTF-16 only a whole 0x000A code unit is one: a 0x0A byte
// may be half of another character.
std::size_t FindRowEnd(std::string_view bytes, std::size_t unitSize)
{
    for (std::size_t index = 0; index + unitSize <= bytes.size(); index += unitSize)
    {
        if (bytes[index] == '\n' && (unitSize == 1 || bytes[index + 1] == '\0'))
            return index;
    }
    return bytes.size();
}

std::wstring DecodeRow(const char* buffer, FILE_ENCODE encode)
{
    std::wstring result;

    if (encode == FE_UNICODE)
    {
        const auto* bytes = reinterpret_cast<const unsigned char*>(buffer);
        for (std::size_t index = 0; bytes[index] != 0 || bytes[index + 1] != 0; index += 2)
        {
            const std::uint16_t codeUnit = static_cast<std::uint16_t>(bytes[index]) |
                (static_cast<std::uint16_t>(bytes[index + 1]) << 8);
#if WCHAR_MAX > 0xFFFF
            if (codeUnit >= 0xD800 && codeUnit <= 0xDBFF)
            {
                const std::uint16_t low = static_cast<std::uint16_t>(bytes[index + 2]) |
                    (static_cast<std::uint16_t>(bytes[index + 3]) << 8);
                if (low >= 0xDC00 && low <= 0xDFFF)
                {
                    result.push_back(static_cast<wchar_t>(0x10000 + ((codeUnit - 0xD800) << 10) + (low - 0xDC00)));
                    index += 2;
                    continue;
                }
            }
#endif
            result.push_back(static_cast<wchar_t>(codeUnit));
        }
        return result;
    }

    // FE_ANSI -> CP_ACP, FE_UTF8 -> CP_UTF8. Convert the narrow bytes to UTF-16
    // properly. The old decompiled code reinterpret-cast the narrow ASCII bytes
    // as wchar_t* ("todo: check if that's correct"), which turned a row like
    // "10@Item@200@..." into a single garbage token with no wide '@'
    // delimiters. CStringToken then yielded 1 field instead of 7, so every row
    // decoded to Root=0 -> zero category zones -> no tabs and an empty grid.
    const UINT codePage = (encode == FE_UTF8) ? CP_UTF8 : CP_ACP;

    int cchWideChar = MultiByteToWideChar(codePage, 0, buffer, -1, 0, 0);
    if (cchWideChar <= 0)
    {
        return result; // empty string on conversion failure
    }

    std::vector<wchar_t> wide(static_cast<std::size_t>(cchWideChar));
    if (MultiByteToWideChar(codePage, 0, buffer, -1, wide.data(), cchWideChar) > 0)
        result = wide.data();

    return result;
}
} // namespace

std::optional<std::vector<std::wstring>> GameShop::ScriptFile::ReadRows(const std::wstring& path)
{
    std::vector<std::uint8_t> file;
    if (!Data::SeasonData::ReadPakOrDiskBytes(path, file))
        return std::nullopt;

    std::string_view bytes(reinterpret_cast<const char*>(file.data()), file.size());
    const FILE_ENCODE encode = TakeEncoding(bytes);
    const std::size_t unitSize = encode == FE_UNICODE ? 2 : 1;

    std::vector<std::wstring> rows;
    while (!bytes.empty())
    {
        const std::size_t end = FindRowEnd(bytes, unitSize);
        std::string row(bytes.substr(0, end));
        if (encode == FE_ANSI)
        {
            // Before decoding: the computer's own code page has other characters for these two bytes.
            for (std::size_t at = 0; (at = row.find(ScriptApostrophe, at)) != std::string::npos; ++at)
                row.replace(at, ScriptApostrophe.size(), "'");
        }
        // The decoder stops at a zero code unit; a UTF-16 one needs a byte more than the string's own terminator.
        row.append(unitSize, '\0');
        std::wstring text = DecodeRow(row.data(), encode);
        if (!text.empty() && text.back() == L'\r')
            text.pop_back();
        rows.push_back(std::move(text));
        bytes.remove_prefix(std::min(end + unitSize, bytes.size()));
    }
    return rows;
}
#endif
