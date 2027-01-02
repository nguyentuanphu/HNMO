// <copyright file="LiveEventsWsClient.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "stdafx.h"
#include "UI/QoL/LiveEventsWsClient.h"

#include "UI/QoL/LiveEvents3dState.h"

#include <curl/curl.h>

#include <chrono>
#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>
#include <thread>
#include <utility>

namespace UI::QoL
{
namespace
{

constexpr std::string_view kPingPayload = R"({"type":"ping"})";
constexpr std::size_t kRecvScratchBytes = 16384;
constexpr auto kIdlePollSleep = std::chrono::milliseconds{10};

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

    void WipeFrameQueue(std::deque<LiveEventsWsFrame>& queue) noexcept
{
    for (auto& frame : queue)
    {
        WipeString(frame.payload);
    }
    queue.clear();
}

    bool TrySendAllowedTextWithRetry(CURL* curl, std::string_view text, bool& outRetryable)
    {
        outRetryable = false;
        if (curl == nullptr || !LiveEvents3dState::IsAllowedOutboundText(text))
        {
            return false;
        }

#if defined(CURLWS_TEXT)
        std::size_t sent = 0;
        const CURLcode rc = curl_ws_send(curl, text.data(), text.size(), &sent, 0, CURLWS_TEXT);
        if (rc == CURLE_AGAIN)
        {
            outRetryable = true;
            return false;
        }
        return rc == CURLE_OK && sent == text.size();
#else
        return false;
#endif
    }

