// <copyright file="LiveEventsWatchWindow.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "stdafx.h"
#include "UI/QoL/LiveEventsWatchWindow.h"
#include "UI/QoL/LiveEventsPortalFetcher.h"

#include "Data/GameConfig/GameConfig.h"
#include "UI/RmlBridge/RmlDocumentVisibility.h"
#include "UI/RmlBridge/RmlSyncField.h"
#include "json.hpp"

#include <algorithm>
#include <cctype>
#include <cstdio>

namespace UI::QoL
{
namespace
{
using json = nlohmann::json;

bool IsViLocale()
{
    return GameConfig::GetInstance().IsVietnamese();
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

std::string SafeJsonStr(const json& obj, const char* key, const std::string& fallback = {})
{
    if (obj.contains(key) && obj[key].is_string())
        return obj[key].get<std::string>();
    return fallback;
}

bool HasJsonInt(const json& obj, const char* key)
{
    return obj.contains(key) && obj[key].is_number_integer();
}

int SafeJsonInt(const json& obj, const char* key, int fallback = 0)
{
    if (HasJsonInt(obj, key))
        return obj[key].get<int>();
    return fallback;
}
} // namespace

CLiveEventsWatchWindow::~CLiveEventsWatchWindow()
{
    m_WatchProcess.Stop();
}

CLiveEventsWatchWindow& CLiveEventsWatchWindow::Instance()
{
    static CLiveEventsWatchWindow s_instance;
    return s_instance;
}

std::string CLiveEventsWatchWindow::BuildRoomsUrl(std::string_view realm)
{
    if (realm.empty())
        return "/portal/live-events/rooms";
    return "/portal/live-events/rooms?realm=" + UrlEncodeComponent(realm);
}

// Note: `/portal/live-events/spectate` requires the authenticated website session cookie and same-origin header.
std::string CLiveEventsWatchWindow::BuildSpectateWsUrl(
    std::string_view baseUrl,
    std::string_view realm,
    std::string_view roomId)
{
    std::string origin(baseUrl);
    while (!origin.empty() && origin.back() == '/')
        origin.pop_back();

    if (origin.rfind("https://", 0) == 0)
        origin.replace(0, 8, "wss://");
    else if (origin.rfind("http://", 0) == 0)
        origin.replace(0, 7, "ws://");

    std::string url = origin + "/portal/live-events/spectate";
    bool hasQuery = false;
    auto appendParam = [&](std::string_view key, std::string_view value) {
        if (value.empty())
            return;
        url.push_back(hasQuery ? '&' : '?');
        hasQuery = true;
        url.append(key);
        url.push_back('=');
        url.append(UrlEncodeComponent(value));
    };
    appendParam("realm", realm);
    appendParam("season", realm);
    appendParam("roomId", roomId);
    return url;
}

bool CLiveEventsWatchWindow::NormalizeIncomingPacket(std::vector<std::uint8_t>& packet) noexcept
{
    if (packet.size() < 3)
        return false;

    const std::uint8_t header = packet[0];
    if (header != 0xC1 && header != 0xC2 && header != 0xC3 && header != 0xC4)
        return false;

    // Matches `asSentByGame` in client/web/src/live/spectatorLink.ts.
    if (header == 0xC1 && (packet[2] == 0x19 || packet[2] == 0x1E))
        packet[0] = 0xC3;

    return true;
}

void CLiveEventsWatchWindow::SetBinaryPacketSink(BinaryPacketSink sink)
{
    m_BinaryPacketSink = std::move(sink);
}

void CLiveEventsWatchWindow::BindModel(Rml::DataModelConstructor& c, LiveEventsWatchRmlModel& model)
{
    c.Bind("window_title", &model.windowTitle);
    c.Bind("map_label", &model.mapLabel);
    c.Bind("delay_badge", &model.delayBadge);
    c.Bind("health_badge", &model.healthBadge);
    c.Bind("viewer_label", &model.viewerLabel);
    c.Bind("status_message", &model.statusMessage);
    c.Bind("show_delay_badge", &model.showDelayBadge);
    c.Bind("show_health_badge", &model.showHealthBadge);
    c.Bind("show_error", &model.showError);
    c.Bind("leave_label", &model.leaveLabel);

    c.BindEventCallback("lew_leave", [this](Rml::DataModelHandle, Rml::Event&, const Rml::VariantList&) {
        Close(LiveEventError::None);
    });
}

LiveEventError CLiveEventsWatchWindow::Open(
    LiveWatchOriginScene origin,
    std::string_view roomId,
    std::string_view realm,
    bool inSafeZone,
    bool featureEnabled)
{
    LiveWatchEntryContext ctx;
    ctx.featureEnabled = featureEnabled;
    ctx.origin = origin;
    ctx.inSafeZone = inSafeZone;
    return OpenWithContext(ctx, roomId, realm);
}

LiveEventError CLiveEventsWatchWindow::OpenWithContext(
    const LiveWatchEntryContext& ctx,
    std::string_view roomId,
    std::string_view realm)
{
    const LiveEventError err = State().TryEnterRoomById(ctx, roomId, realm);
    m_Snapshot.Clear();
    m_HeroNotice = HeroNotice::None;
    m_LaunchError.clear();
    if (err != LiveEventError::None)
    {
        m_Open = false;
        m_View.Ensure();
        UpdateFromState();
        UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
        return err;
    }

    if (const auto& active = State().ActiveRoom(); active.has_value())
        m_Snapshot.mapId = active->mapId;

    m_Open = true;
    m_View.Ensure();
    UpdateFromState();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), true);
    return LiveEventError::None;
}

