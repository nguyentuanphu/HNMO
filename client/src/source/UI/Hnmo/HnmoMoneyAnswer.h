#pragma once

#include "UI/Hnmo/HnmoWindowCommon.h"

#include <charconv>
#include <cstdio>
#include <optional>

namespace mu::ui::hnmo
{
// Reads an answer whose rows have buttons that move money or items. Every field has to be there and of the right kind:
// one missing name, price, seller or count makes the whole answer unreadable, so no button works on half a row.
class MoneyAnswer
{
public:
    bool Readable() const { return m_Readable; }
    void Refuse() { m_Readable = false; }

    std::string Text(const nlohmann::json& obj, const char* key)
    {
        std::string text = JsonStr(obj, key);
        m_Readable = m_Readable && !text.empty();
        return text;
    }

    // The text of the game's language; the English one always has to be there.
    std::string Both(const nlohmann::json& obj, const std::string& key)
    {
        m_Readable = m_Readable && !JsonStr(obj, (key + "En").c_str()).empty();
        return JsonBoth(obj, key);
    }

    std::int64_t Number(const nlohmann::json& obj, const char* key, std::int64_t lowest = 0)
    {
        const bool there = obj.is_object() && obj.contains(key) && obj[key].is_number_integer();
        const std::int64_t value = there ? obj[key].get<std::int64_t>() : lowest;
        m_Readable = m_Readable && there && value >= lowest;
        return value;
    }

    // A share such as 2.5 percent.
    double Percent(const nlohmann::json& obj, const char* key)
    {
        const bool there = obj.is_object() && obj.contains(key) && obj[key].is_number();
        const double value = there ? obj[key].get<double>() : 0.0;
        m_Readable = m_Readable && there && value >= 0.0;
        return value;
    }

    bool Flag(const nlohmann::json& obj, const char* key)
    {
        const bool there = obj.is_object() && obj.contains(key) && obj[key].is_boolean();
        m_Readable = m_Readable && there;
        return there && obj[key].get<bool>();
    }

    const nlohmann::json& List(const nlohmann::json& obj, const char* key)
    {
        m_Readable = m_Readable && obj.is_object() && obj.contains(key) && obj[key].is_array();
        return JsonList(obj, key);
    }

    const nlohmann::json& Object(const nlohmann::json& obj, const char* key)
    {
        static const nlohmann::json none = nlohmann::json::object();
        const bool there = obj.is_object() && obj.contains(key) && obj[key].is_object();
        m_Readable = m_Readable && there;
        return there ? obj[key] : none;
    }

private:
    bool m_Readable = true;
};

// A typed whole number between the two; nothing for an empty field, another character or a number outside.
inline std::optional<std::int64_t> TypedNumber(const std::string& text, std::int64_t lowest, std::int64_t highest)
{
    std::int64_t value = 0;
    const char* end = text.data() + text.size();
    const auto [stop, error] = std::from_chars(text.data(), end, value);
    if (error != std::errc{} || stop != end || value < lowest || value > highest)
        return std::nullopt;
    return value;
}

// 5 as "5", 2.5 as "2.5".
inline std::string ShortNumber(double value)
{
    char text[32];
    std::snprintf(text, sizeof(text), "%g", value);
    return text;
}

inline Rml::String UnreadableAnswer()
{
    return Tx("The server's answer could not be read completely, so nothing can be sent from here. Try Refresh.",
              "Không đọc được đầy đủ dữ liệu từ máy chủ, nên không gửi lệnh nào từ đây. Hãy bấm Làm mới.");
}

// A command of a window whose rows are named by a text id: leftovers and mount chain.
struct IdCommand
{
    std::uint8_t action = 0;
    std::string id;
    bool operator==(const IdCommand&) const = default;
};

// The same for the windows whose answer calls it a notice.
inline Rml::String NoticeText(const nlohmann::json& answer)
{
    return answer.contains("notice") ? JsonBoth(answer["notice"], "message") : std::string();
}

// What the server says about the last command.
inline Rml::String EventText(const nlohmann::json& answer)
{
    return answer.contains("event") ? JsonBoth(answer["event"], "text") : std::string();
}
} // namespace mu::ui::hnmo
