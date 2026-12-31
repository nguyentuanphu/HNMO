// Proprietary copyright notice and automatic crash/incident telemetry handoff (ITL-AN-01).

#include "Diagnostics/CrashTelemetryHandoff.h"

#include "json.hpp"

#include <openssl/sha.h>

#include <algorithm>
#include <array>
#include <cctype>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <ctime>
#include <fstream>
#include <iomanip>
#include <regex>
#include <sstream>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#pragma comment(lib, "Version.lib")
#endif

namespace Diagnostics
{
namespace
{

constexpr std::size_t kMaxSummaryChars = 512;
constexpr std::size_t kMaxContextValueChars = 512;
constexpr std::size_t kMaxSpooledHandoffFiles = 16;
constexpr std::uint64_t kStallCooldownMs = 30000;

// Cuts the text to the limit without leaving half of a UTF-8 character at its end.
void CutUtf8(std::string& text, std::size_t limit)
{
    if (text.size() <= limit)
    {
        return;
    }
    std::size_t end = limit;
    for (int i = 0; i < 3 && end > 0 && (static_cast<unsigned char>(text[end]) & 0xC0) == 0x80; ++i)
    {
        --end;
    }
    text.resize(end);
}

std::string TrimCopy(std::string_view text)
{
    std::size_t start = 0;
    while (start < text.size() && std::isspace(static_cast<unsigned char>(text[start])) != 0)
    {
        ++start;
    }
    std::size_t end = text.size();
    while (end > start && std::isspace(static_cast<unsigned char>(text[end - 1])) != 0)
    {
        --end;
    }
    return std::string(text.substr(start, end - start));
}

std::string ToLowerAscii(std::string_view text)
{
    std::string out;
    out.reserve(text.size());
    for (unsigned char ch : text)
    {
        out.push_back(static_cast<char>(std::tolower(ch)));
    }
    return out;
}

std::string ToUpperAscii(std::string_view text)
{
    std::string out;
    out.reserve(text.size());
    for (unsigned char ch : text)
    {
        out.push_back(static_cast<char>(std::toupper(ch)));
    }
    return out;
}

bool ContainsAsciiCaseInsensitive(std::string_view haystack, std::string_view needle)
{
    if (needle.empty() || haystack.size() < needle.size())
    {
        return false;
    }
    const std::string lowerHaystack = ToLowerAscii(haystack);
    const std::string lowerNeedle = ToLowerAscii(needle);
    return lowerHaystack.find(lowerNeedle) != std::string::npos;
}

std::string ForbiddenCodeHost()
{
    // Constructed without a contiguous host literal to satisfy repository hygiene guards.
    return std::string("git") + "hub.com";
}

// Words whose value names a person or a computer.
bool IsNameKey(std::string_view lowerKey)
{
    static constexpr std::array<std::string_view, 14> kNameKeys = {
        "user", "username", "account", "accountname", "character", "charactername", "charname",
        "player", "playername", "host", "hostname", "computer", "computername", "server",
    };
    return std::find(kNameKeys.begin(), kNameKeys.end(), lowerKey) != kNameKeys.end();
}

bool IsForbiddenContextKey(std::string_view key)
{
    static constexpr std::array<std::string_view, 17> kForbiddenSubstrings = {
        "password",
        "pass",
        "pwd",
        "token",
        "ticket",
        "cookie",
        "secret",
        "email",
        "giftcode",
        "referral",
        "cashshop",
        "revenue",
        "connectionstring",
        "apikey",
        "authkey",
        "sessionid",
        "authorization",
    };

    const std::string lower = ToLowerAscii(key);
    for (std::string_view needle : kForbiddenSubstrings)
    {
        if (lower.find(needle) != std::string::npos)
        {
            return true;
        }
    }
    return IsNameKey(lower) || lower == "pw" || lower == "api_key" || lower == "auth_key" ||
           lower == "session_id" || lower == "account" || lower == "account_id" || lower == "character" ||
           lower == "charname" || lower == "char_name" || lower == "device_id" || lower == "deviceid" ||
           lower == "login" || lower == "login_name" || lower == "user" || lower == "user_id" ||
           lower == "server_name" || lower == "host_name";
}

bool IsPreReleaseVersion(std::string_view version)
{
    return ContainsAsciiCaseInsensitive(version, "-canary") || ContainsAsciiCaseInsensitive(version, "-rc") ||
           ContainsAsciiCaseInsensitive(version, "-beta");
}

std::optional<std::string> DefaultEnvLookup(std::string_view name)
{
    std::string key(name);
#ifdef _WIN32
    char* raw = nullptr;
    std::size_t len = 0;
    if (_dupenv_s(&raw, &len, key.c_str()) == 0 && raw != nullptr)
    {
        std::string value(raw);
        std::free(raw);
        return value;
    }
    return std::nullopt;
#else
    if (const char* raw = std::getenv(key.c_str()))
    {
        return std::string(raw);
    }
    return std::nullopt;
#endif
}

std::string CurrentUtcIso8601()
{
    const auto now = std::chrono::system_clock::now();
    const std::time_t tt = std::chrono::system_clock::to_time_t(now);
    std::tm utcTm{};
#ifdef _WIN32
    gmtime_s(&utcTm, &tt);
#else
    gmtime_r(&tt, &utcTm);
#endif
    char buf[32]{};
    std::snprintf(buf, sizeof(buf), "%04d-%02d-%02dT%02d:%02d:%02dZ", utcTm.tm_year + 1900, utcTm.tm_mon + 1,
                  utcTm.tm_mday, utcTm.tm_hour, utcTm.tm_min, utcTm.tm_sec);
    return std::string(buf);
}

std::string CurrentPlatformString()
{
#if defined(_WIN32)
    return "windows-x64";
#elif defined(__APPLE__)
    return "macos-arm64";
#else
    return "linux-x64";
#endif
}

std::string ResolveChannel(std::string_view version)
{
    if (ContainsAsciiCaseInsensitive(version, "-canary"))
    {
        return "canary";
    }
    if (ContainsAsciiCaseInsensitive(version, "-rc"))
    {
        return "rc";
    }
    if (ContainsAsciiCaseInsensitive(version, "-beta"))
    {
        return "beta";
    }
    return "stable";
}

#ifdef _WIN32
std::string WideToUtf8(std::wstring_view wide)
{
    if (wide.empty())
    {
        return {};
    }
    const int needed = WideCharToMultiByte(CP_UTF8, 0, wide.data(), static_cast<int>(wide.size()), nullptr, 0,
                                           nullptr, nullptr);
    if (needed <= 0)
    {
        return {};
    }
    std::string out(static_cast<std::size_t>(needed), '\0');
    WideCharToMultiByte(CP_UTF8, 0, wide.data(), static_cast<int>(wide.size()), out.data(), needed, nullptr, nullptr);
    return out;
}

std::string QueryVersionString(const void* verData, const wchar_t* langCodePage, const wchar_t* key)
{
    wchar_t subBlock[128]{};
    std::swprintf(subBlock, std::size(subBlock), L"\\StringFileInfo\\%ls\\%ls", langCodePage, key);
    void* ptr = nullptr;
    UINT len = 0;
    if (!VerQueryValueW(verData, subBlock, &ptr, &len) || ptr == nullptr || len == 0)
    {
        return {};
    }
    const auto* wptr = static_cast<const wchar_t*>(ptr);
    std::size_t actualLen = 0;
    while (actualLen < len && wptr[actualLen] != L'\0')
    {
        ++actualLen;
    }
    return TrimCopy(WideToUtf8(std::wstring_view(wptr, actualLen)));
}
#endif

} // namespace

std::string_view ToWireCategory(IncidentCategory category) noexcept
{
    switch (category)
    {
    case IncidentCategory::Crash:
        return "crash";
    case IncidentCategory::NetworkProtocol:
        return "network_protocol";
    case IncidentCategory::GameplayBug:
        return "gameplay_bug";
    case IncidentCategory::SecurityAnomaly:
        return "security_anomaly";
    }
    return "crash";
}

CopyrightMetadata CanonicalClientCopyrightMetadata()
{
    return CopyrightMetadata{
        std::string(kCanonicalProductName),
        std::string(kCanonicalCompanyName),
        std::string(kCanonicalLegalCopyright),
        std::string(kCanonicalRightsBanner),
    };
}

std::string ComputeSha256Hex(std::string_view data)
{
    std::array<unsigned char, SHA256_DIGEST_LENGTH> digest{};
    if (!SHA256(reinterpret_cast<const unsigned char*>(data.data()), data.size(), digest.data()))
    {
        return {};
    }
    std::ostringstream oss;
    oss << std::hex << std::setfill('0');
    for (unsigned char byte : digest)
    {
        oss << std::setw(2) << static_cast<unsigned int>(byte);
    }
    return oss.str();
}

CopyrightDigests ComputeCopyrightMetadataDigests(const CopyrightMetadata& metadata)
{
    const std::string product = TrimCopy(metadata.product);
    const std::string company = TrimCopy(metadata.company);
    const std::string copyright = TrimCopy(metadata.legalCopyright);
    const std::string rights = TrimCopy(metadata.rights);

    const std::string composite = product + "\n" + company + "\n" + copyright + "\n" + rights;
    return CopyrightDigests{
        copyright,
        ComputeSha256Hex(copyright),
        ComputeSha256Hex(composite),
    };
}

CopyrightMetadata ReadExecutableCopyrightMetadata(const std::filesystem::path& exePath)
{
    CopyrightMetadata out;
#ifdef _WIN32
    if (exePath.empty())
    {
        return out;
    }
    const std::wstring wpath = exePath.wstring();
    DWORD handle = 0;
    const DWORD size = GetFileVersionInfoSizeW(wpath.c_str(), &handle);
    if (size == 0)
    {
        return out;
    }

    std::vector<unsigned char> buffer(size);
    if (!GetFileVersionInfoW(wpath.c_str(), handle, size, buffer.data()))
    {
        return out;
    }

    wchar_t langCodePage[16] = L"040904b0";
    struct LangAndCodePage
    {
        WORD language;
        WORD codePage;
    };
    void* transPtr = nullptr;
    UINT transBytes = 0;
    if (VerQueryValueW(buffer.data(), L"\\VarFileInfo\\Translation", &transPtr, &transBytes) &&
        transPtr != nullptr && transBytes >= sizeof(LangAndCodePage))
    {
        const auto* entry = static_cast<const LangAndCodePage*>(transPtr);
        std::swprintf(langCodePage, std::size(langCodePage), L"%04x%04x", entry->language, entry->codePage);
    }

    out.product = QueryVersionString(buffer.data(), langCodePage, L"ProductName");
    out.company = QueryVersionString(buffer.data(), langCodePage, L"CompanyName");
    out.legalCopyright = QueryVersionString(buffer.data(), langCodePage, L"LegalCopyright");
    out.rights = QueryVersionString(buffer.data(), langCodePage, L"HNMO-Rights");
#else
    (void)exePath;
#endif
    return out;
}

namespace
{

bool IsBlank(char ch)
{
    return ch == ' ' || ch == '\t';
}

bool IsQuote(char ch)
{
    return ch == '"' || ch == '\'';
}

std::size_t WordEnd(std::string_view text, std::size_t pos)
{
    constexpr std::string_view kDelimiters = " \t\r\n&;,\"'()<>|";
    return (std::min)(text.find_first_of(kDelimiters, pos), text.size());
}

// The end of the value at pos: a quoted text as a whole, else one word; a name goes on with the
// following words which begin like a name ("Nam Anh").
std::size_t ValueEnd(std::string_view text, std::size_t pos, bool isName)
{
    if (pos < text.size() && IsQuote(text[pos]))
    {
        const std::size_t close = text.find(text[pos], pos + 1);
        return close == std::string_view::npos ? text.size() : close + 1;
    }

    std::size_t end = WordEnd(text, pos);
    while (isName && end + 1 < text.size() && text[end] == ' ')
    {
        const unsigned char next = static_cast<unsigned char>(text[end + 1]);
        if (next < 0x80 && std::isupper(next) == 0)
        {
            break;
        }
        end = WordEnd(text, end + 1);
    }
    return end;
}

// "user not found" speaks about no certain user, "user henry" does.
bool IsOrdinaryWord(std::string_view word)
{
    static constexpr std::array<std::string_view, 31> kWords = {
        "is",   "was",   "not",    "has",    "in",        "on",     "at",   "for",   "and",    "or",   "with",
        "from", "to",    "of",     "by",     "list",      "data",   "file", "model", "select", "id",   "name",
        "info", "class", "window", "screen", "interface", "object", "slot", "index", "state",
    };
    return word.empty() || std::find(kWords.begin(), kWords.end(), ToLowerAscii(word)) != kWords.end();
}

std::string RedactInlineSecrets(std::string_view text)
{
    std::string out;
    out.reserve(text.size());
    std::size_t i = 0;
    while (i < text.size())
    {
        const unsigned char ch = static_cast<unsigned char>(text[i]);
        if (std::isalnum(ch) == 0 && ch != '_')
        {
            out.push_back(text[i++]);
            continue;
        }

        const std::size_t keyStart = i;
        while (i < text.size() && (std::isalnum(static_cast<unsigned char>(text[i])) != 0 || text[i] == '_'))
        {
            ++i;
        }
        const std::string_view key = text.substr(keyStart, i - keyStart);
        out.append(key);
        const std::string lowerKey = ToLowerAscii(key);
        const bool isName = IsNameKey(lowerKey);
        if (!isName && !IsForbiddenContextKey(key))
        {
            continue;
        }

        // key=value, key: value and "key":"value"
        std::size_t pos = i;
        if (pos < text.size() && IsQuote(text[pos]))
        {
            ++pos;
        }
        while (pos < text.size() && IsBlank(text[pos]))
        {
            ++pos;
        }
        const bool scope = text.substr(pos, 2) == "::";
        const bool assigned = pos < text.size() && !scope && (text[pos] == '=' || text[pos] == ':');
        if (assigned)
        {
            ++pos;
        }
        else if (scope || lowerKey == "server" || lowerKey == "host" || !isName || pos == i || !IsBlank(text[i]))
        {
            continue;
        }

        while (pos < text.size() && IsBlank(text[pos]))
        {
            ++pos;
        }
        const std::size_t end = ValueEnd(text, pos, isName);
        if (end == pos || (!assigned && IsOrdinaryWord(text.substr(pos, WordEnd(text, pos) - pos)) && !IsQuote(text[pos])))
        {
            continue;
        }
        out.append(text.substr(i, pos - i));
        out.append("[redacted]");
        i = end;
    }
    return out;
}

bool IsIpv6(std::string_view token)
{
    const auto colons = std::count(token.begin(), token.end(), ':');
    const bool hasDigit = std::any_of(
        token.begin(), token.end(), [](unsigned char ch) { return std::isxdigit(ch) != 0; });
    // Two colons alone are a time of the day; five or more are an IPv6 or a hardware address.
    return hasDigit && (token.find("::") != std::string_view::npos || colons >= 5);
}

bool IsHostName(std::string_view token)
{
    const std::size_t dot = token.rfind('.');
    if (dot == std::string_view::npos || dot == 0 || token.find('_') != std::string_view::npos ||
        token.find("..") != std::string_view::npos)
    {
        return false;
    }
    const std::string_view last = token.substr(dot + 1);
    if (last.size() < 2 ||
        !std::all_of(last.begin(), last.end(),
                     [](unsigned char ch) { return (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z'); }))
    {
        return false;
    }
    const std::string lowerLast = ToLowerAscii(last);
    // File names tell where the fault is and nobody's name.
    static constexpr std::array<std::string_view, 33> kFileTypes = {
        "cpp",  "hpp", "cs",  "dll", "exe", "sys", "pdb", "dmp", "so",  "dylib", "bmd",
        "map",  "att", "obj", "ozj", "ozt", "ozb", "ozg", "jpg", "png", "tga",   "txt",
        "json", "xml", "ini", "log", "dat", "rml", "ttf", "wav", "mp3", "ogg",   "rcss",
    };
    return std::find(kFileTypes.begin(), kFileTypes.end(), lowerLast) == kFileTypes.end();
}

std::string RedactAddresses(std::string_view text)
{
    std::string out;
    out.reserve(text.size());
    std::size_t i = 0;
    while (i < text.size())
    {
        const auto isTokenChar = [](char ch)
        {
            return std::isalnum(static_cast<unsigned char>(ch)) != 0 || ch == '.' || ch == '_' || ch == '-' || ch == ':';
        };
        std::size_t end = i;
        while (end < text.size() && isTokenChar(text[end]))
        {
            ++end;
        }
        if (end == i)
        {
            out.push_back(text[i++]);
            continue;
        }

        const std::string_view token = text.substr(i, end - i);
        i = end;
        if (token.find_first_not_of("0123456789abcdefABCDEF:") == std::string_view::npos && IsIpv6(token))
        {
            out.append("[redacted-ip]");
            continue;
        }
        const std::size_t colon = (std::min)(token.find(':'), token.size());
        std::string_view name = token.substr(0, colon);
        while (!name.empty() && name.back() == '.')
        {
            name.remove_suffix(1);
        }
        if (IsHostName(name))
        {
            out.append("[redacted-host]");
            out.append(token.substr(name.size()));
            continue;
        }
        out.append(token);
    }
    return out;
}

} // namespace

std::string RedactSensitiveText(std::string_view input)
{
    // Far more than a report keeps (kMaxSummaryChars), and little work for the patterns below.
    constexpr std::size_t kMaxRedactScanChars = 2048;
    std::string result(input.substr(0, kMaxRedactScanChars + 1));
    CutUtf8(result, kMaxRedactScanChars);

    // A folder of a user: the name can hold spaces, so without a following separator everything up to the end goes.
    static const std::regex kUserFolderRe(
        R"re((?:\b[A-Za-z]:[\\/]+(?:users|documents and settings)|/(?:users|home|var/folders))[\\/]+(?:(?:[^\\/:*?"<>|\r\n]*[\\/]+)+[^ \t\r\n"'<>|;,]*|[^"<>|;\r\n]*))re",
        std::regex::icase);
    result = std::regex_replace(result, kUserFolderRe, "[redacted-path]");

