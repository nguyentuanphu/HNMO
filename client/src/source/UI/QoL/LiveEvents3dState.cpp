// <copyright file="LiveEvents3dState.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "UI/QoL/LiveEvents3dState.h"

#include "json.hpp"

#include <algorithm>

namespace UI::QoL
{
namespace
{
using json = nlohmann::json;

std::string SafeStr(const json& obj, const char* key, const std::string& fallback = {})
{
    if (obj.contains(key) && obj[key].is_string())
        return obj[key].get<std::string>();
    return fallback;
}

int SafeInt(const json& obj, const char* key, int fallback = 0)
{
    if (obj.contains(key) && obj[key].is_number_integer())
        return obj[key].get<int>();
    return fallback;
}

bool SafeBool(const json& obj, const char* key, bool fallback = false)
{
    if (obj.contains(key) && obj[key].is_boolean())
        return obj[key].get<bool>();
    return fallback;
}

LiveEventRoom ParseRoomObject(const json& obj)
{
    LiveEventRoom r;
    r.roomId = SafeStr(obj, "roomId");
    r.realm = SafeStr(obj, "realm");
    r.eventKind = SafeStr(obj, "eventKind");
    r.eventLevel = SafeInt(obj, "eventLevel", 0);
    if (obj.contains("serverId") && obj["serverId"].is_number_integer())
        r.serverId = obj["serverId"].get<int>();
    r.mapId = SafeInt(obj, "mapId", -1);
    r.mapName = SafeStr(obj, "mapName");
    r.mapNameVi = SafeStr(obj, "mapNameVi", r.mapName);
    r.clientVersion = SafeStr(obj, "clientVersion");
    r.isPvp = SafeBool(obj, "isPvp", false);
    r.delaySeconds = std::max(0, SafeInt(obj, "delaySeconds", r.isPvp ? 30 : 0));
    r.healthHidden = SafeBool(obj, "healthHidden", r.isPvp);
    r.viewerCount = std::max(0, SafeInt(obj, "viewerCount", 0));
    r.endsUtc = SafeStr(obj, "endsUtc");
    return r;
}
} // namespace

LiveEventError LiveEvents3dState::ParseErrorCode(std::string_view code) noexcept
{
    if (code == "feature_disabled") return LiveEventError::FeatureDisabled;
    if (code == "unauthorized") return LiveEventError::Unauthorized;
    if (code == "room_not_found") return LiveEventError::RoomNotFound;
    if (code == "wrong_season") return LiveEventError::WrongSeason;
    if (code == "cap_reached" || code == "spectate_pool_full" || code == "full") return LiveEventError::CapReached;
    if (code == "too_slow") return LiveEventError::TooSlow;
    if (code == "read_only") return LiveEventError::ReadOnlyViolation;
    if (code == "disconnected") return LiveEventError::Disconnected;
    if (code == "disabled") return LiveEventError::Disabled;
    if (code == "room_ended" || code == "closed") return LiveEventError::RoomEnded;
    if (code == "unsafe_zone") return LiveEventError::UnsafeZone;
    if (code == "attacked") return LiveEventError::HeroAttacked;
    if (code == "main_connection_lost") return LiveEventError::MainConnectionLost;
    if (code == "timeout") return LiveEventError::Timeout;
    return LiveEventError::InvalidPayload;
}

std::string_view LiveEvents3dState::ErrorCodeString(LiveEventError error) noexcept
{
    switch (error)
    {
    case LiveEventError::None: return "";
    case LiveEventError::FeatureDisabled: return "feature_disabled";
    case LiveEventError::Unauthorized: return "unauthorized";
    case LiveEventError::RoomNotFound: return "room_not_found";
    case LiveEventError::WrongSeason: return "wrong_season";
    case LiveEventError::CapReached: return "cap_reached";
    case LiveEventError::TooSlow: return "too_slow";
    case LiveEventError::ReadOnlyViolation: return "read_only";
    case LiveEventError::Disconnected: return "disconnected";
    case LiveEventError::Disabled: return "disabled";
    case LiveEventError::RoomEnded: return "room_ended";
    case LiveEventError::UnsafeZone: return "unsafe_zone";
    case LiveEventError::HeroAttacked: return "attacked";
    case LiveEventError::MainConnectionLost: return "main_connection_lost";
    case LiveEventError::Timeout: return "timeout";
    case LiveEventError::InvalidPayload:
    default: return "invalid_payload";
    }
}

std::string LiveEvents3dState::LocalizedError(LiveEventError error, bool isVi)
{
    switch (error)
    {
    case LiveEventError::None:
        return {};
    case LiveEventError::FeatureDisabled:
    case LiveEventError::Disabled:
        return isVi ? "Chủ server đã tắt xem trực tiếp sự kiện." : "Live event watching is turned off by the host.";
    case LiveEventError::Unauthorized:
        return isVi ? "Cần đăng nhập để xem sự kiện này." : "Please sign in to watch this event.";
    case LiveEventError::RoomNotFound:
    case LiveEventError::RoomEnded:
        return isVi ? "Phòng sự kiện đã kết thúc." : "This event room has ended.";
    case LiveEventError::WrongSeason:
        return isVi ? "Phòng này thuộc server mùa khác." : "This event room belongs to a different season.";
    case LiveEventError::CapReached:
        return isVi ? "Phòng xem đã đầy người." : "The viewer limit has been reached.";
    case LiveEventError::TooSlow:
        return isVi ? "Kết nối quá chậm, đã ngắt xem trực tiếp." : "Your connection was too slow and disconnected from live view.";
    case LiveEventError::ReadOnlyViolation:
        return isVi ? "Chế độ chỉ xem không cho phép thao tác này." : "Watch-only mode does not allow that action.";
    case LiveEventError::Disconnected:
        return isVi ? "Đã ngắt kết nối khỏi phòng xem." : "Disconnected from the live event.";
    case LiveEventError::UnsafeZone:
        return isVi ? "Chỉ có thể xem trực tiếp khi đứng ở vùng an toàn hoặc màn hình chọn nhân vật."
                    : "You can only watch live from a safe zone or the character select screen.";
    case LiveEventError::HeroAttacked:
        return isVi ? "Nhân vật đang bị tấn công — đã quay lại game ngay."
                    : "Your character was attacked — returned to the game immediately.";
    case LiveEventError::MainConnectionLost:
        return isVi ? "Mất kết nối server — đã đóng chế độ xem."
                    : "Lost connection to the game server — closed live view.";
    case LiveEventError::Timeout:
        return isVi ? "Hết thời gian chờ vé xem trực tiếp. Vui lòng thử lại."
                    : "Timed out waiting for a live watch ticket. Please try again.";
    case LiveEventError::InvalidPayload:
    default:
        return isVi ? "Không đọc được dữ liệu sự kiện trực tiếp." : "Could not read live event data.";
    }
}

std::string LiveEvents3dState::FormatWindowTitle(const LiveEventRoom& room, bool isVi)
{
    const std::string& label = isVi && !room.mapNameVi.empty()
        ? room.mapNameVi
        : (!room.mapName.empty() ? room.mapName : (!room.eventKind.empty() ? room.eventKind : room.roomId));
    return isVi ? ("Xem live " + label) : ("Watch " + label + " live");
}

std::string LiveEvents3dState::FormatDelayBadge(int delaySeconds, bool isVi)
{
    if (delaySeconds <= 0)
        return {};
    return isVi
        ? ("Độ trễ ~" + std::to_string(delaySeconds) + "s")
        : ("~" + std::to_string(delaySeconds) + "s delay");
}

std::string LiveEvents3dState::FormatHealthBadge(bool isVi)
{
    return isVi ? "Ẩn máu/SD" : "HP/SD hidden";
}

bool LiveEvents3dState::IsAllowedOutboundText(std::string_view text) noexcept
{
    return text == "{\"type\":\"ping\"}";
}

LiveEventError LiveEvents3dState::TryEnterWatch(const LiveWatchEntryContext& ctx, const LiveEventRoom& room)
{
    if (!ctx.featureEnabled)
    {
        m_lastError = LiveEventError::FeatureDisabled;
        return m_lastError;
    }
    if (ctx.origin == LiveWatchOriginScene::InWorld && !ctx.inSafeZone)
    {
        m_lastError = LiveEventError::UnsafeZone;
        return m_lastError;
    }
    if (room.roomId.empty())
    {
        m_lastError = LiveEventError::RoomNotFound;
        return m_lastError;
    }

    m_origin = ctx.origin;
    m_activeRoom = room;
    m_lastError = LiveEventError::None;
    m_status = LiveWatchStatus::Connecting;
    return LiveEventError::None;
}

LiveEventError LiveEvents3dState::TryEnterRoomById(
    const LiveWatchEntryContext& ctx,
    std::string_view roomId,
    std::string_view expectedRealm)
{
    if (!ctx.featureEnabled)
    {
        m_lastError = LiveEventError::FeatureDisabled;
        return m_lastError;
    }
    const auto it = std::find_if(m_rooms.begin(), m_rooms.end(), [&](const LiveEventRoom& r) {
        return r.roomId == roomId;
    });
    if (it == m_rooms.end())
    {
        m_lastError = LiveEventError::RoomNotFound;
        return m_lastError;
    }
    if (!expectedRealm.empty() && !it->realm.empty() && it->realm != expectedRealm)
    {
        m_lastError = LiveEventError::WrongSeason;
        return m_lastError;
    }
    if (!expectedRealm.empty())
    {
        const std::string expectedPrefix = std::string(expectedRealm) + "-";
        if (it->roomId.rfind(expectedPrefix, 0) != 0)
        {
            m_lastError = LiveEventError::WrongSeason;
            return m_lastError;
        }
    }
    return TryEnterWatch(ctx, *it);
}

void LiveEvents3dState::LeaveWatch(LiveEventError reason)
{
    m_activeRoom.reset();
    m_lastError = reason;
    m_status = (reason == LiveEventError::None) ? LiveWatchStatus::Idle : LiveWatchStatus::Ended;
}

void LiveEvents3dState::OnHeroAttacked()
{
    if (IsWatching())
    {
        LeaveWatch(LiveEventError::HeroAttacked);
    }
}

void LiveEvents3dState::OnMainConnectionLost()
{
    if (IsWatching())
    {
        LeaveWatch(LiveEventError::MainConnectionLost);
    }
}

bool LiveEvents3dState::ParseRoomsJson(std::string_view jsonText, bool& outEnabled)
{
    outEnabled = false;
    m_featureEnabled = false;
    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        m_lastError = LiveEventError::InvalidPayload;
        return false;
    }

