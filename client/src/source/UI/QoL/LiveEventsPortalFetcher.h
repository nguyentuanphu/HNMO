// <copyright file="LiveEventsPortalFetcher.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <array>
#include <atomic>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <memory>
#include <string>
#include <string_view>

namespace UI::QoL
{
inline constexpr std::size_t kMaxLiveEventsRoomsBytes = 65536;        // 64 KB hard cap for /portal/live-events/rooms
inline constexpr std::size_t kMaxLiveEventsTicketRedeemBytes = 16384; // 16 KB hard cap for /portal/desktop-ticket/redeem
inline constexpr std::chrono::seconds kLiveEventsTicketTimeout{10};

struct LiveEventsRoomsFetchResponse
{
    int httpStatus = 0;
    std::string body;
};

struct LiveEventsTicketRedeemResponse
{
    int httpStatus = 0;
    std::string body;
    std::string sessionCookie;
};

/// Extracts the value of `cookieName` from a single HTTP response header line (case-insensitive `Set-Cookie:`).
/// Returns an empty string when the line does not contain a matching cookie.
[[nodiscard]] std::string ExtractSessionCookieFromHeader(
    std::string_view headerLine,
    std::string_view cookieName = "hnmo.website.session");

/// Non-blocking fetcher for GET /portal/live-events/rooms?realm=<realm> and desktop ticket redeem
/// (C2 F5 8C -> POST /portal/desktop-ticket/redeem).
/// Responses from stale generations (after realm switch, logout, or newer request) are discarded.
/// Session cookies and tickets are kept strictly in memory and never logged or written to disk.
class LiveEventsPortalFetcher
{
public:
    using LiveEventsRoomsFetchFn = std::function<LiveEventsRoomsFetchResponse(std::string_view realm)>;
    using LiveEventsTicketRequestFn = std::function<void()>;
    using LiveEventsTicketRedeemFn = std::function<LiveEventsTicketRedeemResponse(
        std::string_view loginName,
        std::string_view ticket,
        std::string_view serverId,
        std::string_view season)>;

    LiveEventsPortalFetcher() = default;
    ~LiveEventsPortalFetcher();

    /// Builds the client-to-server `C1 04 F5 8B` live-event watch ticket request packet.
    [[nodiscard]] static constexpr std::array<std::uint8_t, 4> BuildTicketRequestPacket() noexcept
    {
        return {0xC1, 0x04, 0xF5, 0x8B};
    }

    /// Marks that a live-event watch ticket reply (`C2 F5 8C`) was requested by the user.
    void BeginTicketRequest(std::chrono::steady_clock::time_point now = std::chrono::steady_clock::now()) noexcept
    {
        m_waitingForTicket = true;
        m_ticketRequestSentAt = now;
    }

    /// Clears the pending watch ticket request flag so unsolicited `F5 8C` packets are ignored.
    void ClearTicketRequest() noexcept
    {
        m_waitingForTicket = false;
        m_ticketRequestSentAt = {};
    }

    /// Checks whether a pending ticket request has exceeded the timeout window (default 10s).
    /// When timed out, clears `m_waitingForTicket`, sets `m_lastTicketError = "timeout"`, and returns true.
    bool CheckTicketTimeout(std::chrono::steady_clock::time_point now = std::chrono::steady_clock::now());

    /// Handles an HTTP 401 from a live-event request by wiping the in-memory session cookie.
    /// Triggers one fresh ticket request (`BeginTicketRequest()` and the registered ticket-request sender)
    /// and returns true when retry is allowed.
    bool HandleHttpUnauthorized(bool allowRetry = true);

    /// True while awaiting a single `C2 F5 8C` reply after `BeginTicketRequest()` and before timeout.
    [[nodiscard]] bool IsWaitingForTicket() const noexcept
    {
        return m_waitingForTicket
            && (m_ticketRequestSentAt == std::chrono::steady_clock::time_point{}
                || std::chrono::steady_clock::now() - m_ticketRequestSentAt < kLiveEventsTicketTimeout);
    }

    /// Starts an asynchronous background fetch (detached thread) using the injected fetcher or libcurl.
    void RequestAsyncFetch(std::string_view realm);

    /// Starts an asynchronous POST /portal/desktop-ticket/redeem using the injected redeem fetcher or libcurl.
    void RedeemDesktopTicketAsync(
        std::string_view loginName,
        std::string_view ticket,
        std::string_view serverId,
        std::string_view season);

    /// Parses a server-to-client `C2 <lenHi> <lenLo> F5 8C <utf8 json>` ticket reply.
    /// On `ok == true` with non-empty `loginName` and `ticket`, triggers `RedeemDesktopTicketAsync`.
    /// On `ok == false`, wipes any in-memory session cookie and records the refusal error code.
    bool HandleTicketPacket(const std::uint8_t* data, std::size_t size);

    /// Called on the main thread. Applies a completed matching-generation rooms response to GlobalLiveEvents3dState(),
    /// and also applies any pending desktop ticket redeem result.
    /// Returns true when a matching-generation result was consumed.
    bool ApplyPendingResult();

    /// Called on the main thread. Applies a completed matching-generation desktop ticket redeem response.
    /// Returns true when a matching-generation redeem result was consumed.
    bool ApplyPendingRedeemResult();

    /// Bumps generation counters, wipes any in-memory session cookie, and clears pending result slots (safe on logout/realm reset).
    void CancelAndClear();

    /// Test hook matching CustomVisualsClient::SetSliceFetcher so unit tests never touch the network.
    void SetFetcher(LiveEventsRoomsFetchFn fetcher) { m_fetcher = std::move(fetcher); }

    /// Test hook for POST /portal/desktop-ticket/redeem so unit tests never touch the network.
    void SetRedeemFetcher(LiveEventsTicketRedeemFn fetcher) { m_redeemFetcher = std::move(fetcher); }

    /// Registers the callback used to send `C1 04 F5 8B` when a 401 triggers a fresh ticket retry.
    void SetTicketRequestSender(LiveEventsTicketRequestFn sender) { m_ticketRequestSender = std::move(sender); }

    /// In-memory session cookie (never logged or written to disk).
    [[nodiscard]] std::string_view SessionCookie() const noexcept { return m_sessionCookie; }
    [[nodiscard]] bool HasSessionCookie() const noexcept { return !m_sessionCookie.empty(); }
    [[nodiscard]] std::string_view LastTicketError() const noexcept { return m_lastTicketError; }

    [[nodiscard]] std::uint64_t FetchGeneration() const noexcept { return m_fetchGeneration.load(); }

private:
    struct PendingFetchSlot;
    struct PendingRedeemSlot;

    LiveEventsRoomsFetchFn m_fetcher;
    LiveEventsTicketRedeemFn m_redeemFetcher;
    LiveEventsTicketRequestFn m_ticketRequestSender;
    std::atomic<std::uint64_t> m_fetchGeneration{0};
    std::atomic<std::uint64_t> m_redeemGeneration{0};
    std::shared_ptr<PendingFetchSlot> m_pendingSlot;
    std::shared_ptr<PendingRedeemSlot> m_pendingRedeemSlot;
    std::string m_sessionCookie;
    std::string m_lastTicketError;
    std::chrono::steady_clock::time_point m_ticketRequestSentAt{};
    bool m_waitingForTicket = false;
    bool m_retriedAfter401 = false;
};

[[nodiscard]] LiveEventsPortalFetcher& GlobalLiveEventsPortalFetcher();
} // namespace UI::QoL