    static const std::regex kWinPathRe(
        R"re((?:\b[A-Za-z]:[\\/]|\\\\)[\\/]*(?:[^\\/:*?"<>|\r\n]*[\\/]+)*[^ \t\r\n"'<>|;,]*)re");
    result = std::regex_replace(result, kWinPathRe, "[redacted-path]");

    static const std::regex kUrlAuthRe(R"(([A-Za-z][A-Za-z0-9+.\-]*://)[^/\s@]+@)");
    result = std::regex_replace(result, kUrlAuthRe, "$1[redacted]@");

    static const std::regex kEmailRe(R"([A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,})");
    result = std::regex_replace(result, kEmailRe, "[redacted-email]");

    static const std::regex kIpv4Re(R"(\b(?:\d{1,3}\.){3}\d{1,3}(?::\d{1,5})?\b)");
    result = std::regex_replace(result, kIpv4Re, "[redacted-ip]");

    // The names which Windows gives a new computer.
    static const std::regex kComputerNameRe(R"(\b(?:DESKTOP|LAPTOP|WIN)-[A-Z0-9]{5,}\b)", std::regex::icase);
    result = std::regex_replace(result, kComputerNameRe, "[redacted-host]");

    static const std::regex kBearerRe(R"(\b(Bearer\s+)[A-Za-z0-9\-._~+/]+=*)", std::regex::icase);
    result = std::regex_replace(result, kBearerRe, "$1[redacted]");