    outEnabled = SafeBool(parsed, "enabled", true);
    m_featureEnabled = outEnabled;
    m_rooms.clear();
    if (!outEnabled)
    {
        m_lastError = LiveEventError::FeatureDisabled;
        return true;
    }

    if (parsed.contains("rooms") && parsed["rooms"].is_array())
    {
        for (const auto& entry : parsed["rooms"])
        {
            if (entry.is_object())
            {
                LiveEventRoom r = ParseRoomObject(entry);
                if (!r.roomId.empty())
                    m_rooms.push_back(std::move(r));
            }
        }
    }
    m_lastError = LiveEventError::None;
    return true;
}

void LiveEvents3dState::ClearRooms()
{
    m_rooms.clear();
    m_featureEnabled = false;
}

const LiveEventRoom* LiveEvents3dState::MatchRoom(
    std::string_view eventKind,
    int eventLevel,
    std::optional<int> serverId) const
{
    for (const auto& r : m_rooms)
    {
        if (r.eventKind != eventKind || r.eventLevel != eventLevel)
            continue;
        if (serverId.has_value() && r.serverId.has_value() && *r.serverId != *serverId)
            continue;
        return &r;
    }
    return nullptr;
}

bool LiveEvents3dState::HandleStreamTextFrame(std::string_view jsonText)
{
    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        return false;
    }

    const std::string type = SafeStr(parsed, "type");
    if (type == "hello")
    {
        LiveEventRoom r = ParseRoomObject(parsed);
        if (r.roomId.empty() && m_activeRoom.has_value())
            r.roomId = m_activeRoom->roomId;
        m_activeRoom = std::move(r);
        m_status = LiveWatchStatus::Watching;
        m_lastError = LiveEventError::None;
        return true;
    }
    if (type == "meta")
    {
        if (m_activeRoom.has_value())
        {
            m_activeRoom->viewerCount = std::max(0, SafeInt(parsed, "viewerCount", m_activeRoom->viewerCount));
        }
        return true;
    }
    if (type == "pong")
    {
        return true;
    }
    if (type == "end")
    {
        const std::string reason = SafeStr(parsed, "reason", "room_ended");
        LeaveWatch(ParseErrorCode(reason));
        return true;
    }
    return false;
}

