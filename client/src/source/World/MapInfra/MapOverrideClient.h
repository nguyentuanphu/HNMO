// <copyright file="MapOverrideClient.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <array>
#include <cstdint>
#include <functional>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace World::MapInfra
{
/// Hard UTF-8 cap per map-override.json response (32 KB), shared with Hub/Server contracts.
inline constexpr std::size_t kMaxMapOverrideBytes = 32768;
inline constexpr int kTerrainGridDimension = 256;
inline constexpr std::size_t kTerrainGridCellCount = 256U * 256U;
inline constexpr int kMaxClassicMapId = 16;
inline constexpr std::size_t kMaxTileOpsPerMap = 256;
inline constexpr std::size_t kMaxObjectOpsPerMap = 128;

inline constexpr float kMaxWorldCoordXY = 25600.0f;
inline constexpr float kMinWorldCoordZ = -2000.0f;
inline constexpr float kMaxWorldCoordZ = 4000.0f;
inline constexpr float kMinRotationDeg = -360.0f;
inline constexpr float kMaxRotationDeg = 360.0f;
inline constexpr float kMinObjectScale = 0.25f;
inline constexpr float kMaxObjectScale = 4.0f;

// Mirrors TerrainWall bitmasks in Core/Globals/_define.h without pulling Win32 headers.
inline constexpr std::uint16_t kTileSafezoneBit = 0x0001;
inline constexpr std::uint16_t kTileNoMoveBit = 0x0004;
inline constexpr std::uint16_t kTileNoAttackZoneBit = 0x0100;

enum class TileOverrideFlag : std::uint8_t
{
    RestoreVanilla,
    Safezone,
    PkFree,
    WallBlocked,
};

enum class ObjectOverrideOp : std::uint8_t
{
    Hide,
    Swap,
    Place,
};

struct MapAnnouncement
{
    int mapId = -1;
    int revision = 0;
    std::string expectedSha256;
    std::size_t byteSize = 0;
    bool enabled = false;
};

struct TileOverrideRect
{
    int x1 = 0;
    int y1 = 0;
    int x2 = 0;
    int y2 = 0;
    TileOverrideFlag flag = TileOverrideFlag::RestoreVanilla;
    bool borderOnly = false;
};

struct ObjectOverrideEntry
{
    ObjectOverrideOp op = ObjectOverrideOp::Hide;
    std::string instanceRef;
    int objectId = 0;
    std::array<float, 3> position{0.0f, 0.0f, 0.0f};
    std::array<float, 3> rotation{0.0f, 0.0f, 0.0f};
    float scale = 1.0f;
    std::optional<std::array<float, 3>> tintRgb;
};

struct VerifiedMapOverride
{
    int mapId = -1;
    int revision = 0;
    std::string seasonCode;
    std::string sha256;
    std::vector<TileOverrideRect> tileOverrides;
    std::vector<ObjectOverrideEntry> objectOverrides;
};

struct MapOverrideLoadResult
{
    bool accepted = false;
    bool revertedToVanilla = false;
    int mapId = -1;
    int revision = 0;
    std::string errorCode;
};

struct ResolvedObjectVisual
{
    bool hidden = false;
    int effectiveObjectId = 0;
    std::array<float, 3> position{0.0f, 0.0f, 0.0f};
    std::array<float, 3> rotation{0.0f, 0.0f, 0.0f};
    float scale = 1.0f;
    std::optional<std::array<float, 3>> tintRgb;
};

/**
 * Lightweight, editor-free desktop renderer consumer for server-verified map-override.json packs.
 * Enforces hard size limits, SHA-256 verification, Classic 0.97d bounds, and fail-closed vanilla fallback.
 */
class MapOverrideClient
{
public:
    /// Injectable HTTP fetcher returning raw map-override.json body (empty on error/timeout).
    using OverrideFetchFn = std::function<std::string(int mapId, std::string_view seasonCode)>;
    void SetOverrideFetcher(OverrideFetchFn fetcher) { m_fetcher = std::move(fetcher); }

    /// Fetches, verifies, and applies map-override.json for a map (no polling; reverts on enabled:false or error).
    MapOverrideLoadResult FetchAndApplyForMap(
        int mapId,
        std::string_view seasonCode,
        const std::optional<MapAnnouncement>& announcement = std::nullopt,
        std::string_view serverKey = {},
        std::int64_t nowMs = -1);

    /// Returns true if fetches are currently backed off due to a recent unreachable endpoint.
    [[nodiscard]] bool IsFetchBackedOff(std::int64_t nowMs) const noexcept;

    /// Returns true only when an EnterMap / Hot-Reload announcement should trigger a single fetch (no polling).
    [[nodiscard]] bool ShouldFetchForAnnouncement(
        const MapAnnouncement& announcement,
        std::string_view seasonCode) const;

    /// Parses and validates server-verified override JSON; reverts that map to vanilla fail-closed on any violation.
    MapOverrideLoadResult LoadVerifiedOverrideJson(
        std::string_view jsonText,
        const MapAnnouncement& announcement,
        std::string_view seasonCode,
        std::span<const int> allowedObjectIdsForMap = {},
        bool verifyRawSha256 = true);

    void RevertMapToVanilla(int mapId);
    void ClearAll();

    [[nodiscard]] const VerifiedMapOverride* FindActiveOverride(int mapId) const;
    [[nodiscard]] bool HasActiveOverride(int mapId) const;

    /// Snapshots baseline vanilla terrain walls for the loaded map and applies active tile overrides.
    void SnapshotVanillaAndApplyTerrain(
        int mapId,
        std::span<std::uint16_t> terrainWallGrid) const;

    /// Reapplies active tile overrides against a caller-supplied vanilla baseline snapshot.
    static void ApplyTileOverridesToGrid(
        const VerifiedMapOverride* activeOverride,
        std::span<std::uint16_t> terrainWallGrid,
        std::span<const std::uint16_t> vanillaSnapshot);

    /// Evaluates hide/swap overrides for an EncTerrain*.obj object, stripping optional tint in Office Compat mode.
    [[nodiscard]] ResolvedObjectVisual ResolveWorldObject(
        int mapId,
        std::string_view instanceRef,
        int originalObjectId,
        std::array<float, 3> originalPos,
        std::array<float, 3> originalRot,
        float originalScale,
        bool officePcCompatMode) const;

    /// Returns verified extra objects to spawn for a map after world objects load.
    [[nodiscard]] std::vector<ResolvedObjectVisual> GetPlacedObjects(
        int mapId,
        bool officePcCompatMode) const;

    static void FormatWorldObjectRef(int index, char* buffer, std::size_t bufferSize) noexcept;

private:
    std::vector<VerifiedMapOverride> m_activeOverrides;
    OverrideFetchFn m_fetcher;
    std::string m_activeSeasonKey;
    std::string m_activeServerKey;
    std::int64_t m_backoffUntilMs = 0;
    mutable int m_snapshotMapId = -1;
    mutable std::vector<std::uint16_t> m_vanillaSnapshot;
};

[[nodiscard]] MapOverrideClient& GlobalMapOverrideClient();

[[nodiscard]] std::string ComputeLowerHexSha256(std::string_view bytes);
[[nodiscard]] std::optional<std::array<float, 3>> ParseStrictHexColorRgb(std::string_view hex);
[[nodiscard]] std::optional<TileOverrideFlag> ParseTileOverrideFlag(std::string_view flagText);
[[nodiscard]] std::optional<ObjectOverrideOp> ParseObjectOverrideOp(std::string_view opText);
[[nodiscard]] bool IsClassicSeasonCode(std::string_view seasonCode) noexcept;
} // namespace World::MapInfra