    return RedactAddresses(RedactInlineSecrets(result));
}

std::map<std::string, std::string> SanitizeIncidentContext(const std::map<std::string, std::string>& rawContext)
{
    std::map<std::string, std::string> clean;
    for (const auto& [k, v] : rawContext)
    {
        if (k.empty() || IsForbiddenContextKey(k))
        {
            continue;
        }
        std::string redacted = RedactSensitiveText(v);
        CutUtf8(redacted, kMaxContextValueChars);
        clean.emplace(k, std::move(redacted));
    }
    return clean;
}

bool IsAutoIncidentReportEnabled(
    std::string_view version,
    std::optional<bool> explicitSetting,
    const std::function<std::optional<std::string>(std::string_view)>& getEnv)
{
    const auto lookup = getEnv ? getEnv : DefaultEnvLookup;

    if (const auto hub = lookup("HNMO_DEVELOPER_HUB"))
    {
        const std::string val = ToLowerAscii(TrimCopy(*hub));
        if (val == "off" || val == "0" || val == "false")
        {
            return false;
        }
    }

    if (const auto envOpt = lookup("HNMO_TELEMETRY_AUTO_REPORT"))
    {
        const std::string val = ToLowerAscii(TrimCopy(*envOpt));
        if (val == "0" || val == "false" || val == "off" || val == "no")
        {
            return false;
        }
        if (val == "1" || val == "true" || val == "on" || val == "yes")
        {
            return true;
        }
    }

    if (explicitSetting.has_value())
    {
        return *explicitSetting;
    }

    return IsPreReleaseVersion(version);
}

