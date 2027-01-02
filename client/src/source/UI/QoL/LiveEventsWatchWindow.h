// <copyright file="LiveEventsWatchWindow.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
#pragma once

#include "UI/QoL/LiveEvents3dState.h"
#include "UI/QoL/LiveEventsWatchProcess.h"
#include "UI/RmlBridge/RmlThemedView.h"

#include <RmlUi/Core/Types.h>

#include <cstddef>
#include <cstdint>
#include <functional>
#include <string>
#include <string_view>
#include <vector>

namespace UI::QoL
{

struct SpectatorActorSnapshot
{
    std::string id;
    std::string name;
    float x = 0.f;
    float y = 0.f;
    int hpPercent = -1;
    bool visible = true;
};

/// Isolated, read-only world snapshot for the 3D live event spectator view.
/// Never reads or mutates CharactersClient[], Hero, Objects[], or SocketClient.
struct SpectatorWorldSnapshot
{
    int mapId = -1;
    std::uint64_t packetCount = 0;
    int followedObjectId = -1;
    int followedX = 0;
    int followedY = 0;
    std::vector<SpectatorActorSnapshot> actors;

    void Clear() noexcept
    {
        mapId = -1;
        packetCount = 0;
        followedObjectId = -1;
        followedX = 0;
        followedY = 0;
        actors.clear();
    }
};

/// RmlUi data model matching `Data/Interface/RmlUi/live_events_watch.rml` 1-for-1.
struct LiveEventsWatchRmlModel
{
    Rml::String windowTitle;
    Rml::String mapLabel;
    Rml::String delayBadge;
    Rml::String healthBadge;
    Rml::String viewerLabel;
    Rml::String statusMessage;
    bool showDelayBadge = false;
    bool showHealthBadge = false;
    bool showError = false;
    Rml::String leaveLabel;
};

/// Overlay controller and RmlUi window owner for `live_events_watch.rml`.
class CLiveEventsWatchWindow
{
public:
    static CLiveEventsWatchWindow& Instance();

    LiveEventError Open(
        LiveWatchOriginScene origin,
        std::string_view roomId,
        std::string_view realm,
        bool inSafeZone = true,
        bool featureEnabled = true);
    LiveEventError OpenWithContext(
        const LiveWatchEntryContext& ctx,
        std::string_view roomId,
        std::string_view realm);
    void Close(LiveEventError reason = LiveEventError::None);

    using BinaryPacketSink = std::function<void(const std::uint8_t*, std::size_t)>;

    void UpdateFromState();
    bool HandleStreamTextFrame(std::string_view jsonText);
    bool HandleBinaryPacket(const std::uint8_t* data, std::size_t size);
    void SetBinaryPacketSink(BinaryPacketSink sink);
    void OnHeroAttacked();
    void OnHeroDied();
    void OnMainConnectionLost();

    [[nodiscard]] static bool NormalizeIncomingPacket(std::vector<std::uint8_t>& packet) noexcept;
    [[nodiscard]] static std::string BuildRoomsUrl(std::string_view realm);
    /// Note: `/portal/live-events/spectate` requires the authenticated website session cookie and same-origin header.
    [[nodiscard]] static std::string BuildSpectateWsUrl(
        std::string_view baseUrl,
        std::string_view realm,
        std::string_view roomId);
    [[nodiscard]] static bool IsAllowedOutboundText(std::string_view text) noexcept
    {
        return LiveEvents3dState::IsAllowedOutboundText(text);
    }

    [[nodiscard]] bool IsOpen() const noexcept { return m_Open; }
    [[nodiscard]] const SpectatorWorldSnapshot& Snapshot() const noexcept { return m_Snapshot; }
    [[nodiscard]] const LiveEventsWatchRmlModel& Model() const noexcept { return m_View.GetModel(); }
    [[nodiscard]] const LiveEventsWatchRmlModel& ModelForTesting() const noexcept { return m_View.GetModel(); }
    [[nodiscard]] LiveEvents3dState& State() noexcept { return GlobalLiveEvents3dState(); }
    [[nodiscard]] const LiveEvents3dState& State() const noexcept { return GlobalLiveEvents3dState(); }

private:
    enum class HeroNotice : std::uint8_t
    {
        None,
        Attacked,
        Died,
    };

    CLiveEventsWatchWindow() = default;
    ~CLiveEventsWatchWindow();
    void BindModel(Rml::DataModelConstructor& c, LiveEventsWatchRmlModel& model);

    bool m_Open = false;
    HeroNotice m_HeroNotice = HeroNotice::None;
    std::string m_LaunchError;
    WatchProcessLauncher m_WatchProcess;
    SpectatorWorldSnapshot m_Snapshot;
    BinaryPacketSink m_BinaryPacketSink;
    UI::RmlBridge::ThemedView<LiveEventsWatchRmlModel> m_View{
        "live_events_watch",
        [this](Rml::DataModelConstructor& c, LiveEventsWatchRmlModel& m) { BindModel(c, m); },
        {{"Data/Interface/RmlUi/live_events_watch.rml"}}};
};

} // namespace UI::QoL
