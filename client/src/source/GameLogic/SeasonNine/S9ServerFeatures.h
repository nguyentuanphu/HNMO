// <copyright file="S9ServerFeatures.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

// The packets of HNMO's own Season 9 server features (all F5 sub codes) and the state the desktop windows keep
// from them. Nothing here touches the game, so the unit tests build it alone (tests/gamelogic).
//
//  Gremory Case:  C1 F5 61 (ask for the list) -> C2 F5 62 (JSON list)
//                 C1 F5 63 (claim: 16 id bytes at 4, uint32 LE auth code at 20; 24 bytes) -> C2 F5 64 (result)
//                 C2 F5 66 (a reward landed or was removed: reload the list)
//  Matching:      C1 F5 67 (JSON command, at most 250 bytes) -> C2 F5 68 (state); C2 F5 69 (notice)
//  Store search:  C1 F5 6A (query, 2-40 characters) -> C2 F5 6B (results)
//
// The server also sends the skill cooldown snapshot as C2 F5 62 ({"c":[...]}), so an F5 62 is a Gremory Case
// list only when its JSON is not that snapshot (ClassifyF5).

#include <array>
#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace GameLogic::SeasonNine::Features
{
/// What an F5 packet from the server is, for the features of this file.
enum class F5Packet
{
    None,
    SkillCooldowns,
    GremoryList,
    GremoryClaimResult,
    GremoryNotice,
    MatchingState,
    MatchingNotice,
    StoreSearchResult,
    MuRummyState,
};

/// Tells which feature packet this is (C2 F5 62/64/66/68/69/6B). F5 62 is the skill cooldown snapshot when its
/// JSON has a "c" member and no "ok"/"rewards".
F5Packet ClassifyF5(const std::uint8_t* data, std::size_t size);

/// The JSON of a C2 F5 packet: from index 5 to the first NUL or the end.
std::string_view PayloadJson(const std::uint8_t* data, std::size_t size);

// ---------------------------------------------------------------------------------------------------------------
// Gremory Case

struct GremoryReward
{
    std::string id; // 32 hex digits
    std::uint32_t auth = 0;
    bool account = false; // "account" storage; otherwise "character"
    int source = 0;
    std::string sourceEn;
    std::string sourceVi;
    std::string name;
    int group = 0;
    int number = 0;
    int level = 0;
    int durability = 0;
    bool skill = false;
    bool luck = false;
    int option = 0;
    int excellent = 0;
    int ancient = 0;
    int sockets = 0;
    bool bound = false;
    std::optional<std::int64_t> receivedAtUtc;
    std::optional<std::int64_t> expiresAtUtc;
};

struct GremoryList
{
    bool ok = false;
    std::string error;
    std::string message;
    int max = 0;
    std::vector<GremoryReward> rewards;
};

struct GremoryClaimResult
{
    std::string id;
    bool ok = false;
    std::string error;
    std::string message;
};

struct GremoryNotice
{
    std::string event; // "removed", or empty for "a reward landed"
    std::string storage;
    std::string name;
    std::string message;
    std::vector<std::string> removed;
};

bool ParseGremoryList(std::string_view json, GremoryList& out);
bool ParseGremoryClaimResult(std::string_view json, GremoryClaimResult& out);
bool ParseGremoryNotice(std::string_view json, GremoryNotice& out);

/// The 16 bytes of a reward id's 32 hex digits, in written order; nothing for any other text.
std::optional<std::array<std::uint8_t, 16>> GremoryIdBytes(std::string_view hex);

/// C1 04 F5 61.
std::array<std::uint8_t, 4> BuildGremoryListRequest();

/// C1 18 F5 63, the 16 id bytes, then the auth code (uint32 little-endian); nothing for a bad id.
std::optional<std::array<std::uint8_t, 24>> BuildGremoryClaim(std::string_view id, std::uint32_t auth);

/// What the Gremory Case window shows besides its rows.
enum class GremoryStatus
{
    None,
    Loading,
    LoadFailed,   // the list answer was not ok (message: the server's, if any)
    ClaimFailed,  // F5 64 not ok (message: the server's)
    ClaimTimeout, // no F5 64 in time
};

/// The Gremory Case of the desktop window: rows only from the server, one claim at a time, and a row goes only
/// when the server answers its claim with ok.
class GremoryCaseModel
{
public:
    static constexpr std::int64_t DefaultClaimTimeoutMs = 10'000;

    explicit GremoryCaseModel(std::int64_t claimTimeoutMs = DefaultClaimTimeoutMs)
        : m_claimTimeoutMs(claimTimeoutMs)
    {
    }

    /// A list was asked for (F5 61): any waiting claim is settled by the list that comes.
    void BeginRefresh();

    /// F5 62. An ok list replaces the rows; a failed claim's status stays (the server answers every claim with
    /// F5 64 and then this list).
    void OnList(const GremoryList& list);

    /// Starts a claim of the reward; the packet to send, or nothing (another claim waits, no such row, the row's
    /// expiry has passed, bad id). nowMs is the steady clock of the timeout, nowUtcMs the wall clock of the expiry.
    std::optional<std::array<std::uint8_t, 24>> BeginClaim(std::string_view id, std::int64_t nowMs, std::int64_t nowUtcMs);

    /// F5 64. Removes the row only when ok. Returns true when it answered the waiting claim.
    bool OnClaimResult(const GremoryClaimResult& result);

    /// Ends a claim with no answer after the timeout; true when it did (then ask for the list again).
    bool Tick(std::int64_t nowMs);

    const std::vector<GremoryReward>& Rewards() const { return m_rewards; }
    std::vector<const GremoryReward*> RewardsOf(bool account) const;
    const std::string& PendingClaim() const { return m_pendingClaim; }
    bool IsClaiming() const { return !m_pendingClaim.empty(); }
    bool IsLoading() const { return m_status == GremoryStatus::Loading; }
    GremoryStatus Status() const { return m_status; }
    const std::string& StatusMessage() const { return m_statusMessage; }

private:
    void EndClaim();

    std::int64_t m_claimTimeoutMs;
    std::vector<GremoryReward> m_rewards;
    std::string m_pendingClaim;
    std::int64_t m_claimDeadlineMs = 0;
    GremoryStatus m_status = GremoryStatus::None;
    std::string m_statusMessage;
};

/// "3d 4h", "2h 5m", "7m"; "" for no expiry, "0m" when expired (the window adds the words).
struct GremoryExpiry
{
    bool hasExpiry = false;
    bool expired = false;
    int days = 0;
    int hours = 0;
    int minutes = 0;
};
GremoryExpiry GremoryExpiryOf(const std::optional<std::int64_t>& expiresAtUtcMs, std::int64_t nowUtcMs);

/// False once the reward's expiry has passed (the server would refuse it as gone); its Claim button is disabled.
bool IsGremoryClaimable(const GremoryReward& reward, std::int64_t nowUtcMs);

// ---------------------------------------------------------------------------------------------------------------
// Party / Guild matching

struct MatchingCommand
{
    std::string action; // list, post, remove, join, cancel, applicants, accept, reject
    bool guild = false;
    std::optional<std::string> q;
    std::optional<std::string> title;
    std::optional<int> minLevel;
    std::optional<int> maxLevel;
    std::optional<int> id;
    std::optional<std::string> name;
};

/// The command's JSON: q and title trimmed and cut to 40 characters; at most 250 bytes, else only action and kind.
std::string BuildMatchingCommandJson(const MatchingCommand& command);

/// C1 <len> F5 67 <json>.
std::vector<std::uint8_t> BuildMatchingCommandPacket(const MatchingCommand& command);

struct MatchingListing
{
    int id = 0;
    std::string leader;
    std::string title;
    int minLevel = 0;
    int maxLevel = 0;
    int members = 0;
    int maxMembers = 0; // the server's party size; 0 for a guild or an older server
    std::string guild;
    bool mine = false;
};

struct MatchingApplicant
{
    std::string name;
    int level = 0;
    std::string characterClass;
};

struct MatchingState
{
    bool guild = false;
    std::string action;
    bool ok = false;
    std::string error;
    std::string message;
    std::vector<MatchingListing> listings;
    std::optional<int> myListingId;
    std::optional<int> myApplication;
    std::vector<MatchingApplicant> applicants;
};

struct MatchingNotice
{
    bool guild = false;
    std::string event; // applied, accepted, rejected, removed
    std::string name;
    std::string message;
};

bool ParseMatchingState(std::string_view json, MatchingState& out);
bool ParseMatchingNotice(std::string_view json, MatchingNotice& out);

/// "members/maxMembers" of a party listing ("3/5"); just the members when the server sent no size.
std::string PartySizeText(const MatchingListing& listing);

// ---------------------------------------------------------------------------------------------------------------
// Personal store search

/// The query trimmed and cut to 40 characters (UTF-8 code points); nothing when shorter than 2.
std::optional<std::string> NormalizeStoreQuery(std::string_view query);

/// C1 <len> F5 6A <query>; nothing for a query NormalizeStoreQuery refuses.
std::optional<std::vector<std::uint8_t>> BuildStoreSearchPacket(std::string_view query);

struct StoreSearchHit
{
    std::string seller;
    int sellerId = 0;
    std::string store;
    int map = 0;
    std::string mapName;
    int x = 0;
    int y = 0;
    std::string name;
    int group = 0;
    int number = 0;
    int level = 0;
    int durability = 0;
    bool excellent = false;
    std::int64_t price = 0;
    std::string currency;
};

struct StoreSearchResult
{
    std::string query;
    bool ok = false;
    std::string error;
    std::string message;
    int total = 0;
    bool partial = false;
    bool truncated = false;
    std::vector<StoreSearchHit> results;
};

bool ParseStoreSearchResult(std::string_view json, StoreSearchResult& out);

// ---------------------------------------------------------------------------------------------------------------
// MU Rummy (C1 F5 6C -> C2 F5 6D)

struct MuRummyCard
{
    int color = 0;  // 1=Red, 2=Blue, 3=Yellow
    int number = 0; // 1..8
};

struct MuRummyState
{
    std::string action;
    bool ok = false;
    bool enabled = true;
    std::string error;
    std::string message;
    int pieces = 0;
    int requiredPieces = 24;
    int decks = 0;
    bool active = false;
    int rev = 0;
    int score = 0;
    int deckLeft = 0;
    int rewardScoreFirst = 250;
    int rewardScoreSecond = 400;
    std::vector<MuRummyCard> hand;
    std::string reward;
};

/// C1 <len> F5 6C <json>.
std::vector<std::uint8_t> BuildMuRummyCommandPacket(
    std::string_view action,
    const std::vector<int>& slots = {},
    std::optional<int> rev = std::nullopt);

bool ParseMuRummyState(std::string_view json, MuRummyState& out);

/// Whether an answer leaves other cards in the hand's places, so that no chosen place may stay chosen.
bool ChangesRummyHand(const MuRummyState& answer);

// ---------------------------------------------------------------------------------------------------------------
// Window menu (U)

/// The windows the window menu's Season 9 rows open, top to bottom.
enum class MenuWindow
{
    GremoryCase,
    Matching,
    StoreSearch,
    EventInventory,
};

/// The Season 9 rows of the window menu: all four on a Season 9 Realm, none elsewhere.
std::vector<MenuWindow> SeasonNineMenuRows(bool seasonNineRealm);
} // namespace GameLogic::SeasonNine::Features