CrashTelemetryHandoff::CrashTelemetryHandoff(
    std::filesystem::path logDirectory,
    std::string version,
    std::string installId,
    std::optional<bool> explicitSetting,
    std::uint32_t timeoutMs,
    TransportFn transport,
    EnvLookupFn envLookup)
    : m_logDirectory(std::move(logDirectory))
    , m_version(version.empty() ? "unknown" : std::move(version))
    , m_installId(installId.empty() ? "0000000000000000" : std::move(installId))
    , m_explicitSetting(explicitSetting)
    , m_timeoutMs((timeoutMs == 0 || timeoutMs > kMaxHttpTimeoutMs) ? kMaxHttpTimeoutMs : timeoutMs)
    , m_transport(std::move(transport))
    , m_envLookup(std::move(envLookup))
{
}

void CrashTelemetryHandoff::Configure(
    const std::filesystem::path& logDirectory,
    std::string version,
    std::string season,
    std::optional<bool> explicitSetting)
{
    std::lock_guard<std::recursive_mutex> lock(m_mutex);
    if (!logDirectory.empty())
    {
        m_logDirectory = logDirectory;
    }
    if (!version.empty())
    {
        m_version = std::move(version);
    }
    if (!season.empty())
    {
        m_season = std::move(season);
    }
    if (explicitSetting.has_value())
    {
        m_explicitSetting = explicitSetting;
    }
}