    struct StringWipeGuard
    {
        std::string& buf;
        ~StringWipeGuard() { WipeString(buf); }
    };

} // namespace

LiveEventsWsClient::~LiveEventsWsClient()
{
    Stop();
}

void LiveEventsWsClient::Start(std::string wsUrl, std::string sessionCookie, std::string originHeader)
{
    Stop();

    const std::uint64_t gen = m_generation.fetch_add(1) + 1;
    m_stopRequested.store(false);
    m_running.store(true);

    m_worker = std::thread(
        [this,
         gen,
         wsUrl = std::move(wsUrl),
         sessionCookie = std::move(sessionCookie),
         originHeader = std::move(originHeader)]() mutable {
            RunWorker(gen, std::move(wsUrl), std::move(sessionCookie), std::move(originHeader));
        });
}

void LiveEventsWsClient::Stop()
{
    m_stopRequested.store(true);
    m_generation.fetch_add(1);

    if (m_worker.joinable())
    {
        m_worker.join();
    }

    m_running.store(false);

    std::lock_guard<std::mutex> lock(m_mutex);
    WipeFrameQueue(m_queue);
}

bool LiveEventsWsClient::IsRunning() const
{
    return m_running.load();
}

std::size_t LiveEventsWsClient::DrainFrames(std::vector<LiveEventsWsFrame>& out, std::size_t maxFrames)
{
    if (maxFrames == 0)
    {
        return 0;
    }

    const std::uint64_t currentGen = m_generation.load();
    std::size_t drained = 0;

    std::lock_guard<std::mutex> lock(m_mutex);
    while (!m_queue.empty() && drained < maxFrames)
    {
        LiveEventsWsFrame frame = std::move(m_queue.front());
        m_queue.pop_front();

        if (frame.generation != currentGen)
        {
            WipeString(frame.payload);
            continue;
        }

        out.push_back(std::move(frame));
        ++drained;
    }

    return drained;
}

bool LiveEventsWsClient::SendAllowedText(void* curlEasy, std::string_view text)
{
    if (curlEasy == nullptr || !LiveEvents3dState::IsAllowedOutboundText(text))
    {
        return false;
    }

#if defined(CURLWS_TEXT)
    std::size_t sent = 0;
    const CURLcode rc = curl_ws_send(
        static_cast<CURL*>(curlEasy),
        text.data(),
        text.size(),
        &sent,
        0,
        CURLWS_TEXT);
    return rc == CURLE_OK && sent == text.size();
#else
    return false;
#endif
}

bool LiveEventsWsClient::PushFrame(std::uint64_t gen, bool isBinary, bool isDisconnect, std::string payload)
{
    std::lock_guard<std::mutex> lock(m_mutex);
    if (gen != m_generation.load())
    {
        WipeString(payload);
        return false;
    }

    if (m_queue.size() >= kMaxLiveEventsWsQueueFrames)
    {
        WipeFrameQueue(m_queue);
        m_queue.push_back(LiveEventsWsFrame{gen, false, true, "too_slow"});
        WipeString(payload);
        return false;
    }

    m_queue.push_back(LiveEventsWsFrame{gen, isBinary, isDisconnect, std::move(payload)});
    return true;
}

void LiveEventsWsClient::RunWorker(std::uint64_t gen, std::string wsUrl, std::string sessionCookie, std::string originHeader)
{
    struct SecretGuard
    {
        std::string& cookie;
        std::string cookieHeader;
        std::atomic<bool>& running;
        ~SecretGuard() noexcept
        {
            WipeString(cookieHeader);
            WipeString(cookie);
            running.store(false);
        }
    } guard{sessionCookie, {}, m_running};

#if !defined(CURLWS_TEXT)
    (void)wsUrl;
    (void)originHeader;
    if (!m_stopRequested.load() && gen == m_generation.load())
    {
        PushFrame(gen, false, true, "ws_unsupported");
    }
    return;
#else
    if (wsUrl.empty())
    {
        if (!m_stopRequested.load() && gen == m_generation.load())
        {
            PushFrame(gen, false, true, "invalid_url");
        }
        return;
    }

    CURL* curl = curl_easy_init();
    if (curl == nullptr)
    {
        if (!m_stopRequested.load() && gen == m_generation.load())
        {
            PushFrame(gen, false, true, "curl_init_failed");
        }
        return;
    }

    struct curl_slist* headers = nullptr;
    std::string originLine;
    if (!originHeader.empty())
    {
        originLine = "Origin: " + originHeader;
        headers = curl_slist_append(headers, originLine.c_str());
    }

    if (!sessionCookie.empty())
    {
        guard.cookieHeader = "Cookie: hnmo.website.session=" + sessionCookie;
        headers = curl_slist_append(headers, guard.cookieHeader.c_str());
    }

    curl_easy_setopt(curl, CURLOPT_URL, wsUrl.c_str());
    if (headers != nullptr)
    {
        curl_easy_setopt(curl, CURLOPT_HTTPHEADER, headers);
    }
    curl_easy_setopt(curl, CURLOPT_CONNECT_ONLY, 2L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYPEER, 1L);
    curl_easy_setopt(curl, CURLOPT_SSL_VERIFYHOST, 2L);
    curl_easy_setopt(curl, CURLOPT_FOLLOWLOCATION, 0L);
    curl_easy_setopt(curl, CURLOPT_NOSIGNAL, 1L);
    curl_easy_setopt(curl, CURLOPT_CONNECTTIMEOUT, 5L);

    const CURLcode connectRc = curl_easy_perform(curl);

    if (headers != nullptr)
    {
        curl_slist_free_all(headers);
        headers = nullptr;
    }
    WipeString(guard.cookieHeader);
    WipeString(sessionCookie);

    if (m_stopRequested.load() || gen != m_generation.load())
    {
        curl_easy_cleanup(curl);
        return;
    }

    if (connectRc != CURLE_OK)
    {
        PushFrame(gen, false, true, "connect_failed");
        curl_easy_cleanup(curl);
        return;
    }

    auto nextPingAt = std::chrono::steady_clock::now() + kLiveEventsWsPingInterval;
    char recvBuf[kRecvScratchBytes]{};
    bool assembling = false;
    bool assemblingBinary = false;
    std::string assembleBuf;
    StringWipeGuard assembleWipe{assembleBuf};

    while (!m_stopRequested.load() && gen == m_generation.load())
    {
        const auto now = std::chrono::steady_clock::now();
        if (now >= nextPingAt)
        {
            bool retryable = false;
            if (!TrySendAllowedTextWithRetry(curl, kPingPayload, retryable))
            {
                if (retryable)
                {
                    std::this_thread::sleep_for(kIdlePollSleep);
                    continue;
                }
                if (!m_stopRequested.load() && gen == m_generation.load())
                {
                    PushFrame(gen, false, true, "send_failed");
                }
                break;
            }
            nextPingAt = now + kLiveEventsWsPingInterval;
        }

        std::size_t nread = 0;
        const struct curl_ws_frame* meta = nullptr;
        const CURLcode recvRc = curl_ws_recv(curl, recvBuf, sizeof(recvBuf), &nread, &meta);

        if (recvRc == CURLE_AGAIN)
        {
            std::this_thread::sleep_for(kIdlePollSleep);
            continue;
        }

        if (recvRc != CURLE_OK)
        {
            if (!m_stopRequested.load() && gen == m_generation.load())
            {
                PushFrame(gen, false, true, "disconnected");
            }
            break;
        }

        if (meta == nullptr)
        {
            continue;
        }

        if ((meta->flags & CURLWS_CLOSE) != 0)
        {
            if (!m_stopRequested.load() && gen == m_generation.load())
            {
                PushFrame(gen, false, true, "closed");
            }
            break;
        }

        if ((meta->flags & (CURLWS_PING | CURLWS_PONG)) != 0)
        {
            continue;
        }

        if (!assembling)
        {
            if ((meta->flags & CURLWS_BINARY) != 0)
            {
                assemblingBinary = true;
            }
            else if ((meta->flags & CURLWS_TEXT) != 0)
            {
                assemblingBinary = false;
            }
            else
            {
                continue;
            }
            assembling = true;
            assembleBuf.clear();
        }

        const std::size_t maxBytes = assemblingBinary ? kMaxLiveEventsWsBinaryBytes : kMaxLiveEventsWsTextBytes;
        if (nread > maxBytes - assembleBuf.size())
        {
            if (!m_stopRequested.load() && gen == m_generation.load())
            {
                PushFrame(gen, false, true, "frame_too_large");
            }
            break;
        }

        if (nread > 0)
        {
            assembleBuf.append(recvBuf, nread);
        }

        const bool isComplete = ((meta->flags & CURLWS_CONT) == 0) && (meta->bytesleft == 0);
        if (isComplete)
        {
            const bool queued = PushFrame(gen, assemblingBinary, false, std::move(assembleBuf));
            assembleBuf.clear();
            assembling = false;
            assemblingBinary = false;

            if (!queued)
            {
                break;
            }
        }
    }

    curl_easy_cleanup(curl);
#endif
}

} // namespace UI::QoL
