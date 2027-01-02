// <copyright file="LiveEventsPortalFetcher.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <atomic>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <memory>
#include <string>
#include <string_view>

namespace UI::QoL
{
inline constexpr std::size_t kMaxLiveEventsRoomsBytes = 65536; // 64 KB hard cap for /portal/live-events/rooms

struct LiveEventsRoomsFetchResponse
{
    int httpStatus = 0;
    std::string body;
};

/// Non-blocking fetcher for GET /portal/live-events/rooms?realm=<realm>.
/// Responses from stale generations (after realm switch, logout, or newer request) are discarded.
class LiveEventsPortalFetcher
{
public:
    using LiveEventsRoomsFetchFn = std::function<LiveEventsRoomsFetchResponse(std::string_view realm)>;

    /// Starts an asynchronous background fetch (detached thread) using the injected fetcher or libcurl.
    void RequestAsyncFetch(std::string_view realm);

    /// Called on the main thread. Applies a completed matching-generation response to GlobalLiveEvents3dState().
    /// Returns true when a matching-generation result was consumed.
    bool ApplyPendingResult();

    /// Bumps the generation counter and clears any pending result slot (safe on logout/realm reset).
    void CancelAndClear();

    /// Test hook matching CustomVisualsClient::SetSliceFetcher so unit tests never touch the network.
    void SetFetcher(LiveEventsRoomsFetchFn fetcher) { m_fetcher = std::move(fetcher); }

    [[nodiscard]] std::uint64_t FetchGeneration() const noexcept { return m_fetchGeneration.load(); }

private:
    struct PendingFetchSlot;

    LiveEventsRoomsFetchFn m_fetcher;
    std::atomic<std::uint64_t> m_fetchGeneration{0};
    std::shared_ptr<PendingFetchSlot> m_pendingSlot;
};

[[nodiscard]] LiveEventsPortalFetcher& GlobalLiveEventsPortalFetcher();
} // namespace UI::QoL
