#pragma once

#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "json.hpp"

#include <RmlUi/Core/Types.h>
#include <cstddef>
#include <cstdint>
#include <string>

namespace mu::ui::hnmo
{
/// Returns true when the configured client language is Vietnamese.
inline bool IsVietnamese()
{
    const std::wstring lang = GameConfig::GetInstance().GetLanguageSelection();
    return lang.rfind(L"Vie", 0) == 0 || lang.rfind(L"vi", 0) == 0 || lang.rfind(L"Vi", 0) == 0;
}

/// Returns EN or VI string based on active client language.
inline Rml::String Tx(const char* en, const char* vi)
{
    return IsVietnamese() ? vi : en;
}

/// Converts a UTF-8 string to UTF-16 for Dotnet PacketFunctions char16_t* arguments.
inline std::u16string Utf8ToU16(const std::string& utf8)
{
    const std::wstring wide = StringUtils::NarrowToWide(utf8);
    return std::u16string(wide.begin(), wide.end());
}

/// Extracts and parses the UTF-8 JSON string from a standard C2 F5 <subcode> packet (payload at offset 5).
inline bool ParseF5JsonPacket(const std::uint8_t* data, std::size_t size, nlohmann::json& out)
{
    if (data == nullptr || size < 6 || data[0] != 0xC2 || data[3] != 0xF5)
        return false;
    const char* begin = reinterpret_cast<const char*>(data + 5);
    std::size_t len = size - 5;
    while (len > 0 && begin[len - 1] == '\0')
        --len;
    if (len == 0)
        return false;
    out = nlohmann::json::parse(begin, begin + len, nullptr, false);
    return !out.is_discarded() && out.is_object();
}

/// Reads a string field from a JSON object with a fallback default.
inline std::string JsonStr(const nlohmann::json& obj, const char* key, const std::string& fallback = {})
{
    if (!obj.is_object() || !obj.contains(key))
        return fallback;
    const auto& v = obj[key];
    return v.is_string() ? v.get<std::string>() : fallback;
}

/// Reads an integer field from a JSON object with a fallback default.
inline int JsonInt(const nlohmann::json& obj, const char* key, int fallback = 0)
{
    if (!obj.is_object() || !obj.contains(key))
        return fallback;
    const auto& v = obj[key];
    return v.is_number_integer() ? v.get<int>() : fallback;
}

/// Reads a boolean field from a JSON object with a fallback default.
inline bool JsonBool(const nlohmann::json& obj, const char* key, bool fallback = false)
{
    if (!obj.is_object() || !obj.contains(key))
        return fallback;
    const auto& v = obj[key];
    return v.is_boolean() ? v.get<bool>() : fallback;
}
} // namespace mu::ui::hnmo
