#include "Core/Utilities/BugReportContextCollector.h"

#include <algorithm>
#include <cctype>
#include <sstream>

namespace Core::Utilities
{
namespace
{
[[nodiscard]] bool StartsWithIgnoreCase(std::string_view text, std::size_t pos, std::string_view prefix) noexcept
{
    if (pos + prefix.size() > text.size())
    {
        return false;
    }
    for (std::size_t i = 0; i < prefix.size(); ++i)
    {
        if (std::tolower(static_cast<unsigned char>(text[pos + i])) !=
            std::tolower(static_cast<unsigned char>(prefix[i])))
        {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool IsPathTerminator(unsigned char ch) noexcept
{
    return ch <= ' ' || ch == '"' || ch == '\'' || ch == ',' || ch == ';' || ch == ')' || ch == ']' || ch == '>';
}

[[nodiscard]] bool IsTokenChar(unsigned char ch) noexcept
{
    return std::isalnum(ch) || ch == '-' || ch == '_' || ch == '.' || ch == '+' || ch == '/' || ch == '=';
}

[[nodiscard]] bool IsEmailLocalChar(unsigned char ch) noexcept
{
    return std::isalnum(ch) || ch == '.' || ch == '_' || ch == '%' || ch == '+' || ch == '-';
}

[[nodiscard]] bool IsEmailDomainChar(unsigned char ch) noexcept
{
    return std::isalnum(ch) || ch == '.' || ch == '-';
}

[[nodiscard]] std::size_t MatchSensitivePathEnd(std::string_view input, std::size_t pos) noexcept
{
    // Windows user profile path: <Drive>:\Users\<name>\...
    if (pos + 10 < input.size() && std::isalpha(static_cast<unsigned char>(input[pos])) && input[pos + 1] == ':' &&
        (input[pos + 2] == '\\' || input[pos + 2] == '/') && StartsWithIgnoreCase(input, pos + 3, "users"))
    {
        const std::size_t sep = pos + 8;
        if (sep < input.size() && (input[sep] == '\\' || input[sep] == '/'))
        {
            std::size_t end = sep + 1;
            while (end < input.size() && !IsPathTerminator(static_cast<unsigned char>(input[end])))
            {
                ++end;
            }
            return end;
        }
    }

    // POSIX home profile paths: /home/<name>/... or /Users/<name>/...
    for (std::string_view prefix : {"/home/", "/Users/"})
    {
        if (StartsWithIgnoreCase(input, pos, prefix) && (pos == 0 || IsPathTerminator(static_cast<unsigned char>(input[pos - 1]))))
        {
            std::size_t end = pos + prefix.size();
            while (end < input.size() && !IsPathTerminator(static_cast<unsigned char>(input[end])))
            {
                ++end;
            }
            return end;
        }
    }

    return 0;
}

[[nodiscard]] std::size_t MatchEmailEnd(std::string_view input, std::size_t pos) noexcept
{
    if (!IsEmailLocalChar(static_cast<unsigned char>(input[pos])))
    {
        return 0;
    }
    if (pos > 0 && IsEmailLocalChar(static_cast<unsigned char>(input[pos - 1])))
    {
        return 0;
    }

    std::size_t cur = pos;
    while (cur < input.size() && IsEmailLocalChar(static_cast<unsigned char>(input[cur])))
    {
        ++cur;
    }
    if (cur >= input.size() || input[cur] != '@' || cur == pos)
    {
        return 0;
    }
    ++cur;
    const std::size_t domainStart = cur;
    bool hasDot = false;
    while (cur < input.size() && IsEmailDomainChar(static_cast<unsigned char>(input[cur])))
    {
        if (input[cur] == '.')
        {
            hasDot = true;
        }
        ++cur;
    }
    if (!hasDot || cur <= domainStart + 2)
    {
        return 0;
    }
    return cur;
}
} // namespace

std::string RedactSensitiveDiagnostics(std::string_view input)
{
    std::string out;
    out.reserve(input.size());

    std::size_t i = 0;
    while (i < input.size())
    {
        if (const std::size_t pathEnd = MatchSensitivePathEnd(input, i); pathEnd > i)
        {
            out.append("[REDACTED_PATH]");
            i = pathEnd;
            continue;
        }

        if (StartsWithIgnoreCase(input, i, "bearer "))
        {
            out.append("Bearer [REDACTED_TOKEN]");
            i += 7;
            while (i < input.size() && IsTokenChar(static_cast<unsigned char>(input[i])))
            {
                ++i;
            }
            continue;
        }

        bool matchedSecretKey = false;
        for (std::string_view key : {"token=", "token:", "api_key=", "apikey=", "secret=", "password=", "auth="})
        {
            if (StartsWithIgnoreCase(input, i, key) &&
                (i == 0 || !std::isalnum(static_cast<unsigned char>(input[i - 1]))))
            {
                out.append(input.substr(i, key.size()));
                out.append("[REDACTED_TOKEN]");
                i += key.size();
                while (i < input.size() && input[i] == ' ')
                {
                    ++i;
                }
                while (i < input.size() && IsTokenChar(static_cast<unsigned char>(input[i])))
                {
                    ++i;
                }
                matchedSecretKey = true;
                break;
            }
        }
        if (matchedSecretKey)
        {
            continue;
        }

        if (const std::size_t emailEnd = MatchEmailEnd(input, i); emailEnd > i)
        {
            out.append("[REDACTED_EMAIL]");
            i = emailEnd;
            continue;
        }

        out.push_back(input[i]);
        ++i;
    }

    return out;
}

std::string CollectRedactedBugReportContext(const BugReportContextInput& input, std::size_t maxBytes)
{
    if (maxBytes == 0)
    {
        return {};
    }

    std::ostringstream oss;
    oss << "desktop game\n";
    oss << "version " << (input.buildVersion.empty() ? "unknown" : input.buildVersion) << "\n";
    oss << "window " << std::max(0, input.windowWidth) << "x" << std::max(0, input.windowHeight) << "\n";
    oss << "fps_cap " << std::max(0, input.fpsCap) << "\n";
    oss << "language " << (input.language.empty() ? "en" : input.language);

    if (!input.recentErrorCodes.empty())
    {
        oss << "\nerrors ";
        bool first = true;
        for (const std::string_view code : input.recentErrorCodes)
        {
            if (code.empty())
            {
                continue;
            }
            if (!first)
            {
                oss << ", ";
            }
            oss << code;
            first = false;
        }
    }

    std::string redacted = RedactSensitiveDiagnostics(oss.str());
    if (redacted.size() > maxBytes)
    {
        redacted.resize(maxBytes);
    }
    return redacted;
}
} // namespace Core::Utilities
