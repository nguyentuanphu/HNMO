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

inline constexpr std::size_t kMaxAccountUtf8Bytes = 10;
inline constexpr std::size_t kMaxPasswordUtf8Bytes = 20;

enum class CredentialWarningKind
{
    None,
    AsciiOnly,
    AccountTooLong,
    PasswordTooLong,
};

inline bool ExceedsAccountByteLimit(std::string_view utf8Input, std::size_t maxBytes = kMaxAccountUtf8Bytes)
{
    return utf8Input.size() > maxBytes;
}

inline bool ExceedsPasswordByteLimit(std::string_view utf8Input, std::size_t maxBytes = kMaxPasswordUtf8Bytes)
{
    return utf8Input.size() > maxBytes;
}

inline CredentialWarningKind ClassifyCredentialWarning(std::string_view utf8Username,
                                                       std::string_view utf8Password,
                                                       std::size_t maxAccountBytes = kMaxAccountUtf8Bytes,
                                                       std::size_t maxPasswordBytes = kMaxPasswordUtf8Bytes)
{
    if (ExceedsAccountByteLimit(utf8Username, maxAccountBytes))
        return CredentialWarningKind::AccountTooLong;
    if (ExceedsPasswordByteLimit(utf8Password, maxPasswordBytes))
        return CredentialWarningKind::PasswordTooLong;
    if (HasDisallowedAccountByte(utf8Username) || HasDisallowedPasswordByte(utf8Password))
        return CredentialWarningKind::AsciiOnly;
    return CredentialWarningKind::None;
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
