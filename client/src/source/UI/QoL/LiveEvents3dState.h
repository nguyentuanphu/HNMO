// <copyright file="LiveEvents3dState.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
#pragma once

#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace UI::QoL
{

enum class LiveWatchOriginScene : std::uint8_t
{
    CharacterSelect,
    InWorld,
};

enum class LiveWatchStatus : std::uint8_t
{
    Idle,
    Listing,
    Connecting,
    Watching,
    Ended,
};

enum class LiveEventError : std::uint8_t
{
    None,
    FeatureDisabled,
    Unauthorized,
    RoomNotFound,
    WrongSeason,
    CapReached,
    TooSlow,
    ReadOnlyViolation,
    Disconnected,
    Disabled,
    RoomEnded,
    UnsafeZone,
    HeroAttacked,
    MainConnectionLost,
    Timeout,
    InvalidPayload,
};

struct LiveEventRoom
{
    std::string roomId;
    std::string realm;
    std::string eventKind;
    int eventLevel = 0;
    std::optional<int> serverId;
    int mapId = -1;
    std::string mapName;
    std::string mapNameVi;
    std::string clientVersion;
    bool isPvp = false;
    int delaySeconds = 0;
    bool healthHidden = false;
    int viewerCount = 0;
    std::string endsUtc;
};

struct LiveWatchEntryContext
{
    bool featureEnabled = false;
    LiveWatchOriginScene origin = LiveWatchOriginScene::CharacterSelect;
    bool inSafeZone = false;
};

struct LiveWatchOverlayModel
{
    bool active = false;
    std::string windowTitle;
    std::string mapLabel;
    std::string delayBadge;
    std::string healthBadge;
    std::string viewerLabel;
    std::string statusMessage;
    bool showDelayBadge = false;
    bool showHealthBadge = false;
    bool showError = false;
};

/// Read-only 3D live event watch state machine matching AE's `/portal/live-events/*` contract.
class LiveEvents3dState
{
public:
    static LiveEventError ParseErrorCode(std::string_view code) noexcept;
    static std::string_view ErrorCodeString(LiveEventError error) noexcept;
    static std::string LocalizedError(LiveEventError error, bool isVi);
    static std::string FormatWindowTitle(const LiveEventRoom& room, bool isVi);
    static std::string FormatDelayBadge(int delaySeconds, bool isVi);
    static std::string FormatHealthBadge(bool isVi);

    /// Strict read-only guard: ONLY exact `{"type":"ping"}` may ever be sent over the spectator socket.
    static bool IsAllowedOutboundText(std::string_view text) noexcept;

    /// Audio follows the client's own sound/music volume settings.
    static bool ShouldPlaySound(int soundVolumeLevel) noexcept { return soundVolumeLevel > 0; }
    static bool ShouldPlayMusic(int musicVolumeLevel) noexcept { return musicVolumeLevel > 0; }

    LiveEventError TryEnterWatch(const LiveWatchEntryContext& ctx, const LiveEventRoom& room);
    /// Looks up `roomId` strictly from the parsed `/portal/live-events/rooms` list and verifies `expectedRealm`.
    LiveEventError TryEnterRoomById(
        const LiveWatchEntryContext& ctx,
        std::string_view roomId,
        std::string_view expectedRealm);
    void LeaveWatch(LiveEventError reason = LiveEventError::None);
    void OnHeroAttacked();
    void OnMainConnectionLost();

    bool ParseRoomsJson(std::string_view jsonText, bool& outEnabled);
    void ClearRooms();
    [[nodiscard]] const LiveEventRoom* MatchRoom(
        std::string_view eventKind,
        int eventLevel,
        std::optional<int> serverId = std::nullopt) const;
    bool HandleStreamTextFrame(std::string_view jsonText);

    [[nodiscard]] bool IsFeatureEnabled() const noexcept { return m_featureEnabled; }
    [[nodiscard]] LiveWatchStatus Status() const noexcept { return m_status; }
    [[nodiscard]] bool IsWatching() const noexcept { return m_status == LiveWatchStatus::Watching || m_status == LiveWatchStatus::Connecting; }
    [[nodiscard]] LiveWatchOriginScene OriginScene() const noexcept { return m_origin; }
    [[nodiscard]] LiveEventError LastError() const noexcept { return m_lastError; }
    [[nodiscard]] const std::optional<LiveEventRoom>& ActiveRoom() const noexcept { return m_activeRoom; }
    [[nodiscard]] const std::vector<LiveEventRoom>& Rooms() const noexcept { return m_rooms; }
    [[nodiscard]] bool ShouldRenderHealthBars() const noexcept { return !m_activeRoom.has_value() || !m_activeRoom->healthHidden; }

    [[nodiscard]] LiveWatchOverlayModel BuildOverlayModel(bool isVi) const;

private:
    LiveWatchStatus m_status = LiveWatchStatus::Idle;
    LiveWatchOriginScene m_origin = LiveWatchOriginScene::CharacterSelect;
    LiveEventError m_lastError = LiveEventError::None;
    bool m_featureEnabled = false;
    std::optional<LiveEventRoom> m_activeRoom;
    std::vector<LiveEventRoom> m_rooms;
};

LiveEvents3dState& GlobalLiveEvents3dState();

} // namespace UI::QoL
