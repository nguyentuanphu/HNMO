#pragma once

#include <cstddef>
#include <string>
#include <string_view>

namespace UI::Login
{
inline bool IsAllowedAccountByte(unsigned char ch)
{
    return (ch >= 'A' && ch <= 'Z')
        || (ch >= 'a' && ch <= 'z')
        || (ch >= '0' && ch <= '9');
}

inline bool IsAllowedPasswordByte(unsigned char ch)
{
    return ch >= 0x20 && ch <= 0x7E;
}

inline bool HasDisallowedAccountByte(std::string_view input)
{
    for (unsigned char ch : input)
    {
        if (!IsAllowedAccountByte(ch))
        {
            return true;
        }
    }
    return false;
}

inline bool HasDisallowedPasswordByte(std::string_view input)
{
    for (unsigned char ch : input)
    {
        if (!IsAllowedPasswordByte(ch))
        {
            return true;
        }
    }
    return false;
}

inline std::string FilterAccountNameUtf8(std::string_view input, std::size_t maxLength, bool& strippedInvalid)
{
    strippedInvalid = false;
    std::string out;
    out.reserve(input.size() < maxLength ? input.size() : maxLength);
    for (unsigned char ch : input)
    {
        if (!IsAllowedAccountByte(ch))
        {
            strippedInvalid = true;
            continue;
        }
        if (out.size() < maxLength)
        {
            out.push_back(static_cast<char>(ch));
        }
    }
    return out;
}

inline std::string FilterPasswordUtf8(std::string_view input, std::size_t maxLength, bool& strippedInvalid)
{
    strippedInvalid = false;
    std::string out;
    out.reserve(input.size() < maxLength ? input.size() : maxLength);
    for (unsigned char ch : input)
    {
        if (!IsAllowedPasswordByte(ch))
        {
            strippedInvalid = true;
            continue;
        }
        if (out.size() < maxLength)
        {
            out.push_back(static_cast<char>(ch));
        }
    }
    return out;
}
} // namespace UI::Login
