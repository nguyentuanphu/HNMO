// <copyright file="EquipmentInspectWindow.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <array>
#include <cstdint>
#include <functional>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace UI::QoL
{
inline constexpr std::size_t kInspectSlotCount = 12;
inline constexpr int kMaxInspectTileRange = 16;
inline constexpr std::int64_t kInspectRateLimitMs = 2000;

struct InspectSlotLabel
{
    int slotIndex = 0;
    std::string_view slotKey;
    std::string_view labelEn;
    std::string_view labelVi;
};

struct InspectedCharacterHeader
{
    std::string characterName;
    std::string classCode;
    std::string classNameEn;
    std::string classNameVi;
    int level = 0;
    int resetCount = 0;
    int masterResetCount = 0;
    std::optional<std::string> guildName;
};

struct InspectedItemSlot
{
    int slotIndex = 0;
    std::string slotKey;
    int itemGroup = 0;
    int itemNumber = 0;
    std::string itemNameEn;
    std::string itemNameVi;
    int upgradeLevel = 0;
    bool hasSkill = false;
    bool hasLuck = false;
    int additionalOptionLevel = 0;
    std::vector<std::string> excellentOptions;
    std::optional<std::string> ancientSetName;
    std::optional<std::string> harmonyOption;
    bool has380Option = false;
    std::vector<std::string> socketOptions;
};

struct TargetProximityContext
{
    std::string_view requesterRealm;
    std::string_view targetRealm;
    int requesterMapId = -1;
    int targetMapId = -1;
    int tileDistance = 999;
    bool targetOnline = false;
};

struct InspectResponseResult
{
    bool accepted = false;
    bool hiddenByPlayer = false;
    bool rateLimited = false;
    std::string errorCode;
    std::string statusMessageEn;
    std::string statusMessageVi;
};

struct EquipmentInspectViewModel
{
    bool open = false;
    bool readOnly = true;
    bool hideMyEquipment = false;
    bool hiddenByTarget = false;
    bool focusRestored = false;
    bool mobileLayout = false; // True when width <= 480 (e.g. 390x844)
    int modalWidthPx = 480;
    int gridColumns = 3;
    std::string titleText;
    std::string hideToggleLabel;
    std::string statusMessage;
    std::optional<InspectedCharacterHeader> character;
    std::vector<InspectedItemSlot> slots;
};

/**
 * Fail-closed Desktop Client controller for Character Equipment Inspect (`inspect_equipment`).
 * Default OFF; zero ProtocolVersion changes; server-enforced HideMyEquipment with Classic 0.97d parity.
 */
class EquipmentInspectWindow
{
public:
    /// Master Hub switch (`inspect_equipment`). Clearing OFF closes modal and hides all triggers.
    void SetFeatureEnabled(bool enabled);
    [[nodiscard]] bool IsFeatureEnabled() const noexcept { return m_featureEnabled; }

    [[nodiscard]] bool ShouldShowContextMenuAction() const noexcept { return m_featureEnabled; }

    /// Parses `/inspect <CharacterName>` returning trimmed valid target (1..16 chars), or nullopt if disabled/invalid.
    [[nodiscard]] std::optional<std::string> ParseInspectSlashCommand(std::string_view chatLine) const;

    /// Client-side rate limit (1 req / 2s, max 1 in-flight) + same-realm/same-map/<=16-tile check.
    [[nodiscard]] InspectResponseResult ValidateRequestPreflight(
        const TargetProximityContext& proximity,
        std::int64_t nowMs) const;

    void MarkRequestStarted(std::int64_t nowMs) noexcept;
    void MarkRequestFinished() noexcept;

    /// Parses GET /portal/inspect JSON; enforces Classic 0.97d purity & zero partial leak on hidden_by_player.
    InspectResponseResult LoadInspectResponseJson(
        std::string_view jsonText,
        std::string_view seasonCode);

    /// Injectable HTTP fetcher returning raw GET /portal/inspect JSON body (empty on transport error).
    using InspectFetchFn = std::function<std::string(
        std::string_view targetName,
        std::string_view realmKey,
        std::string_view locale)>;
    void SetInspectFetcher(InspectFetchFn fetcher) { m_fetcher = std::move(fetcher); }

    /// Injectable HTTP updater returning raw PUT /portal/account/inspect-privacy JSON body (empty on error).
    using PrivacyUpdateFn = std::function<std::string(
        std::string_view realmKey,
        std::string_view characterName,
        bool hideEquipment,
        bool applyToAccount)>;
    void SetPrivacyUpdater(PrivacyUpdateFn updater) { m_privacyUpdater = std::move(updater); }

    /// Sends PUT /portal/account/inspect-privacy via registered updater; reverts state on failure.
    bool RequestSetPrivacy(
        std::string_view realmKey,
        std::string_view characterName,
        bool hideEquipment,
        bool applyToAccount);

    /// Preflights, fetches GET /portal/inspect via registered fetcher, and updates modal state.
    InspectResponseResult RequestInspect(
        std::string_view targetName,
        std::string_view realmKey,
        std::string_view seasonCode,
        std::string_view locale,
        const TargetProximityContext& proximity,
        std::int64_t nowMs);

    void SetHideMyEquipment(bool hide) noexcept { m_hideMyEquipment = hide; }
    [[nodiscard]] bool HideMyEquipment() const noexcept { return m_hideMyEquipment; }
    [[nodiscard]] std::string BuildPrivacyUpdateJson(
        std::string_view realmKey,
        std::string_view characterName,
        bool hideEquipment,
        bool applyToAccount) const;
    bool ApplyPrivacyResponseJson(std::string_view jsonText);

    void CloseModal(bool viaEscape = false);
    [[nodiscard]] bool HandleKeyEscape();
    [[nodiscard]] bool IsOpen() const noexcept { return m_featureEnabled && m_modalOpen; }
    [[nodiscard]] bool WasFocusRestored() const noexcept { return m_focusRestored; }

    [[nodiscard]] EquipmentInspectViewModel BuildViewModel(
        std::string_view locale,
        int viewportWidth,
        int viewportHeight) const;

    [[nodiscard]] static const std::array<InspectSlotLabel, kInspectSlotCount>& CanonicalSlotLabels() noexcept;
    [[nodiscard]] static bool IsClassicSeasonCode(std::string_view seasonCode) noexcept;
    [[nodiscard]] static bool IsSafeDisplayText(std::string_view text) noexcept;

private:
    bool m_featureEnabled = false;
    bool m_hideMyEquipment = false;
    bool m_modalOpen = false;
    bool m_hiddenByTarget = false;
    bool m_focusRestored = false;
    bool m_requestInFlight = false;
    std::int64_t m_lastRequestMs = -kInspectRateLimitMs;

    std::string m_statusMessageEn;
    std::string m_statusMessageVi;
    std::optional<InspectedCharacterHeader> m_character;
    std::vector<InspectedItemSlot> m_slots;
    InspectFetchFn m_fetcher;
    PrivacyUpdateFn m_privacyUpdater;
};

[[nodiscard]] EquipmentInspectWindow& GlobalEquipmentInspectWindow();
} // namespace UI::QoL
