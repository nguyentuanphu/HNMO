// <copyright file="LiveEventsPortalFetcher.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "stdafx.h"
#include "UI/QoL/LiveEventsPortalFetcher.h"

#include "Data/GameConfig/GameConfig.h"
#include "UI/QoL/LiveEvents3dState.h"
#include "json.hpp"

#include <curl/curl.h>

#include <cctype>
#include <cstdio>
#include <mutex>
#include <string>
#include <string_view>
#include <thread>
#include <utility>

namespace UI::QoL
{
namespace
{
struct BoundedBody
{
    std::string data;
    std::size_t maxBytes = kMaxLiveEventsRoomsBytes;
    bool overflow = false;
};

struct HeaderCapture
{
    std::string sessionCookie;
};

void WipeString(std::string& value) noexcept
{
    if (!value.empty())
    {
        volatile char* p = value.data();
        for (std::size_t i = 0; i < value.size(); ++i)
        {
            p[i] = '\0';
        }
        value.clear();
    }
}

std::string_view TrimAsciiWhitespace(std::string_view input) noexcept
{
    while (!input.empty() && std::isspace(static_cast<unsigned char>(input.front())))
    {
        input.remove_prefix(1);
    }
    while (!input.empty() && std::isspace(static_cast<unsigned char>(input.back())))
    {
        input.remove_suffix(1);
    }
    return input;
}

bool StartsWithCaseInsensitive(std::string_view text, std::string_view prefix) noexcept
{
    if (text.size() < prefix.size())
    {
        return false;
    }
    for (std::size_t i = 0; i < prefix.size(); ++i)
    {
        if (std::tolower(static_cast<unsigned char>(text[i])) != std::tolower(static_cast<unsigned char>(prefix[i])))
        {
            return false;
        }
    }
    return true;
}

size_t WriteBoundedCallback(char* ptr, size_t size, size_t nmemb, void* userdata)
{
    auto* body = static_cast<BoundedBody*>(userdata);
    const size_t bytes = size * nmemb;
    if (bytes > body->maxBytes - body->data.size())
    {
        body->overflow = true;
        return 0;
    }
    body->data.append(ptr, bytes);
    return bytes;
}

size_t HeaderCaptureCallback(char* ptr, size_t size, size_t nmemb, void* userdata)
{
    auto* capture = static_cast<HeaderCapture*>(userdata);
    const size_t bytes = size * nmemb;
    std::string extracted = ExtractSessionCookieFromHeader(std::string_view(ptr, bytes));
    if (!extracted.empty())
    {
        WipeString(capture->sessionCookie);
        capture->sessionCookie = std::move(extracted);
    }
    return bytes;
}

std::string BuildOriginHeader(const std::string& scheme, const std::string& host, int port)
{
    const bool isDefaultPort = (scheme == "https" && port == 443) || (scheme == "http" && port == 80);
    if (isDefaultPort)
    {
        return scheme + "://" + host;
    }
    return scheme + "://" + host + ":" + std::to_string(port);
}

std::string UrlEncodeComponent(std::string_view input)
{
    std::string out;
    out.reserve(input.size() * 3);
    for (const unsigned char ch : input)
    {
        if (std::isalnum(ch) || ch == '-' || ch == '_' || ch == '.' || ch == '~')
        {
            out.push_back(static_cast<char>(ch));
        }
        else
        {
            char hex[4]{};
            std::snprintf(hex, sizeof(hex), "%%%02X", ch);
            out.append(hex);
        }
    }
    return out;
}

LiveEventsRoomsFetchResponse FetchRoomsViaCurl(std::string_view realm)
{
    const auto& cfg = GameConfig::GetInstance();
    const std::string host = cfg.GetEffectiveWebHostUtf8();
    const std::string scheme = cfg.GetEffectiveWebSchemeUtf8();
    const int port = cfg.GetEffectiveWebPort();
    if (host.empty() || port <= 0)
    {
        return {};
    }

    std::string url = scheme + "://" + host + ":" + std::to_string(port) + "/portal/live-events/rooms";
    if (!realm.empty())
    {
        url.append("?realm=");
        url.append(UrlEncodeComponent(realm));
    }

    CURL* curl = curl_easy_init();
    if (curl == nullptr)
    {
        return {};
    }

    BoundedBody body;
    body.maxBytes = kMaxLiveEventsRoomsBytes;
    curl_easy_setopt(curl, CURLOPT_URL, url.c_str());
    curl_easy_setopt(curl, CURLOPT_WRITEFUNCTION, WriteBoundedCallback);
    curl_easy_setopt(curl, CURLOPT_WRITEDATA, &body);
    curl_easy_setopt(curl, CURLOPT_TIMEOUT, 3L);
    curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT, 2L);
    curl_easy_setopt(curl, CURLOPT_FOLLOWLOCATION, 0L);
    curl_easy_setopt(curl, CURLOPT_NOSIGNAL, 1L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYPEER, 1L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYHOST, 2L);