void CLiveEventsWatchWindow::Close(LiveEventError reason)
{
    m_WatchProcess.Stop();
    m_HeroNotice = HeroNotice::None;
    m_LaunchError.clear();
    State().LeaveWatch(reason);
    m_Snapshot.Clear();
    m_Open = false;
    UpdateFromState();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CLiveEventsWatchWindow::UpdateFromState()
{
    if (m_Open && !m_WatchProcess.IsRunning() && m_LaunchError.empty()
        && GlobalLiveEventsPortalFetcher().HasSessionCookie())
    {
        if (const auto& active = State().ActiveRoom();
            active.has_value() && !active->roomId.empty() && active->mapId >= 0)
        {
            const auto& gameCfg = GameConfig::GetInstance();
            const std::string host = gameCfg.GetEffectiveWebHostUtf8();
            const std::string scheme = gameCfg.GetEffectiveWebSchemeUtf8();
            const int port = gameCfg.GetEffectiveWebPort();
            if (host.empty() || port <= 0)
            {
                m_LaunchError = "missing_origin";
            }
            else
            {
                const bool isDefaultPort =
                    (scheme == "https" && port == 443) || (scheme == "http" && port == 80);
                const std::string origin = isDefaultPort
                    ? (scheme + "://" + host)
                    : (scheme + "://" + host + ":" + std::to_string(port));

                WatchProcessConfig watchCfg;
                watchCfg.wsUrl = BuildSpectateWsUrl(origin, active->realm, active->roomId);
                watchCfg.sessionCookie = std::string(GlobalLiveEventsPortalFetcher().SessionCookie());
                watchCfg.origin = origin;
                watchCfg.realm = active->realm;
                watchCfg.roomId = active->roomId;
                watchCfg.mapId = active->mapId;
                watchCfg.parentPid = 0;

                std::string launchErr;
                if (!m_WatchProcess.Launch(watchCfg, &launchErr))
                {
                    m_LaunchError = launchErr.empty() ? "launch_failed" : std::move(launchErr);
                }
                WipeWatchSecret(watchCfg.sessionCookie);
            }
        }
    }

    const bool isVi = IsViLocale();
    const LiveWatchOverlayModel overlay = State().BuildOverlayModel(isVi);
    const LiveWatchStatus status = State().Status();

    Rml::String windowTitle = overlay.windowTitle;
    if (windowTitle.empty())
        windowTitle = isVi ? "Xem trực tiếp sự kiện" : "Live Event Watch";

    Rml::String statusMessage = overlay.statusMessage;
    bool showError = overlay.showError;

    if (!showError)
    {
        const std::string_view ticketError = GlobalLiveEventsPortalFetcher().LastTicketError();
        if (!m_LaunchError.empty())
        {
            statusMessage = isVi ? "Không thể mở cửa sổ xem trực tiếp."
                                 : "Could not launch the live watch window.";
            showError = true;
        }
        else if (!ticketError.empty())
        {
            statusMessage = LiveEvents3dState::LocalizedError(
                LiveEvents3dState::ParseErrorCode(ticketError), isVi);
            showError = true;
        }
        else if (m_HeroNotice == HeroNotice::Attacked)
        {
            statusMessage = isVi ? "Nhân vật của bạn đang bị tấn công."
                                 : "Your character is under attack.";
            showError = true;
        }
        else if (m_HeroNotice == HeroNotice::Died)
        {
            statusMessage = isVi ? "Nhân vật của bạn đã gục ngã."
                                 : "Your character died.";
            showError = true;
        }
        else if (status == LiveWatchStatus::Connecting)
        {
            statusMessage = isVi ? "Đang chờ khung hình đầu tiên..." : "Waiting for first picture...";
            showError = true;
        }
        else if (status == LiveWatchStatus::Watching && m_Snapshot.packetCount == 0)
        {
            statusMessage = isVi ? "Đã kết nối, đang chờ hình ảnh..." : "Connected, waiting for picture...";
            showError = true;
        }
        else if (status == LiveWatchStatus::Idle && !m_Open)
        {
            statusMessage = isVi ? "Đã rời phòng xem." : "Left live event.";
            showError = false;
        }
    }

    auto& b = m_View.Binder();
    SyncField(b, &LiveEventsWatchRmlModel::windowTitle, "window_title", std::move(windowTitle));
    SyncField(b, &LiveEventsWatchRmlModel::mapLabel, "map_label", Rml::String(overlay.mapLabel));
    SyncField(b, &LiveEventsWatchRmlModel::delayBadge, "delay_badge", Rml::String(overlay.delayBadge));
    SyncField(b, &LiveEventsWatchRmlModel::healthBadge, "health_badge", Rml::String(overlay.healthBadge));
    SyncField(b, &LiveEventsWatchRmlModel::viewerLabel, "viewer_label", Rml::String(overlay.viewerLabel));
    SyncField(b, &LiveEventsWatchRmlModel::statusMessage, "status_message", std::move(statusMessage));
    SyncField(b, &LiveEventsWatchRmlModel::showDelayBadge, "show_delay_badge", overlay.showDelayBadge);
    SyncField(b, &LiveEventsWatchRmlModel::showHealthBadge, "show_health_badge", overlay.showHealthBadge);
    SyncField(b, &LiveEventsWatchRmlModel::showError, "show_error", showError);
    SyncField(b, &LiveEventsWatchRmlModel::leaveLabel, "leave_label",
              Rml::String(isVi ? "Rời phòng" : "Leave"));
}

bool CLiveEventsWatchWindow::HandleStreamTextFrame(std::string_view jsonText)
{
    if (State().HandleStreamTextFrame(jsonText))
    {
        if (State().Status() == LiveWatchStatus::Watching)
        {
            if (const auto& active = State().ActiveRoom(); active.has_value() && m_Snapshot.mapId < 0)
                m_Snapshot.mapId = active->mapId;
        }
        else if (State().Status() == LiveWatchStatus::Ended)
        {
            m_Snapshot.Clear();
        }
        UpdateFromState();
        return true;
    }

    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
        return false;

    const std::string type = SafeJsonStr(parsed, "type");
    if (type == "map")
    {
        if (!HasJsonInt(parsed, "mapId") || !HasJsonInt(parsed, "objectId")
            || !HasJsonInt(parsed, "x") || !HasJsonInt(parsed, "y"))
            return false;
        m_Snapshot.mapId = SafeJsonInt(parsed, "mapId", m_Snapshot.mapId);
        m_Snapshot.followedObjectId = SafeJsonInt(parsed, "objectId", -1);
        m_Snapshot.followedX = SafeJsonInt(parsed, "x", 0);
        m_Snapshot.followedY = SafeJsonInt(parsed, "y", 0);
        m_Snapshot.actors.clear();
        UpdateFromState();
        return true;
    }
    if (type == "character")
    {
        if (!HasJsonInt(parsed, "objectId") || !HasJsonInt(parsed, "x") || !HasJsonInt(parsed, "y"))
            return false;
        m_Snapshot.followedObjectId = SafeJsonInt(parsed, "objectId", -1);
        m_Snapshot.followedX = SafeJsonInt(parsed, "x", 0);
        m_Snapshot.followedY = SafeJsonInt(parsed, "y", 0);
        UpdateFromState();
        return true;
    }
    return false;
}

bool CLiveEventsWatchWindow::HandleBinaryPacket(const std::uint8_t* data, std::size_t size)
{
    if (!State().IsWatching() || data == nullptr || size < 3)
        return false;

    std::vector<std::uint8_t> packet(data, data + size);
    if (!NormalizeIncomingPacket(packet))
        return false;

    ++m_Snapshot.packetCount;
    if (m_BinaryPacketSink)
        m_BinaryPacketSink(packet.data(), packet.size());

    if (m_Snapshot.packetCount == 1)
        UpdateFromState();

    return true;
}

void CLiveEventsWatchWindow::OnHeroAttacked()
{
    if (!m_Open)
        return;
    m_HeroNotice = HeroNotice::Attacked;
    UpdateFromState();
}

void CLiveEventsWatchWindow::OnHeroDied()
{
    if (!m_Open)
        return;
    m_HeroNotice = HeroNotice::Died;
    UpdateFromState();
}

void CLiveEventsWatchWindow::OnMainConnectionLost()
{
    m_WatchProcess.Stop();
    m_HeroNotice = HeroNotice::None;
    State().OnMainConnectionLost();
    m_Snapshot.Clear();
    UpdateFromState();
}

} // namespace UI::QoL