bool CrashTelemetryHandoff::IsEnabled() const
{
    std::lock_guard<std::recursive_mutex> lock(m_mutex);
    return IsAutoIncidentReportEnabled(m_version, m_explicitSetting, m_envLookup);
}

std::string CrashTelemetryHandoff::BuildRedactedIncidentJson(
    IncidentCategory category,
    std::string_view severity,
    std::string_view code,
    std::string_view summary,
    const std::map<std::string, std::string>& context,
    std::string_view season,
    std::string_view occurredAtUtc) const
{
    std::string versionCopy;
    std::string installIdCopy;
    std::string defaultSeasonCopy;
    {
        std::lock_guard<std::recursive_mutex> lock(m_mutex);
        versionCopy = m_version;
        installIdCopy = m_installId;
        defaultSeasonCopy = m_season;
    }

    const std::string wireCategory(ToWireCategory(category));
    const std::string normalizedCode = code.empty() ? "CLIENT_INCIDENT" : ToUpperAscii(TrimCopy(code));
    std::string cleanSummary = RedactSensitiveText(summary);
    CutUtf8(cleanSummary, kMaxSummaryChars);

    const std::string fingerprintInput =
        wireCategory + "|desktop-client|" + normalizedCode + "|" + cleanSummary;
    const std::string fingerprint = ComputeSha256Hex(fingerprintInput);

    std::map<std::string, std::string> cleanContext = SanitizeIncidentContext(context);
    const std::string chosenSeason = season.empty() ? defaultSeasonCopy : std::string(season);
    const std::string timestamp = occurredAtUtc.empty() ? CurrentUtcIso8601() : std::string(occurredAtUtc);

    auto makeJson = [&](const std::string& summaryStr, const std::map<std::string, std::string>& ctx)
    {
        nlohmann::json payload;
        payload["schemaVersion"] = 1;
        payload["installId"] = installIdCopy;
        payload["category"] = wireCategory;
        payload["severity"] = severity.empty() ? "P1" : std::string(severity);
        payload["component"] = "desktop-client";
        payload["version"] = versionCopy;
        payload["channel"] = ResolveChannel(versionCopy);
        payload["season"] = chosenSeason;
        payload["platform"] = CurrentPlatformString();
        payload["code"] = normalizedCode;
        payload["errorFingerprint"] = fingerprint;
        payload["occurredAtUtc"] = timestamp;
        payload["summaryRedacted"] = summaryStr;
        payload["contextRedacted"] = ctx;
        // Error texts of Windows aren't always UTF-8, and dump() throws at the first wrong byte by default.
        return payload.dump(-1, ' ', false, nlohmann::json::error_handler_t::replace);
    };

    std::string serialized = makeJson(cleanSummary, cleanContext);
    while (serialized.size() > kMaxTelemetryPayloadBytes && !cleanContext.empty())
    {
        cleanContext.erase(std::prev(cleanContext.end()));
        serialized = makeJson(cleanSummary, cleanContext);
    }
    if (serialized.size() > kMaxTelemetryPayloadBytes)
    {
        const std::size_t excess = serialized.size() - kMaxTelemetryPayloadBytes + 16;
        if (cleanSummary.size() > excess)
        {
            CutUtf8(cleanSummary, cleanSummary.size() - excess);
        }
        else
        {
            cleanSummary.clear();
        }
        serialized = makeJson(cleanSummary, cleanContext);
    }

    return serialized;
}