    const CURLcode rc = curl_easy_perform(curl);
    long httpCode = 0;
    curl_easy_getinfo(curl, CURLINFO_RESPONSE_CODE, &httpCode);
    curl_easy_cleanup(curl);

    if (rc != CURLE_OK || body.overflow)
    {
        return {};
    }
    return {static_cast<int>(httpCode), std::move(body.data)};
}

LiveEventsTicketRedeemResponse RedeemTicketViaCurl(
    std::string_view loginName,
    std::string_view ticket,
    std::string_view serverId,
    std::string_view season)
{
    const auto& cfg = GameConfig::GetInstance();
    const std::string host = cfg.GetEffectiveWebHostUtf8();
    const std::string scheme = cfg.GetEffectiveWebSchemeUtf8();
    const int port = cfg.GetEffectiveWebPort();
    if (host.empty() || port <= 0)
    {
        return {};
    }

    const std::string url = scheme + "://" + host + ":" + std::to_string(port) + "/portal/desktop-ticket/watch-redeem";
    const std::string originHeader = "Origin: " + BuildOriginHeader(scheme, host, port);

    nlohmann::json reqBody = {
        {"loginName", loginName},
        {"ticket", ticket},
        {"serverId", serverId},
        {"season", season},
    };
    std::string payload = reqBody.dump();

    CURL* curl = curl_easy_init();
    if (curl == nullptr)
    {
        WipeString(payload);
        return {};
    }

    struct curl_slist* headers = nullptr;
    headers = curl_slist_append(headers, "Content-Type: application/json");
    headers = curl_slist_append(headers, "X-HNMO-Session: 1");
    headers = curl_slist_append(headers, originHeader.c_str());

    BoundedBody body;
    body.maxBytes = kMaxLiveEventsTicketRedeemBytes;
    HeaderCapture headerCapture;

    curl_easy_setopt(curl, CURLOPT_URL, url.c_str());
    curl_easy_setopt(curl, CURLOPT_POST, 1L);
    curl_easy_setopt(curl, CURLOPT_POSTFIELDS, payload.data());
    curl_easy_setopt(curl, CURLOPT_POSTFIELDSIZE, static_cast<long>(payload.size()));
    curl_easy_setopt(curl, CURLOPT_HTTPHEADER, headers);
    curl_easy_setopt(curl, CURLOPT_WRITEFUNCTION, WriteBoundedCallback);
    curl_easy_setopt(curl, CURLOPT_WRITEDATA, &body);
    curl_easy_setopt(curl, CURLOPT_HEADERFUNCTION, HeaderCaptureCallback);
    curl_easy_setopt(curl, CURLOPT_HEADERDATA, &headerCapture);
    curl_easy_setopt(curl, CURLOPT_TIMEOUT, 3L);
    curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT, 2L);
    curl_easy_setopt(curl, CURLOPT_FOLLOWLOCATION, 0L);
    curl_easy_setopt(curl, CURLOPT_NOSIGNAL, 1L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYPEER, 1L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYHOST, 2L);

    const CURLcode rc = curl_easy_perform(curl);
    long httpCode = 0;
    curl_easy_getinfo(curl, CURLINFO_RESPONSE_CODE, &httpCode);
    curl_slist_free_all(headers);
    curl_easy_cleanup(curl);
    WipeString(payload);

    if (rc != CURLE_OK || body.overflow)
    {
        WipeString(headerCapture.sessionCookie);
        WipeString(body.data);
        return {};
    }

