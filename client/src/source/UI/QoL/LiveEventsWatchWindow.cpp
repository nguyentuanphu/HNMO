// <copyright file="LiveEventsWatchWindow.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "stdafx.h"
#include "UI/QoL/LiveEventsWatchWindow.h"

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

int SafeJsonInt(const json& obj, const char* key, int fallback = 0)
{
    if (obj.contains(key) && obj[key].is_number_integer())
        return obj[key].get<int>();
    return fallback;
}

float SafeJsonFloat(const json& obj, const char* key, float fallback = 0.f)
{
    if (obj.contains(key) && obj[key].is_number())
        return obj[key].get<float>();
    return fallback;
}

bool SafeJsonBool(const json& obj, const char* key, bool fallback = false)
{
    if (obj.contains(key) && obj[key].is_boolean())
        return obj[key].get<bool>();
    return fallback;
}
} // namespace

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

    std::string url = origin + "/portal/live-events/rooms/" + UrlEncodeComponent(roomId) + "/stream";
    if (!realm.empty())
        url += "?realm=" + UrlEncodeComponent(realm);
    return url;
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
    if (err != LiveEventError::None)
    {
        UpdateFromState();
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
    State().LeaveWatch(reason);
    m_Snapshot.Clear();
    m_Open = false;
    UpdateFromState();
    UI::RmlBridge::SyncDocumentVisibility(m_View.Document(), false);
}

void CLiveEventsWatchWindow::UpdateFromState()
{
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
        if (status == LiveWatchStatus::Connecting)
        {
            statusMessage = isVi ? "Đang chờ khung hình đầu tiên..." : "Waiting for first picture...";
            showError = true;
        }
        else if (status == LiveWatchStatus::Watching && m_Snapshot.frameCount == 0)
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
    if (type != "frame" && type != "snapshot")
        return false;

    if (parsed.contains("mapId") && parsed["mapId"].is_number_integer())
        m_Snapshot.mapId = SafeJsonInt(parsed, "mapId", m_Snapshot.mapId);

    const bool showHp = State().ShouldRenderHealthBars();
    if (parsed.contains("actors") && parsed["actors"].is_array())
    {
        std::vector<SpectatorActorSnapshot> actors;
        actors.reserve(parsed["actors"].size());
        for (const auto& entry : parsed["actors"])
        {
            if (!entry.is_object())
                continue;
            SpectatorActorSnapshot actor;
            actor.id = SafeJsonStr(entry, "id");
            actor.name = SafeJsonStr(entry, "name");
            actor.x = SafeJsonFloat(entry, "x", 0.f);
            actor.y = SafeJsonFloat(entry, "y", 0.f);
            actor.hpPercent = showHp ? std::clamp(SafeJsonInt(entry, "hpPercent", 100), 0, 100) : -1;
            actor.visible = SafeJsonBool(entry, "visible", true);
            actors.push_back(std::move(actor));
        }
        m_Snapshot.actors = std::move(actors);
    }
    ++m_Snapshot.frameCount;
    UpdateFromState();
    return true;
}

void CLiveEventsWatchWindow::OnHeroAttacked()
{
    State().OnHeroAttacked();
    m_Snapshot.Clear();
    UpdateFromState();
}

void CLiveEventsWatchWindow::OnMainConnectionLost()
{
    State().OnMainConnectionLost();
    m_Snapshot.Clear();
    UpdateFromState();
}

} // namespace UI::QoL