LiveWatchOverlayModel LiveEvents3dState::BuildOverlayModel(bool isVi) const
{
    LiveWatchOverlayModel m;
    m.active = IsWatching() || m_status == LiveWatchStatus::Ended;
    if (m_activeRoom.has_value())
    {
        m.windowTitle = FormatWindowTitle(*m_activeRoom, isVi);
        m.mapLabel = isVi && !m_activeRoom->mapNameVi.empty() ? m_activeRoom->mapNameVi : m_activeRoom->mapName;
        if (m_activeRoom->delaySeconds > 0)
        {
            m.showDelayBadge = true;
            m.delayBadge = FormatDelayBadge(m_activeRoom->delaySeconds, isVi);
        }
        if (m_activeRoom->healthHidden)
        {
            m.showHealthBadge = true;
            m.healthBadge = FormatHealthBadge(isVi);
        }
        m.viewerLabel = std::to_string(m_activeRoom->viewerCount) + (isVi ? " người xem" : " watching");
    }
    if (m_lastError != LiveEventError::None)
    {
        m.showError = true;
        m.statusMessage = LocalizedError(m_lastError, isVi);
    }
    return m;
}

LiveEvents3dState& GlobalLiveEvents3dState()
{
    static LiveEvents3dState s_state;
    return s_state;
}

} // namespace UI::QoL