    return {static_cast<int>(httpCode), std::move(body.data), std::move(headerCapture.sessionCookie)};
}
} // namespace

std::string ExtractSessionCookieFromHeader(std::string_view headerLine, std::string_view cookieName)
{
    if (cookieName.empty())
    {
        return {};
    }

    const std::string_view trimmed = TrimAsciiWhitespace(headerLine);
    constexpr std::string_view kPrefix = "set-cookie:";
    if (!StartsWithCaseInsensitive(trimmed, kPrefix))
    {
        return {};
    }

    std::string_view rest = TrimAsciiWhitespace(trimmed.substr(kPrefix.size()));
    const std::size_t semiPos = rest.find(';');
    if (semiPos != std::string_view::npos)
    {
        rest = rest.substr(0, semiPos);
    }

    const std::size_t eqPos = rest.find('=');
    if (eqPos == std::string_view::npos)
    {
        return {};
    }

    const std::string_view name = TrimAsciiWhitespace(rest.substr(0, eqPos));
    if (name != cookieName)
    {
        return {};
    }

    std::string_view value = TrimAsciiWhitespace(rest.substr(eqPos + 1));
    if (value.size() >= 2 && value.front() == '"' && value.back() == '"')
    {
        value = value.substr(1, value.size() - 2);
    }
    return std::string(value);
}

struct LiveEventsPortalFetcher::PendingFetchSlot
{
    std::mutex mutex;
    bool hasResult = false;
    std::uint64_t generation = 0;
    LiveEventsRoomsFetchResponse response;
};

struct LiveEventsPortalFetcher::PendingRedeemSlot
{
    std::mutex mutex;
    bool hasResult = false;
    std::uint64_t generation = 0;
    LiveEventsTicketRedeemResponse response;
};

LiveEventsPortalFetcher::~LiveEventsPortalFetcher()
{
    CancelAndClear();
}

void LiveEventsPortalFetcher::RequestAsyncFetch(std::string_view realm)
{
    if (!m_pendingSlot)
    {
        m_pendingSlot = std::make_shared<PendingFetchSlot>();
    }

    const std::uint64_t gen = ++m_fetchGeneration;
    LiveEventsRoomsFetchFn fetcherCopy = m_fetcher;
    std::string realmCopy(realm);
    std::shared_ptr<PendingFetchSlot> slot = m_pendingSlot;

    std::thread([fetcherCopy = std::move(fetcherCopy), realmCopy = std::move(realmCopy), gen, slot]() mutable {
        LiveEventsRoomsFetchResponse resp;
        try
        {
            resp = fetcherCopy ? fetcherCopy(realmCopy) : FetchRoomsViaCurl(realmCopy);
        }
        catch (...)
        {
            resp = {};
        }
        std::lock_guard<std::mutex> lock(slot->mutex);
        if (!slot->hasResult || gen >= slot->generation)
        {
            slot->hasResult = true;
            slot->generation = gen;
            slot->response = std::move(resp);
        }
    }).detach();
}

void LiveEventsPortalFetcher::RedeemDesktopTicketAsync(
    std::string_view loginName,
    std::string_view ticket,
    std::string_view serverId,
    std::string_view season)
{
    if (!m_pendingRedeemSlot)
    {
        m_pendingRedeemSlot = std::make_shared<PendingRedeemSlot>();
    }

    const std::uint64_t gen = ++m_redeemGeneration;
    LiveEventsTicketRedeemFn fetcherCopy = m_redeemFetcher;
    std::string loginCopy(loginName);
    std::string ticketCopy(ticket);
    std::string serverIdCopy(serverId);
    std::string seasonCopy(season);
    std::shared_ptr<PendingRedeemSlot> slot = m_pendingRedeemSlot;

    std::thread([fetcherCopy = std::move(fetcherCopy),
                 loginCopy = std::move(loginCopy),
                 ticketCopy = std::move(ticketCopy),
                 serverIdCopy = std::move(serverIdCopy),
                 seasonCopy = std::move(seasonCopy),
                 gen,
                 slot]() mutable {
        LiveEventsTicketRedeemResponse resp;
        try
        {
            resp = fetcherCopy
                ? fetcherCopy(loginCopy, ticketCopy, serverIdCopy, seasonCopy)
                : RedeemTicketViaCurl(loginCopy, ticketCopy, serverIdCopy, seasonCopy);
        }
        catch (...)
        {
            resp = {};
        }
        WipeString(ticketCopy);

        std::lock_guard<std::mutex> lock(slot->mutex);
        if (!slot->hasResult || gen >= slot->generation)
        {
            WipeString(slot->response.sessionCookie);
            WipeString(slot->response.body);
            slot->hasResult = true;
            slot->generation = gen;
            slot->response = std::move(resp);
        }
        else
        {
            WipeString(resp.sessionCookie);
            WipeString(resp.body);
        }
    }).detach();
}

