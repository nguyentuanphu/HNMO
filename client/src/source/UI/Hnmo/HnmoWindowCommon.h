#pragma once

#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"
#include "json.hpp"

#include <chrono>
#include <ctime>
#include <cstdio>
#include <RmlUi/Core/Types.h>
#include <cstddef>
#include <cstdint>
#include <initializer_list>
#include <string>

namespace mu::ui::hnmo
{
/// Whether the player chose Vietnamese in the options window.
inline bool IsVietnamese()
{
    return GameConfig::GetInstance().IsVietnamese();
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

inline std::int64_t JsonLong(const nlohmann::json& obj, const char* key)
{
    if (!obj.is_object() || !obj.contains(key))
        return 0;
    const auto& v = obj[key];
    return v.is_number_integer() ? v.get<std::int64_t>() : 0;
}

// The text of the game's language, of a pair of fields such as nameEn and nameVi.
inline std::string JsonBoth(const nlohmann::json& obj, const std::string& key)
{
    const std::string english = JsonStr(obj, (key + "En").c_str());
    const std::string vietnamese = JsonStr(obj, (key + "Vi").c_str());
    return IsVietnamese() && !vietnamese.empty() ? vietnamese : english;
}

// 1234567 as "1,234,567".
inline std::string Grouped(std::int64_t value)
{
    std::string text = std::to_string(value);
    for (int at = static_cast<int>(text.size()) - 3; at > (value < 0 ? 1 : 0); at -= 3)
        text.insert(static_cast<std::size_t>(at), ",");
    return text;
}

// A moment of the server (milliseconds since 1970, UTC) in the time of this computer: "24/12/2026 20:15".
inline std::string LocalTimeOf(std::int64_t utcMs)
{
    const std::time_t time = static_cast<std::time_t>(utcMs / 1000);
    std::tm local{};
    if (utcMs <= 0 || localtime_s(&local, &time) != 0)
        return {};
    char text[32];
    std::snprintf(text, sizeof(text), "%02d/%02d/%04d %02d:%02d", local.tm_mday, local.tm_mon + 1,
                  local.tm_year + 1900, local.tm_hour, local.tm_min);
    return text;
}

// "2026-12-24T09:15:00Z" of the server in the time of this computer; the text itself when it isn't one.
inline std::string LocalTimeOfText(const std::string& utc)
{
    int year = 0;
    int month = 0;
    int day = 0;
    int hour = 0;
    int minute = 0;
    int second = 0;
    if (std::sscanf(utc.c_str(), "%d-%d-%dT%d:%d:%d", &year, &month, &day, &hour, &minute, &second) != 6)
        return utc;
    const std::chrono::year_month_day date{std::chrono::year(year), std::chrono::month(static_cast<unsigned>(month)),
                                           std::chrono::day(static_cast<unsigned>(day))};
    if (!date.ok())
        return utc;
    // The calendar of <chrono>: the C library has no function for a UTC time on every system.
    const std::time_t time = std::chrono::system_clock::to_time_t(
        std::chrono::sys_days(date) + std::chrono::hours(hour) + std::chrono::minutes(minute) + std::chrono::seconds(second));
    std::tm local{};
    if (localtime_s(&local, &time) != 0)
        return utc;
    char text[32];
    std::snprintf(text, sizeof(text), "%02d/%02d/%04d %02d:%02d", local.tm_mday, local.tm_mon + 1,
                  local.tm_year + 1900, local.tm_hour, local.tm_min);
    return text;
}

// How long until then: "2d 3h", "3h 05m", "4m".
inline std::string TimeLeft(std::int64_t ms)
{
    const std::int64_t minutes = ms <= 0 ? 0 : (ms + 59999) / 60000;
    const std::int64_t days = minutes / 1440;
    const std::int64_t hours = minutes % 1440 / 60;
    if (days > 0)
        return std::to_string(days) + Tx("d ", " ngày ") + std::to_string(hours) + Tx("h", " giờ");
    if (hours > 0)
        return std::to_string(hours) + Tx("h ", " giờ ") + std::to_string(minutes % 60) + Tx("m", " phút");
    return std::to_string(minutes) + Tx("m", " phút");
}

// The template with each "%s" replaced by the next value.
inline std::string Fill(std::string text, std::initializer_list<std::string> values)
{
    std::size_t at = 0;
    for (const std::string& value : values)
    {
        at = text.find("%s", at);
        if (at == std::string::npos)
            break;
        text.replace(at, 2, value);
        at += value.size();
    }
    return text;
}

// The objects of a list field; none when the field is missing or another kind.
inline const nlohmann::json& JsonList(const nlohmann::json& obj, const char* key)
{
    static const nlohmann::json none = nlohmann::json::array();
    return obj.is_object() && obj.contains(key) && obj[key].is_array() ? obj[key] : none;
}
} // namespace mu::ui::hnmo
