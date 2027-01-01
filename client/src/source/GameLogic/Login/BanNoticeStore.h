#pragma once

#include "json.hpp"

#include <algorithm>
#include <cctype>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <optional>
#include <string>
#include <string_view>

namespace GameLogic::Login
{
    inline std::string TrimBanNoticeText(std::string_view text)
    {
        size_t start = 0;
        while (start < text.size() && std::isspace(static_cast<unsigned char>(text[start])))
            ++start;
        size_t end = text.size();
        while (end > start && std::isspace(static_cast<unsigned char>(text[end - 1])))
            --end;
        return std::string(text.substr(start, end - start));
    }

    inline std::string FormatBanNoticeJson(std::string_view jsonText, bool isVi)
    {
        const nlohmann::json parsed = nlohmann::json::parse(jsonText, nullptr, false);
        if (parsed.is_discarded() || !parsed.is_object())
            return {};

        auto readOptStr = [&](const char* key) -> std::string
        {
            if (!parsed.contains(key) || !parsed[key].is_string())
                return {};
            return parsed[key].get<std::string>();
        };

        const std::string direct = TrimBanNoticeText(isVi ? readOptStr("messageVi") : readOptStr("messageEn"));
        if (!direct.empty())
            return direct;

        std::string reason = isVi ? readOptStr("reasonVi") : readOptStr("reasonEn");
        if (reason.empty())
            reason = readOptStr("reasonEn");
        if (reason.empty())
            reason = readOptStr("reasonVi");

        std::string until = isVi ? readOptStr("sydneyVi") : readOptStr("sydneyEn");
        if (until.empty())
        {
            const bool permanent = parsed.value("permanent", false);
            if (permanent)
                until = isVi ? "Vĩnh viễn" : "Permanent";
            else
                until = readOptStr("expiresAtUtc");
        }

        if (reason.empty() && until.empty())
            return {};

        return isVi
            ? ("Tài khoản bị hạn chế (" + until + "). Lý do: " + reason)
            : ("Access blocked (" + until + "). Reason: " + reason);
    }

    class BanNoticeStore
    {
    public:
        static BanNoticeStore& Instance()
        {
            static BanNoticeStore instance;
            return instance;
        }

        void Clear() { m_latestUtf8.reset(); }

        bool SetFromPacket(const std::uint8_t* data, std::size_t size, bool isVi)
        {
            if (data == nullptr || size <= 5 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x29)
                return false;

            const char* start = reinterpret_cast<const char*>(data + 5);
            const std::size_t maxLen = size - 5;
            const void* nul = std::memchr(start, '\0', maxLen);
            const std::size_t len = nul != nullptr
                ? static_cast<std::size_t>(static_cast<const char*>(nul) - start)
                : maxLen;
            if (len == 0)
                return false;

            std::string formatted = FormatBanNoticeJson(std::string_view(start, len), isVi);
            if (formatted.empty())
                return false;

            m_latestUtf8 = std::move(formatted);
            return true;
        }

        std::optional<std::string> ConsumeLatestUtf8()
        {
            auto out = std::move(m_latestUtf8);
            m_latestUtf8.reset();
            return out;
        }

    private:
        std::optional<std::string> m_latestUtf8;
    };
} // namespace GameLogic::Login