bool LiveEventsPortalFetcher::CheckTicketTimeout(std::chrono::steady_clock::time_point now)
{
    if (!m_waitingForTicket)
    {
        return false;
    }

    if (m_ticketRequestSentAt != std::chrono::steady_clock::time_point{}
        && now - m_ticketRequestSentAt >= kLiveEventsTicketTimeout)
    {
        m_waitingForTicket = false;
        m_ticketRequestSentAt = {};
        m_lastTicketError = "timeout";
        return true;
    }

    return false;
}

bool LiveEventsPortalFetcher::HandleHttpUnauthorized(bool allowRetry)
{
    WipeString(m_sessionCookie);
    if (allowRetry && !m_retriedAfter401)
    {
        m_retriedAfter401 = true;
        m_lastTicketError.clear();
        BeginTicketRequest();
        if (m_ticketRequestSender)
        {
            m_ticketRequestSender();
        }
        return true;
    }

    m_lastTicketError = "unauthorized";
    return false;
}

bool LiveEventsPortalFetcher::HandleTicketPacket(const std::uint8_t* data, std::size_t size)
{
    if (CheckTicketTimeout())
    {
        return false;
    }

    if (!m_waitingForTicket)
    {
        return false;
    }

    if (data == nullptr || size < 5 || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x8C)
    {
        return false;
    }

    const std::size_t packetLen = (static_cast<std::size_t>(data[1]) << 8) | static_cast<std::size_t>(data[2]);
    if (packetLen < 5 || packetLen > size)
    {
        return false;
    }

    m_waitingForTicket = false;
    m_ticketRequestSentAt = {};

    std::size_t jsonLen = packetLen - 5;
    while (jsonLen > 0 && data[5 + jsonLen - 1] == 0)
    {
        --jsonLen;
    }
    if (jsonLen == 0)
    {
        return false;
    }

    const std::string_view jsonText(reinterpret_cast<const char*>(data + 5), jsonLen);
    const nlohmann::json doc = nlohmann::json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (!doc.is_object() || !doc.contains("ok") || !doc["ok"].is_boolean())
    {
        return false;
    }

    if (!doc["ok"].get<bool>())
    {
        WipeString(m_sessionCookie);
        if (doc.contains("error") && doc["error"].is_string())
        {
            m_lastTicketError = doc["error"].get<std::string>();
        }
        else
        {
            m_lastTicketError = "disabled";
        }
        return true;
    }

    std::string loginName;
    std::string ticket;
    std::string serverId;
    std::string season;
    if (doc.contains("loginName") && doc["loginName"].is_string())
    {
        loginName = doc["loginName"].get<std::string>();
    }
    if (doc.contains("ticket") && doc["ticket"].is_string())
    {
        ticket = doc["ticket"].get<std::string>();
    }
    if (doc.contains("serverId") && doc["serverId"].is_string())
    {
        serverId = doc["serverId"].get<std::string>();
    }
    if (doc.contains("season") && doc["season"].is_string())
    {
        season = doc["season"].get<std::string>();
    }

    if (loginName.empty() || ticket.empty())
    {
        WipeString(ticket);
        WipeString(m_sessionCookie);
        m_lastTicketError = "invalid_payload";
        return false;
    }

    m_lastTicketError.clear();
    RedeemDesktopTicketAsync(loginName, ticket, serverId, season);
    WipeString(ticket);
    return true;
}