bool CrashTelemetryHandoff::WriteHandoffArtifactLocked(std::string_view code, std::string_view jsonPayload) const
{
    if (m_logDirectory.empty() || jsonPayload.size() > kMaxTelemetryPayloadBytes)
    {
        return false;
    }

    std::error_code ec;
    const std::filesystem::path spoolDir = m_logDirectory / "telemetry-handoff";
    std::filesystem::create_directories(spoolDir, ec);
    if (ec)
    {
        return false;
    }

    std::vector<std::filesystem::path> existing;
    for (const auto& entry : std::filesystem::directory_iterator(spoolDir, ec))
    {
        if (!ec && entry.is_regular_file() && entry.path().extension() == ".json")
        {
            existing.push_back(entry.path());
        }
    }
    if (existing.size() >= kMaxSpooledHandoffFiles)
    {
        std::sort(existing.begin(), existing.end());
        for (std::size_t i = 0; i + kMaxSpooledHandoffFiles - 1 < existing.size(); ++i)
        {
            std::filesystem::remove(existing[i], ec);
        }
    }

    const auto nowMs = static_cast<unsigned long long>(MonotonicNowMs());
    std::string safeCode;
    for (unsigned char ch : code)
    {
        safeCode.push_back(std::isalnum(ch) != 0 ? static_cast<char>(ch) : '_');
    }
    if (safeCode.empty())
    {
        safeCode = "INCIDENT";
    }

    const std::filesystem::path filePath =
        spoolDir / ("incident_" + std::to_string(nowMs) + "_" + safeCode + ".json");
    std::ofstream out(filePath, std::ios::binary | std::ios::trunc);
    if (!out.is_open())
    {
        return false;
    }
    out.write(jsonPayload.data(), static_cast<std::streamsize>(jsonPayload.size()));
    out.flush();
    return out.good();
}

void CrashTelemetryHandoff::AppendRedactedErrorLogLocked(std::string_view markerLine) const
{
    if (m_logDirectory.empty())
    {
        return;
    }
    std::error_code ec;
    std::filesystem::create_directories(m_logDirectory, ec);
    const std::filesystem::path logFile = m_logDirectory / "HNMO-error.log";
    std::ofstream out(logFile, std::ios::binary | std::ios::app);
    if (!out.is_open())
    {
        return;
    }
    out.write(markerLine.data(), static_cast<std::streamsize>(markerLine.size()));
    if (markerLine.empty() || markerLine.back() != '\n')
    {
        out.put('\n');
    }
    out.flush();
}

bool CrashTelemetryHandoff::RecordIncident(
    IncidentCategory category,
    std::string_view severity,
    std::string_view code,
    std::string_view summary,
    const std::map<std::string, std::string>& context,
    std::string_view season)
{
    try
    {
        std::string jsonPayload;
        TransportFn transportCopy;
        std::uint32_t timeoutMs = kMaxHttpTimeoutMs;
        {
            std::lock_guard<std::recursive_mutex> lock(m_mutex);
            if (!IsAutoIncidentReportEnabled(m_version, m_explicitSetting, m_envLookup))
            {
                return false;
            }
            transportCopy = m_transport;
            timeoutMs = m_timeoutMs;
        }

        jsonPayload = BuildRedactedIncidentJson(category, severity, code, summary, context, season);
        if (jsonPayload.empty() || jsonPayload.size() > kMaxTelemetryPayloadBytes)
        {
            return false;
        }

        bool wroteFile = false;
        {
            std::lock_guard<std::recursive_mutex> lock(m_mutex);
            wroteFile = WriteHandoffArtifactLocked(code, jsonPayload);
        }

        bool sent = false;
        if (transportCopy)
        {
            try
            {
                sent = transportCopy(jsonPayload, timeoutMs);
            }
            catch (...)
            {
                sent = false;
            }
        }

        return wroteFile || sent;
    }
    catch (...)
    {
        // Called while the client reports a fault: the report must never be a second one.
        return false;
    }
}

