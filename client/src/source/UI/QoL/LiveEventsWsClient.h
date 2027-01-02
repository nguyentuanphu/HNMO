// <copyright file="LiveEventsWsClient.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <atomic>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <deque>
#include <mutex>
#include <string>
#include <string_view>
#include <thread>
#include <vector>

namespace UI::QoL
{

inline constexpr std::size_t kMaxLiveEventsWsTextBytes = 65536;    // 64 KiB
inline constexpr std::size_t kMaxLiveEventsWsBinaryBytes = 262144; // 256 KiB
inline constexpr std::size_t kMaxLiveEventsWsQueueFrames = 512;
inline constexpr std::chrono::seconds kLiveEventsWsPingInterval{20};

struct LiveEventsWsFrame
{
    std::uint64_t generation = 0;
    bool isBinary = false;
    bool isDisconnect = false;
    std::string payload;
};

/// Non-blocking libcurl WebSocket client for read-only Live Events watch mode.
/// All outbound text is strictly gated by `LiveEvents3dState::IsAllowedOutboundText`.
/// Frames are queued from the worker thread and drained strictly on the main thread.
class LiveEventsWsClient
{
public:
    LiveEventsWsClient() = default;
    ~LiveEventsWsClient();

    LiveEventsWsClient(const LiveEventsWsClient&) = delete;
    LiveEventsWsClient& operator=(const LiveEventsWsClient&) = delete;
    LiveEventsWsClient(LiveEventsWsClient&&) = delete;
    LiveEventsWsClient& operator=(LiveEventsWsClient&&) = delete;

    /// Stops any active session, increments generation, and starts a new worker thread.
    void Start(std::string wsUrl, std::string sessionCookie, std::string originHeader);

    /// Sets the stop flag, increments generation, joins the worker thread, and wipes queued buffers.
    void Stop();

    [[nodiscard]] bool IsRunning() const;

    /// Main-thread drain: pops up to `maxFrames` frames matching the current generation into `out`.
    /// Stale-generation frames are discarded.
    std::size_t DrainFrames(std::vector<LiveEventsWsFrame>& out, std::size_t maxFrames = 64);

    /// Sends text over a libcurl WebSocket easy handle ONLY if
    /// `LiveEvents3dState::IsAllowedOutboundText(text)` returns true (exact `{"type":"ping"}`).
    static bool SendAllowedText(void* curlEasy, std::string_view text);

private:
    void RunWorker(std::uint64_t gen, std::string wsUrl, std::string sessionCookie, std::string originHeader);
    bool PushFrame(std::uint64_t gen, bool isBinary, bool isDisconnect, std::string payload);

    std::atomic<std::uint64_t> m_generation{0};
    std::atomic<bool> m_stopRequested{false};
    std::atomic<bool> m_running{false};
    std::thread m_worker;
    std::mutex m_mutex;
    std::deque<LiveEventsWsFrame> m_queue;
};

} // namespace UI::QoL