bool LiveEventsPortalFetcher::ApplyPendingRedeemResult()
{
    if (!m_pendingRedeemSlot)
    {
        return false;
    }

    std::uint64_t gen = 0;
    LiveEventsTicketRedeemResponse resp;
    {
        std::lock_guard<std::mutex> lock(m_pendingRedeemSlot->mutex);
        if (!m_pendingRedeemSlot->hasResult)
        {
            return false;
        }
        m_pendingRedeemSlot->hasResult = false;
        gen = m_pendingRedeemSlot->generation;
        resp = std::move(m_pendingRedeemSlot->response);
    }

    // Discard stale responses from before CancelAndClear() or a newer redeem request.
    if (gen != m_redeemGeneration.load())
    {
        WipeString(resp.sessionCookie);
        WipeString(resp.body);
        return false;
    }

    if (resp.httpStatus == 200 && !resp.sessionCookie.empty())
    {
        WipeString(m_sessionCookie);
        m_sessionCookie = std::move(resp.sessionCookie);
        m_lastTicketError.clear();
        m_retriedAfter401 = false;
    }
    else
    {
        WipeString(m_sessionCookie);
        if (resp.httpStatus == 401 || resp.httpStatus == 403)
        {
            m_lastTicketError = "unauthorized";
        }
        else if (resp.httpStatus == 429 || resp.httpStatus == 503)
        {
            const nlohmann::json doc = nlohmann::json::parse(resp.body.begin(), resp.body.end(), nullptr, false);
            if (doc.is_object() && doc.contains("error") && doc["error"].is_string()
                && doc["error"].get<std::string>() == "spectate_pool_full")
            {
                m_lastTicketError = "spectate_pool_full";
            }
            else
            {
                m_lastTicketError = "invalid_payload";
            }
        }
        else
        {
            m_lastTicketError = "invalid_payload";
        }
    }

    WipeString(resp.sessionCookie);
    WipeString(resp.body);
    return true;
}

bool LiveEventsPortalFetcher::ApplyPendingResult()
{
    const bool timedOut = CheckTicketTimeout();
    const bool redeemed = ApplyPendingRedeemResult();

    if (!m_pendingSlot)
    {
        return redeemed || timedOut;
    }

    std::uint64_t gen = 0;
    LiveEventsRoomsFetchResponse resp;
    {
        std::lock_guard<std::mutex> lock(m_pendingSlot->mutex);
        if (!m_pendingSlot->hasResult)
        {
            return redeemed || timedOut;
        }
        m_pendingSlot->hasResult = false;
        gen = m_pendingSlot->generation;
        resp = std::move(m_pendingSlot->response);
    }

    // Discard stale responses from before CancelAndClear() or a newer request.
    if (gen != m_fetchGeneration.load())
    {
        return redeemed || timedOut;
    }

    if (resp.httpStatus == 200 && !resp.body.empty() && resp.body.size() <= kMaxLiveEventsRoomsBytes)
    {
        bool enabled = false;
        if (!GlobalLiveEvents3dState().ParseRoomsJson(resp.body, enabled))
        {
            GlobalLiveEvents3dState().ClearRooms();
        }
        return true;
    }

    GlobalLiveEvents3dState().ClearRooms();
    if (resp.httpStatus == 401)
    {
        HandleHttpUnauthorized();
    }
    return true;
}

void LiveEventsPortalFetcher::CancelAndClear()
{
    ++m_fetchGeneration;
    ++m_redeemGeneration;
    m_waitingForTicket = false;
    m_ticketRequestSentAt = {};
    m_retriedAfter401 = false;
    WipeString(m_sessionCookie);
    m_lastTicketError.clear();
    if (m_pendingSlot)
    {
        std::lock_guard<std::mutex> lock(m_pendingSlot->mutex);
        m_pendingSlot->hasResult = false;
        m_pendingSlot->generation = 0;
        m_pendingSlot->response = {};
    }
    if (m_pendingRedeemSlot)
    {
        std::lock_guard<std::mutex> lock(m_pendingRedeemSlot->mutex);
        m_pendingRedeemSlot->hasResult = false;
        m_pendingRedeemSlot->generation = 0;
        WipeString(m_pendingRedeemSlot->response.sessionCookie);
        WipeString(m_pendingRedeemSlot->response.body);
        m_pendingRedeemSlot->response = {};
    }
}

LiveEventsPortalFetcher& GlobalLiveEventsPortalFetcher()
{
    static LiveEventsPortalFetcher instance;
    return instance;
}
} // namespace UI::QoL