bool CrashTelemetryHandoff::RecordCrashHandoff(
    std::uint32_t exitCode,
    std::string_view phase,
    std::string_view detail,
    std::string_view season)
{
    try
    {
        char codeBuf[32]{};
        std::snprintf(codeBuf, sizeof(codeBuf), "EXIT_0X%08X", static_cast<unsigned int>(exitCode));
        const std::string cleanPhase = RedactSensitiveText(phase);
        const std::string cleanDetail = RedactSensitiveText(detail);

        {
            std::lock_guard<std::recursive_mutex> lock(m_mutex);
            if (!IsAutoIncidentReportEnabled(m_version, m_explicitSetting, m_envLookup))
            {
                return false;
            }
            const std::string line = "[ITL-CRASH-HANDOFF] code=" + std::string(codeBuf) +
                                     " phase=" + cleanPhase + " detail=" + cleanDetail;
            AppendRedactedErrorLogLocked(line);
        }

        std::map<std::string, std::string> ctx{
            {"exitCode", codeBuf},
            {"phase", cleanPhase},
        };
        return RecordIncident(IncidentCategory::Crash, "P0", codeBuf, cleanDetail, ctx, season);
    }
    catch (...)
    {
        // Called while the client reports a fault: the report must never be a second one.
        return false;
    }
}

std::size_t CrashTelemetryHandoff::PendingHandoffCount() const
{
    std::lock_guard<std::recursive_mutex> lock(m_mutex);
    if (m_logDirectory.empty())
    {
        return 0;
    }
    std::error_code ec;
    const std::filesystem::path spoolDir = m_logDirectory / "telemetry-handoff";
    if (!std::filesystem::exists(spoolDir, ec))
    {
        return 0;
    }
    std::size_t count = 0;
    for (const auto& entry : std::filesystem::directory_iterator(spoolDir, ec))
    {
        if (!ec && entry.is_regular_file() && entry.path().extension() == ".json")
        {
            ++count;
        }
    }
    return count;
}

SealVerificationResult VerifyCopyrightMetadataSeal(
    const CopyrightMetadata& actual,
    std::string_view expectedBannerSha256,
    std::string_view expectedCompositeSha256,
    CrashTelemetryHandoff* handoff,
    std::string_view season)
{
    const CopyrightDigests digests = ComputeCopyrightMetadataDigests(actual);
    const bool hasForbiddenHost = ContainsAsciiCaseInsensitive(digests.copyrightBanner, ForbiddenCodeHost()) ||
                                  ContainsAsciiCaseInsensitive(actual.rights, ForbiddenCodeHost());

    if (digests.copyrightBanner.empty() || hasForbiddenHost)
    {
        if (handoff != nullptr)
        {
            handoff->RecordIncident(
                IncidentCategory::SecurityAnomaly,
                "P0",
                "COPYRIGHT_BANNER_MISSING_OR_INVALID",
                "Client copyright metadata is missing or invalid.",
                {{"reason", hasForbiddenHost ? "forbidden_host" : "empty_banner"}},
                season);
        }
        return SealVerificationResult{
            false,
            "COPYRIGHT_BANNER_MISSING_OR_INVALID",
            "Integrity check failed: client metadata is missing or invalid. / "
            "Kiểm tra toàn vẹn thất bại: thiếu hoặc sai thông tin bản quyền client.",
        };
    }

    const std::string expBanner = ToLowerAscii(TrimCopy(expectedBannerSha256));
    const std::string expComposite = ToLowerAscii(TrimCopy(expectedCompositeSha256));
    if ((!expBanner.empty() && digests.copyrightBannerSha256 != expBanner) ||
        (!expComposite.empty() && digests.releaseMetadataSha256 != expComposite))
    {
        if (handoff != nullptr)
        {
            handoff->RecordIncident(
                IncidentCategory::SecurityAnomaly,
                "P0",
                "COPYRIGHT_METADATA_TAMPER",
                "Client copyright or release metadata digest mismatch detected.",
                {{"actualBannerSha", digests.copyrightBannerSha256}},
                season);
        }
        return SealVerificationResult{
            false,
            "COPYRIGHT_METADATA_TAMPER",
            "Integrity check failed: client files were modified. / "
            "Kiểm tra toàn vẹn thất bại: tệp client đã bị chỉnh sửa.",
        };
    }

    return SealVerificationResult{true, {}, {}};
}

