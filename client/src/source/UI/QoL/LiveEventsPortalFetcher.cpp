// <copyright file="LiveEventsPortalFetcher.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "stdafx.h"
#include "UI/QoL/LiveEventsPortalFetcher.h"

#include "Data/GameConfig/GameConfig.h"
#include "UI/QoL/LiveEvents3dState.h"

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
    bool overflow = false;
};

size_t WriteBoundedCallback(char* ptr, size_t size, size_t nmemb, void* userdata)
{
    auto* body = static_cast<BoundedBody*>(userdata);
    const size_t bytes = size * nmemb;
    if (bytes > kMaxLiveEventsRoomsBytes - body->data.size())
    {
        body->overflow = true;
        return 0;
    }
    body->data.append(ptr, bytes);
    return bytes;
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
} // namespace

struct LiveEventsPortalFetcher::PendingFetchSlot
{
    std::mutex mutex;
    bool hasResult = false;
    std::uint64_t generation = 0;
    LiveEventsRoomsFetchResponse response;
};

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

bool LiveEventsPortalFetcher::ApplyPendingResult()
{
    if (!m_pendingSlot)
    {
        return false;
    }

    std::uint64_t gen = 0;
    LiveEventsRoomsFetchResponse resp;
    {
        std::lock_guard<std::mutex> lock(m_pendingSlot->mutex);
        if (!m_pendingSlot->hasResult)
        {
            return false;
        }
        m_pendingSlot->hasResult = false;
        gen = m_pendingSlot->generation;
        resp = std::move(m_pendingSlot->response);
    }

    // Discard stale responses from before CancelAndClear() or a newer request.
    if (gen != m_fetchGeneration.load())
    {
        return false;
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
    return true;
}

void LiveEventsPortalFetcher::CancelAndClear()
{
    ++m_fetchGeneration;
    if (m_pendingSlot)
    {
        std::lock_guard<std::mutex> lock(m_pendingSlot->mutex);
        m_pendingSlot->hasResult = false;
        m_pendingSlot->generation = 0;
        m_pendingSlot->response = {};
    }
}

LiveEventsPortalFetcher& GlobalLiveEventsPortalFetcher()
{
    static LiveEventsPortalFetcher instance;
    return instance;
}
} // namespace UI::QoL
