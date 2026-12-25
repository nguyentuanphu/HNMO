// <copyright file="S9ServerFeatures.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "GameLogic/SeasonNine/S9ServerFeatures.h"

#include "json.hpp"

#include <algorithm>
#include <climits>
#include <cmath>
#include <cstring>
#include <limits>

namespace GameLogic::SeasonNine::Features
{
namespace
{
using nlohmann::json;

constexpr std::uint8_t GroupCode = 0xF5;
constexpr std::size_t MaximumMatchingJsonBytes = 250;
constexpr std::size_t MaximumTextCharacters = 40;
constexpr std::size_t MinimumStoreQueryCharacters = 2;

json ParseObject(std::string_view text)
{
    json parsed = json::parse(text.begin(), text.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        return json();
    }

    return parsed;
}

std::string Text(const json& obj, const char* name)
{
    const auto it = obj.find(name);
    return it != obj.end() && it->is_string() ? it->get<std::string>() : std::string();
}

bool Flag(const json& obj, const char* name)
{
    const auto it = obj.find(name);
    return it != obj.end() && it->is_boolean() && it->get<bool>();
}

std::optional<std::int64_t> OptionalNumber(const json& obj, const char* name)
{
    const auto it = obj.find(name);
    if (it == obj.end() || !it->is_number())
    {
        return std::nullopt;
    }

    if (it->is_number_float())
    {
        // A double outside the int64 range (or NaN) has no defined cast: clamp it first.
        const double value = it->get<double>();
        if (std::isnan(value))
        {
            return std::nullopt;
        }

        constexpr double Lowest = -9223372036854775808.0; // -2^63, exact
        constexpr double Highest = 9223372036854775808.0; // 2^63, the first double above the range
        if (value <= Lowest)
        {
            return std::numeric_limits<std::int64_t>::min();
        }

        return value >= Highest ? std::numeric_limits<std::int64_t>::max() : static_cast<std::int64_t>(value);
    }

    if (it->is_number_unsigned())
    {
        const auto value = it->get<std::uint64_t>();
        return value > static_cast<std::uint64_t>(std::numeric_limits<std::int64_t>::max())
                   ? std::numeric_limits<std::int64_t>::max()
                   : static_cast<std::int64_t>(value);
    }

    return it->get<std::int64_t>();
}

int ClampToInt(std::int64_t value)
{
    return static_cast<int>(std::clamp<std::int64_t>(value, INT32_MIN, INT32_MAX));
}

int Number(const json& obj, const char* name)
{
    const auto value = OptionalNumber(obj, name);
    if (!value)
    {
        return 0;
    }

    return ClampToInt(*value);
}

/// Leading and trailing white space removed.
std::string_view Trim(std::string_view text)
{
    const auto isSpace = [](char c) { return c == ' ' || c == '\t' || c == '\r' || c == '\n'; };
    while (!text.empty() && isSpace(text.front()))
    {
        text.remove_prefix(1);
    }

    while (!text.empty() && isSpace(text.back()))
    {
        text.remove_suffix(1);
    }

    return text;
}

/// The first `maximum` UTF-8 code points and how many code points the text has in all.
std::string CutCharacters(std::string_view text, std::size_t maximum, std::size_t& count)
{
    count = 0;
    std::size_t end = 0;
    for (std::size_t i = 0; i < text.size(); ++i)
    {
        const auto byte = static_cast<unsigned char>(text[i]);
        if ((byte & 0xC0) != 0x80)
        {
            ++count;
            if (count == maximum + 1)
            {
                end = i;
            }
        }
    }

    return std::string(count > maximum ? text.substr(0, end) : text);
}

int HexValue(char c)
{
    if (c >= '0' && c <= '9')
    {
        return c - '0';
    }

    if (c >= 'a' && c <= 'f')
    {
        return c - 'a' + 10;
    }

    if (c >= 'A' && c <= 'F')
    {
        return c - 'A' + 10;
    }

    return -1;
}

std::vector<std::uint8_t> C1Packet(std::uint8_t subCode, std::string_view payload)
{
    std::vector<std::uint8_t> packet;
    packet.reserve(4 + payload.size());
    packet.push_back(0xC1);
    packet.push_back(static_cast<std::uint8_t>(4 + payload.size()));
    packet.push_back(GroupCode);
    packet.push_back(subCode);
    packet.insert(packet.end(), payload.begin(), payload.end());
    return packet;
}
} // namespace

std::string_view PayloadJson(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size <= 5)
    {
        return {};
    }