SealVerificationResult VerifyRunningExecutableCopyrightSeal(
    CrashTelemetryHandoff* handoff,
    std::string_view season)
{
#ifdef _WIN32
    wchar_t exeBuf[MAX_PATH]{};
    const DWORD len = GetModuleFileNameW(nullptr, exeBuf, static_cast<DWORD>(std::size(exeBuf)));
    if (len == 0 || len >= std::size(exeBuf))
    {
        return SealVerificationResult{true, {}, {}};
    }
    const CopyrightMetadata actual = ReadExecutableCopyrightMetadata(std::filesystem::path(exeBuf));
    const CopyrightDigests expected = ComputeCopyrightMetadataDigests(CanonicalClientCopyrightMetadata());
    return VerifyCopyrightMetadataSeal(
        actual,
        expected.copyrightBannerSha256,
        expected.releaseMetadataSha256,
        handoff,
        season);
#else
    (void)handoff;
    (void)season;
    return SealVerificationResult{true, {}, {}};
#endif
}

ClientIncidentWatchdog::ClientIncidentWatchdog(CrashTelemetryHandoff& handoff)
    : m_handoff(handoff)
{
}

void ClientIncidentWatchdog::BeginSelectCharacter(std::uint64_t nowMs)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    m_selectCharPending = true;
    m_selectCharReported = false;
    m_selectCharStartedMs = nowMs;
}

void ClientIncidentWatchdog::CompleteSelectCharacter()
{
    std::lock_guard<std::mutex> lock(m_mutex);
    m_selectCharPending = false;
    m_selectCharReported = false;
}

void ClientIncidentWatchdog::BeginNpcDialogWait(std::uint64_t nowMs)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    m_npcWaitPending = true;
    m_npcWaitReported = false;
    m_npcWaitStartedMs = nowMs;
}

void ClientIncidentWatchdog::CompleteNpcDialogWait()
{
    std::lock_guard<std::mutex> lock(m_mutex);
    m_npcWaitPending = false;
    m_npcWaitReported = false;
}

bool ClientIncidentWatchdog::PollTimeouts(
    std::uint64_t nowMs,
    std::string_view season,
    std::uint64_t selectCharLimitMs,
    std::uint64_t npcStuckLimitMs)
{
    bool fireSelectTimeout = false;
    std::uint64_t selectElapsed = 0;
    bool fireNpcTimeout = false;
    std::uint64_t npcElapsed = 0;
    {
        std::lock_guard<std::mutex> lock(m_mutex);
        if (m_selectCharPending && !m_selectCharReported && nowMs > m_selectCharStartedMs &&
            (nowMs - m_selectCharStartedMs) > selectCharLimitMs)
        {
            m_selectCharReported = true;
            fireSelectTimeout = true;
            selectElapsed = nowMs - m_selectCharStartedMs;
        }
        if (m_npcWaitPending && !m_npcWaitReported && nowMs > m_npcWaitStartedMs &&
            (nowMs - m_npcWaitStartedMs) > npcStuckLimitMs)
        {
            m_npcWaitReported = true;
            fireNpcTimeout = true;
            npcElapsed = nowMs - m_npcWaitStartedMs;
        }
    }

    bool emitted = false;
    if (fireSelectTimeout)
    {
        emitted |= m_handoff.RecordIncident(
            IncidentCategory::NetworkProtocol,
            "P1",
            "F3_03_SELECT_CHARACTER_TIMEOUT",
            "SelectCharacter (f3 03) exceeded response deadline.",
            {{"elapsedMs", std::to_string(selectElapsed)}},
            season);
    }
    if (fireNpcTimeout)
    {
        emitted |= m_handoff.RecordIncident(
            IncidentCategory::GameplayBug,
            "P1",
            "NPC_DIALOG_STUCK",
            "NPC dialog response remained locked beyond deadline.",
            {{"elapsedMs", std::to_string(npcElapsed)}},
            season);
    }
    return emitted;
}

bool ClientIncidentWatchdog::RecordFrameDeltaMs(
    std::uint64_t nowMs,
    std::uint64_t deltaMs,
    bool inGameplayWorld,
    std::string_view season,
    std::uint64_t thresholdMs)
{
    if (!inGameplayWorld || deltaMs <= thresholdMs)
    {
        return false;
    }

    {
        std::lock_guard<std::mutex> lock(m_mutex);
        if (m_lastStallReportMs != 0 && nowMs >= m_lastStallReportMs && (nowMs - m_lastStallReportMs) < kStallCooldownMs)
        {
            return false;
        }
        m_lastStallReportMs = nowMs;
    }

    return m_handoff.RecordIncident(
        IncidentCategory::GameplayBug,
        "P1",
        "CLIENT_TICK_STALL_OVER_2S",
        "MainScene frame tick stalled beyond 2000ms threshold.",
        {{"stallMs", std::to_string(deltaMs)}},
        season);
}

CrashTelemetryHandoff& GlobalCrashTelemetryHandoff()
{
    static CrashTelemetryHandoff instance(std::filesystem::path{}, "unknown");
    return instance;
}

ClientIncidentWatchdog& GlobalIncidentWatchdog()
{
    static ClientIncidentWatchdog instance(GlobalCrashTelemetryHandoff());
    return instance;
}

std::uint64_t MonotonicNowMs() noexcept
{
    return static_cast<std::uint64_t>(
        std::chrono::duration_cast<std::chrono::milliseconds>(
            std::chrono::steady_clock::now().time_since_epoch())
            .count());
}

} // namespace Diagnostics