    const char* start = reinterpret_cast<const char*>(data + 5);
    const std::size_t maximum = size - 5;
    const void* nul = std::memchr(start, '\0', maximum);
    return std::string_view(start, nul != nullptr ? static_cast<const char*>(nul) - start : maximum);
}

F5Packet ClassifyF5(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size < 5 || data[0] != 0xC2 || data[3] != GroupCode)
    {
        return F5Packet::None;
    }

    // The C2 length must not claim more than arrived.
    const std::size_t declared = (static_cast<std::size_t>(data[1]) << 8) | data[2];
    if (declared < 5 || declared > size)
    {
        return F5Packet::None;
    }

    switch (data[4])
    {
    case 0x62:
    {
        const json obj = ParseObject(PayloadJson(data, declared));
        if (obj.is_object() && (obj.contains("rewards") || obj.contains("ok")))
        {
            return F5Packet::GremoryList;
        }

        return F5Packet::SkillCooldowns;
    }
    case 0x64:
        return F5Packet::GremoryClaimResult;
    case 0x66:
        return F5Packet::GremoryNotice;
    case 0x68:
        return F5Packet::MatchingState;
    case 0x69:
        return F5Packet::MatchingNotice;
    case 0x6B:
        return F5Packet::StoreSearchResult;
    case 0x6D:
        return F5Packet::MuRummyState;
    default:
        return F5Packet::None;
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Gremory Case

bool ParseGremoryList(std::string_view text, GremoryList& out)
{
    out = {};
    const json obj = ParseObject(text);
    if (!obj.is_object())
    {
        return false;
    }

    out.ok = Flag(obj, "ok");
    out.error = Text(obj, "error");
    out.message = Text(obj, "message");
    out.max = Number(obj, "max");
    const auto rewards = obj.find("rewards");
    if (rewards == obj.end() || !rewards->is_array())
    {
        // A list without rewards is only an answer when it says it failed.
        out.ok = false;
        return true;
    }

    for (const auto& r : *rewards)
    {
        if (!r.is_object())
        {
            continue;
        }

        GremoryReward reward;
        reward.id = Text(r, "id");
        if (!GremoryIdBytes(reward.id))
        {
            continue;
        }

        const auto auth = OptionalNumber(r, "auth");
        reward.auth = auth && *auth > 0 && *auth <= 0xFFFFFFFFLL ? static_cast<std::uint32_t>(*auth) : 0;
        reward.account = Text(r, "storage") == "account";
        reward.source = Number(r, "source");
        reward.sourceEn = Text(r, "sourceEn");
        reward.sourceVi = Text(r, "sourceVi");
        reward.name = Text(r, "name");
        reward.group = Number(r, "group");
        reward.number = Number(r, "number");
        reward.level = Number(r, "level");
        reward.durability = Number(r, "durability");
        reward.skill = Flag(r, "skill");
        reward.luck = Flag(r, "luck");
        reward.option = Number(r, "option");
        reward.excellent = Number(r, "excellent");
        reward.ancient = Number(r, "ancient");
        reward.sockets = Number(r, "sockets");
        reward.bound = Flag(r, "bound");
        reward.receivedAtUtc = OptionalNumber(r, "receivedAtUtc");
        reward.expiresAtUtc = OptionalNumber(r, "expiresAtUtc");
        out.rewards.push_back(std::move(reward));
    }

    return true;
}

bool ParseGremoryClaimResult(std::string_view text, GremoryClaimResult& out)
{
    out = {};
    const json obj = ParseObject(text);
    if (!obj.is_object())
    {
        return false;
    }

    out.id = Text(obj, "id");
    out.ok = Flag(obj, "ok");
    out.error = Text(obj, "error");
    out.message = Text(obj, "message");
    return true;
}

bool ParseGremoryNotice(std::string_view text, GremoryNotice& out)
{
    out = {};
    const json obj = ParseObject(text);
    if (!obj.is_object())
    {
        return false;
    }

    out.event = Text(obj, "event");
    out.storage = Text(obj, "storage");
    out.name = Text(obj, "name");
    out.message = Text(obj, "message");
    const auto removed = obj.find("removed");
    if (removed != obj.end() && removed->is_array())
    {
        for (const auto& name : *removed)
        {
            if (name.is_string())
            {
                out.removed.push_back(name.get<std::string>());
            }
        }
    }

    return true;
}

std::optional<std::array<std::uint8_t, 16>> GremoryIdBytes(std::string_view hex)
{
    if (hex.size() != 32)
    {
        return std::nullopt;
    }

    std::array<std::uint8_t, 16> bytes{};
    for (std::size_t i = 0; i < 16; ++i)
    {
        const int high = HexValue(hex[i * 2]);
        const int low = HexValue(hex[i * 2 + 1]);
        if (high < 0 || low < 0)
        {
            return std::nullopt;
        }

        bytes[i] = static_cast<std::uint8_t>((high << 4) | low);
    }

    return bytes;
}

std::array<std::uint8_t, 4> BuildGremoryListRequest()
{
    return {0xC1, 0x04, GroupCode, 0x61};
}

std::optional<std::array<std::uint8_t, 24>> BuildGremoryClaim(std::string_view id, std::uint32_t auth)
{
    const auto idBytes = GremoryIdBytes(id);
    if (!idBytes)
    {
        return std::nullopt;
    }

    std::array<std::uint8_t, 24> packet{};
    packet[0] = 0xC1;
    packet[1] = 24;
    packet[2] = GroupCode;
    packet[3] = 0x63;
    std::copy(idBytes->begin(), idBytes->end(), packet.begin() + 4);
    packet[20] = static_cast<std::uint8_t>(auth & 0xFF);
    packet[21] = static_cast<std::uint8_t>((auth >> 8) & 0xFF);
    packet[22] = static_cast<std::uint8_t>((auth >> 16) & 0xFF);
    packet[23] = static_cast<std::uint8_t>((auth >> 24) & 0xFF);
    return packet;
}

void GremoryCaseModel::BeginRefresh()
{
    EndClaim();
    // A timed-out claim stays told until the list arrives.
    if (m_status != GremoryStatus::ClaimTimeout)
    {
        m_status = GremoryStatus::Loading;
        m_statusMessage.clear();
    }
}

void GremoryCaseModel::OnList(const GremoryList& list)
{
    // A fresh list settles a waiting claim: its row is gone, or it can be claimed again.
    EndClaim();
    if (list.ok)
    {
        m_rewards = list.rewards;
        // The server sends a fresh list right after every claim answer (F5 64, then F5 62): a failed claim's
        // message stays until the player claims again or asks for the list.
        if (m_status != GremoryStatus::ClaimFailed)
        {
            m_status = GremoryStatus::None;
            m_statusMessage.clear();
        }
    }
    else
    {
        m_status = GremoryStatus::LoadFailed;
        m_statusMessage = list.message;
    }
}

std::optional<std::array<std::uint8_t, 24>> GremoryCaseModel::BeginClaim(std::string_view id, std::int64_t nowMs,
                                                                        std::int64_t nowUtcMs)
{
    if (IsClaiming())
    {
        return std::nullopt;
    }

    const auto it = std::find_if(m_rewards.begin(), m_rewards.end(), [id](const GremoryReward& r) { return r.id == id; });
    if (it == m_rewards.end() || !IsGremoryClaimable(*it, nowUtcMs))
    {
        return std::nullopt;
    }

    auto packet = BuildGremoryClaim(it->id, it->auth);
    if (!packet)
    {
        return std::nullopt;
    }

    m_pendingClaim = it->id;
    m_claimDeadlineMs = nowMs + m_claimTimeoutMs;
    if (m_status == GremoryStatus::ClaimFailed || m_status == GremoryStatus::ClaimTimeout)
    {
        m_status = GremoryStatus::None;
        m_statusMessage.clear();
    }

    return packet;
}

bool GremoryCaseModel::OnClaimResult(const GremoryClaimResult& result)
{
    const bool answered = IsClaiming() && m_pendingClaim == result.id;
    if (answered)
    {
        EndClaim();
    }

    if (result.ok)
    {
        // Only the server's acknowledgement removes the row.
        m_rewards.erase(std::remove_if(m_rewards.begin(), m_rewards.end(),
                                       [&result](const GremoryReward& r) { return r.id == result.id; }),
                        m_rewards.end());
        if (m_status == GremoryStatus::ClaimFailed || m_status == GremoryStatus::ClaimTimeout)
        {
            m_status = GremoryStatus::None;
            m_statusMessage.clear();
        }
    }
    else
    {
        m_status = GremoryStatus::ClaimFailed;
        m_statusMessage = result.message;
    }

    return answered;
}

bool GremoryCaseModel::Tick(std::int64_t nowMs)
{
    if (!IsClaiming() || nowMs < m_claimDeadlineMs)
    {
        return false;
    }

    EndClaim();
    m_status = GremoryStatus::ClaimTimeout;
    m_statusMessage.clear();
    return true;
}

std::vector<const GremoryReward*> GremoryCaseModel::RewardsOf(bool account) const
{
    std::vector<const GremoryReward*> out;
    for (const auto& reward : m_rewards)
    {
        if (reward.account == account)
        {
            out.push_back(&reward);
        }
    }

    return out;
}

void GremoryCaseModel::EndClaim()
{
    m_pendingClaim.clear();
    m_claimDeadlineMs = 0;
}

bool IsGremoryClaimable(const GremoryReward& reward, std::int64_t nowUtcMs)
{
    return !GremoryExpiryOf(reward.expiresAtUtc, nowUtcMs).expired;
}

GremoryExpiry GremoryExpiryOf(const std::optional<std::int64_t>& expiresAtUtcMs, std::int64_t nowUtcMs)
{
    GremoryExpiry expiry;
    if (!expiresAtUtcMs)
    {
        return expiry;
    }

    expiry.hasExpiry = true;
    if (*expiresAtUtcMs <= nowUtcMs)
    {
        expiry.expired = true;
        return expiry;
    }

    // The difference of two int64 values can pass the int64 range: count it unsigned, then cap it.
    const std::uint64_t gap = static_cast<std::uint64_t>(*expiresAtUtcMs) - static_cast<std::uint64_t>(nowUtcMs);
    const std::int64_t left = static_cast<std::int64_t>(
        std::min<std::uint64_t>(gap, static_cast<std::uint64_t>(std::numeric_limits<std::int64_t>::max())));

    const std::int64_t totalMinutes = left / 60'000;
    expiry.days = ClampToInt(totalMinutes / (60 * 24));
    expiry.hours = static_cast<int>((totalMinutes % (60 * 24)) / 60);
    expiry.minutes = std::max(static_cast<int>(totalMinutes % 60), expiry.days == 0 && expiry.hours == 0 ? 1 : 0);
    return expiry;
}

// ---------------------------------------------------------------------------------------------------------------
// Party / Guild matching

std::string BuildMatchingCommandJson(const MatchingCommand& command)
{
    json obj = json::object();
    obj["action"] = command.action;
    obj["kind"] = command.guild ? "guild" : "party";
    std::size_t count = 0;
    if (command.q)
    {
        obj["q"] = CutCharacters(Trim(*command.q), MaximumTextCharacters, count);
    }

    if (command.title)
    {
        obj["title"] = CutCharacters(Trim(*command.title), MaximumTextCharacters, count);
    }

    if (command.minLevel)
    {
        obj["minLevel"] = *command.minLevel;
    }

    if (command.maxLevel)
    {
        obj["maxLevel"] = *command.maxLevel;
    }

    if (command.id)
    {
        obj["id"] = *command.id;
    }

    if (command.name)
    {
        obj["name"] = *command.name;
    }

    // Invalid UTF-8 is replaced, never thrown.
    std::string text = obj.dump(-1, ' ', false, json::error_handler_t::replace);
    if (text.size() <= MaximumMatchingJsonBytes)
    {
        return text;
    }

    json minimal = json::object();
    minimal["action"] = command.action.size() <= 16 ? command.action : std::string("list");
    minimal["kind"] = command.guild ? "guild" : "party";
    return minimal.dump(-1, ' ', false, json::error_handler_t::replace);
}

std::vector<std::uint8_t> BuildMatchingCommandPacket(const MatchingCommand& command)
{
    return C1Packet(0x67, BuildMatchingCommandJson(command));
}

bool ParseMatchingState(std::string_view text, MatchingState& out)
{
    out = {};
    const json obj = ParseObject(text);
    if (!obj.is_object())
    {
        return false;
    }

    out.guild = Text(obj, "kind") == "guild";
    out.action = Text(obj, "action");
    out.ok = Flag(obj, "ok");
    out.error = Text(obj, "error");
    out.message = Text(obj, "message");
    if (const auto id = OptionalNumber(obj, "myListingId"))
    {
        out.myListingId = ClampToInt(*id);
    }

    if (const auto id = OptionalNumber(obj, "myApplication"))
    {
        out.myApplication = ClampToInt(*id);
    }

    const auto listings = obj.find("listings");
    if (listings != obj.end() && listings->is_array())
    {
        for (const auto& l : *listings)
        {
            if (!l.is_object())
            {
                continue;
            }

            MatchingListing listing;
            listing.id = Number(l, "id");
            listing.leader = Text(l, "leader");
            listing.title = Text(l, "title");
            listing.minLevel = Number(l, "minLevel");
            listing.maxLevel = Number(l, "maxLevel");
            listing.members = Number(l, "members");
            listing.maxMembers = Number(l, "maxMembers");
            listing.guild = Text(l, "guild");
            listing.mine = Flag(l, "mine");
            out.listings.push_back(std::move(listing));
        }
    }

    const auto applicants = obj.find("applicants");
    if (applicants != obj.end() && applicants->is_array())
    {
        for (const auto& a : *applicants)
        {
            if (a.is_object())
            {
                out.applicants.push_back({Text(a, "name"), Number(a, "level"), Text(a, "class")});
            }
        }
    }

    return true;
}

bool ParseMatchingNotice(std::string_view text, MatchingNotice& out)
{
    out = {};
    const json obj = ParseObject(text);
    if (!obj.is_object())
    {
        return false;
    }

    out.guild = Text(obj, "kind") == "guild";
    out.event = Text(obj, "event");
    out.name = Text(obj, "name");
    out.message = Text(obj, "message");
    return true;
}

std::string PartySizeText(const MatchingListing& listing)
{
    std::string text = std::to_string(listing.members);
    if (listing.maxMembers > 0)
    {
        text += "/" + std::to_string(listing.maxMembers);
    }

    return text;
}

// ---------------------------------------------------------------------------------------------------------------
// Personal store search

std::optional<std::string> NormalizeStoreQuery(std::string_view query)
{
    std::size_t count = 0;
    std::string text = CutCharacters(Trim(query), MaximumTextCharacters, count);
    if (std::min(count, MaximumTextCharacters) < MinimumStoreQueryCharacters)
    {
        return std::nullopt;
    }

    return text;
}

std::optional<std::vector<std::uint8_t>> BuildStoreSearchPacket(std::string_view query)
{
    const auto text = NormalizeStoreQuery(query);
    if (!text)
    {
        return std::nullopt;
    }

    return C1Packet(0x6A, *text);
}

bool ParseStoreSearchResult(std::string_view text, StoreSearchResult& out)
{
    out = {};
    const json obj = ParseObject(text);
    if (!obj.is_object())
    {
        return false;
    }

    out.query = Text(obj, "query");
    out.ok = Flag(obj, "ok");
    out.error = Text(obj, "error");
    out.message = Text(obj, "message");
    out.total = Number(obj, "total");
    out.partial = Flag(obj, "partial");
    out.truncated = Flag(obj, "truncated");
    const auto results = obj.find("results");
    if (results != obj.end() && results->is_array())
    {
        for (const auto& r : *results)
        {
            if (!r.is_object())
            {
                continue;
            }

            StoreSearchHit hit;
            hit.seller = Text(r, "seller");
            hit.sellerId = Number(r, "sellerId");
            hit.store = Text(r, "store");
            hit.map = Number(r, "map");
            hit.mapName = Text(r, "mapName");
            hit.x = Number(r, "x");
            hit.y = Number(r, "y");
            hit.name = Text(r, "name");
            hit.group = Number(r, "group");
            hit.number = Number(r, "number");
            hit.level = Number(r, "level");
            hit.durability = Number(r, "durability");
            hit.excellent = Flag(r, "excellent");
            hit.price = OptionalNumber(r, "price").value_or(0);
            hit.currency = Text(r, "currency");
            out.results.push_back(std::move(hit));
        }
    }

    return true;
}

std::vector<std::uint8_t> BuildMuRummyCommandPacket(
    std::string_view action,
    const std::vector<int>& slots,
    std::optional<int> rev)
{
    json obj = json::object();
    obj["action"] = std::string(action);
    if (rev.has_value())
    {
        obj["rev"] = *rev;
    }

    if (!slots.empty())
    {
        obj["slots"] = slots;
    }

    return C1Packet(0x6C, obj.dump());
}

bool ParseMuRummyState(std::string_view text, MuRummyState& out)
{
    out = {};
    const json obj = ParseObject(text);
    if (!obj.is_object())
    {
        return false;
    }

    out.action = Text(obj, "action");
    out.ok = Flag(obj, "ok");
    out.enabled = obj.contains("enabled") ? Flag(obj, "enabled") : true;
    out.error = Text(obj, "error");
    out.message = Text(obj, "message");
    out.pieces = Number(obj, "pieces");
    out.requiredPieces = Number(obj, "requiredPieces");
    if (out.requiredPieces <= 0)
    {
        out.requiredPieces = 24;
    }

    out.decks = Number(obj, "decks");
    out.active = Flag(obj, "active");
    out.rev = Number(obj, "rev");
    out.score = Number(obj, "score");
    out.deckLeft = Number(obj, "deckLeft");
    out.rewardScoreFirst = Number(obj, "rewardScoreFirst");
    out.rewardScoreSecond = Number(obj, "rewardScoreSecond");
    out.reward = Text(obj, "reward");
    const auto hand = obj.find("hand");
    if (hand != obj.end() && hand->is_array())
    {
        for (const auto& c : *hand)
        {
            if (!c.is_object())
            {
                continue;
            }

            MuRummyCard card;
            card.color = Number(c, "color");
            card.number = Number(c, "number");
            out.hand.push_back(card);
        }
    }

    return true;
}

bool ChangesRummyHand(const MuRummyState& answer)
{
    return !answer.active || answer.error == "stale_revision" ||
           (answer.ok && (answer.action == "match" || answer.action == "throw" || answer.action == "finish" ||
                          answer.action == "start"));
}

std::vector<MenuWindow> SeasonNineMenuRows(bool seasonNineRealm)
{
    if (!seasonNineRealm)
    {
        return {};
    }

    return {MenuWindow::GremoryCase, MenuWindow::Matching, MenuWindow::StoreSearch, MenuWindow::EventInventory};
}
} // namespace GameLogic::SeasonNine::Features
