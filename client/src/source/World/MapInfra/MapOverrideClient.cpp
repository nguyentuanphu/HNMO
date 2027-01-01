// <copyright file="MapOverrideClient.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "World/MapInfra/MapOverrideClient.h"

#include "json.hpp"

#include <openssl/sha.h>

#include <algorithm>
#include <cctype>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>

namespace World::MapInfra
{
namespace
{
using nlohmann::json;

std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
    {
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    }
    return out;
}

bool IsFiniteFloat(float v) noexcept
{
    return std::isfinite(v);
}

bool IsValidHexSha256(std::string_view s) noexcept
{
    if (s.size() != 64)
    {
        return false;
    }
    return std::all_of(s.begin(), s.end(), [](unsigned char ch) {
        return (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f');
    });
}

bool IsSafeInstanceRef(std::string_view ref) noexcept
{
    if (ref.empty() || ref.size() > 64)
    {
        return false;
    }
    const std::string lower = ToLowerAscii(ref);
    if (lower.find("http://") != std::string::npos || lower.find("https://") != std::string::npos ||
        lower.find(".bmd") != std::string::npos || lower.find(".obj") != std::string::npos ||
        lower.find(".att") != std::string::npos || lower.find(".pak") != std::string::npos ||
        lower.find('/') != std::string::npos || lower.find('\\') != std::string::npos)
    {
        return false;
    }
    return std::all_of(ref.begin(), ref.end(), [](unsigned char ch) {
        return (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') ||
               (ch >= '0' && ch <= '9') || ch == '_' || ch == '-';
    });
}

bool ReadFloat3(const json& obj, std::array<float, 3>& out) noexcept
{
    if (!obj.is_object() || !obj.contains("x") || !obj.contains("y") || !obj.contains("z") ||
        !obj["x"].is_number() || !obj["y"].is_number() || !obj["z"].is_number())
    {
        return false;
    }
    out[0] = obj["x"].get<float>();
    out[1] = obj["y"].get<float>();
    out[2] = obj["z"].get<float>();
    return IsFiniteFloat(out[0]) && IsFiniteFloat(out[1]) && IsFiniteFloat(out[2]);
}

bool IsAllowedObjectId(int objectId, std::string_view seasonCode, std::span<const int> allowlist) noexcept
{
    if (objectId < 0)
    {
        return false;
    }
    if (!allowlist.empty())
    {
        return std::find(allowlist.begin(), allowlist.end(), objectId) != allowlist.end();
    }
    if (IsClassicSeasonCode(seasonCode) && objectId > 160)
    {
        return false;
    }
    return true;
}

MapOverrideLoadResult RejectAndRevert(
    MapOverrideClient& client,
    int mapId,
    std::string_view code,
    bool hadActiveBefore)
{
    client.RevertMapToVanilla(mapId);
    return {false, hadActiveBefore, mapId, 0, std::string(code)};
}
} // namespace

bool IsClassicSeasonCode(std::string_view seasonCode) noexcept
{
    const std::string lower = ToLowerAscii(seasonCode);
    return lower == "classic" || lower == "0.97d" || lower == "classic-0.97d";
}

std::string ComputeLowerHexSha256(std::string_view bytes)
{
    unsigned char digest[SHA256_DIGEST_LENGTH]{};
    SHA256(reinterpret_cast<const unsigned char*>(bytes.data()), bytes.size(), digest);

    static constexpr char kHex[] = "0123456789abcdef";
    std::string hex;
    hex.resize(SHA256_DIGEST_LENGTH * 2);
    for (std::size_t i = 0; i < SHA256_DIGEST_LENGTH; ++i)
    {
        hex[i * 2] = kHex[(digest[i] >> 4) & 0xF];
        hex[i * 2 + 1] = kHex[digest[i] & 0xF];
    }
    return hex;
}

std::optional<std::array<float, 3>> ParseStrictHexColorRgb(std::string_view hex)
{
    if (hex.size() != 7 || hex[0] != '#')
    {
        return std::nullopt;
    }
    auto parseByte = [&](std::size_t offset, float& out) -> bool {
        auto hexVal = [](char c) -> int {
            if (c >= '0' && c <= '9')
                return c - '0';
            if (c >= 'a' && c <= 'f')
                return 10 + (c - 'a');
            if (c >= 'A' && c <= 'F')
                return 10 + (c - 'A');
            return -1;
        };
        const int hi = hexVal(hex[offset]);
        const int lo = hexVal(hex[offset + 1]);
        if (hi < 0 || lo < 0)
        {
            return false;
        }
        out = static_cast<float>((hi << 4) | lo) / 255.0f;
        return true;
    };

    std::array<float, 3> rgb{0.0f, 0.0f, 0.0f};
    if (!parseByte(1, rgb[0]) || !parseByte(3, rgb[1]) || !parseByte(5, rgb[2]))
    {
        return std::nullopt;
    }
    return rgb;
}

std::optional<TileOverrideFlag> ParseTileOverrideFlag(std::string_view flagText)
{
    if (flagText == "restore_vanilla")
        return TileOverrideFlag::RestoreVanilla;
    if (flagText == "safezone")
        return TileOverrideFlag::Safezone;
    if (flagText == "pk_free")
        return TileOverrideFlag::PkFree;
    if (flagText == "wall_blocked")
        return TileOverrideFlag::WallBlocked;
    return std::nullopt;
}

std::optional<ObjectOverrideOp> ParseObjectOverrideOp(std::string_view opText)
{
    if (opText == "hide")
        return ObjectOverrideOp::Hide;
    if (opText == "swap")
        return ObjectOverrideOp::Swap;
    if (opText == "place")
        return ObjectOverrideOp::Place;
    return std::nullopt;
}

bool MapOverrideClient::ShouldFetchForAnnouncement(
    const MapAnnouncement& announcement,
    std::string_view seasonCode) const
{
    if (!announcement.enabled || announcement.mapId < 0 || announcement.revision <= 0)
    {
        return false;
    }
    if (announcement.byteSize == 0 || announcement.byteSize > kMaxMapOverrideBytes)
    {
        return false;
    }
    if (IsClassicSeasonCode(seasonCode) && announcement.mapId > kMaxClassicMapId)
    {
        return false;
    }
    const VerifiedMapOverride* active = FindActiveOverride(announcement.mapId);
    if (active != nullptr && active->revision == announcement.revision &&
        (announcement.expectedSha256.empty() || active->sha256 == ToLowerAscii(announcement.expectedSha256)))
    {
        return false;
    }
    return true;
}

MapOverrideLoadResult MapOverrideClient::LoadVerifiedOverrideJson(
    std::string_view jsonText,
    const MapAnnouncement& announcement,
    std::string_view seasonCode,
    std::span<const int> allowedObjectIdsForMap,
    bool verifyRawSha256)
{
    const bool hadActive = HasActiveOverride(announcement.mapId);

    if (jsonText.empty() || jsonText.size() > kMaxMapOverrideBytes)
    {
        return RejectAndRevert(*this, announcement.mapId, "payload_size_exceeded", hadActive);
    }

    if (!announcement.enabled)
    {
        RevertMapToVanilla(announcement.mapId);
        return {true, hadActive, announcement.mapId, 0, "disabled_reverted_to_vanilla"};
    }

    const std::string actualSha256 = ComputeLowerHexSha256(jsonText);
    if (verifyRawSha256 && !announcement.expectedSha256.empty())
    {
        const std::string expectedLower = ToLowerAscii(announcement.expectedSha256);
        if (!IsValidHexSha256(expectedLower) || actualSha256 != expectedLower)
        {
            return RejectAndRevert(*this, announcement.mapId, "sha256_mismatch", hadActive);
        }
    }

    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        return RejectAndRevert(*this, announcement.mapId, "invalid_json", hadActive);
    }

    if (parsed.contains("enabled") && parsed["enabled"].is_boolean() && !parsed["enabled"].get<bool>())
    {
        RevertMapToVanilla(announcement.mapId);
        return {true, hadActive, announcement.mapId, 0, "disabled_reverted_to_vanilla"};
    }

    const json& payload = (parsed.contains("payload") && parsed["payload"].is_object()) ? parsed["payload"] : parsed;

    if (!payload.contains("mapId") || !payload["mapId"].is_number_integer() ||
        !payload.contains("revision") || !payload["revision"].is_number_integer())
    {
        return RejectAndRevert(*this, announcement.mapId, "missing_map_or_revision", hadActive);
    }

    const int mapId = payload["mapId"].get<int>();
    const int revision = payload["revision"].get<int>();
    if (mapId != announcement.mapId || mapId < 0 || revision <= 0 || revision < announcement.revision)
    {
        return RejectAndRevert(*this, announcement.mapId, "announcement_mismatch", hadActive);
    }

    const std::string payloadSeason = payload.contains("seasonCode") && payload["seasonCode"].is_string()
                                          ? payload["seasonCode"].get<std::string>()
                                          : std::string(seasonCode);

    if ((IsClassicSeasonCode(seasonCode) || IsClassicSeasonCode(payloadSeason)) && mapId > kMaxClassicMapId)
    {
        return RejectAndRevert(*this, mapId, "classic_map_bounds_exceeded", hadActive);
    }

    VerifiedMapOverride nextOverride;
    nextOverride.mapId = mapId;
    nextOverride.revision = revision;
    nextOverride.seasonCode = payloadSeason;
    nextOverride.sha256 = actualSha256;

    if (payload.contains("tileOverrides"))
    {
        if (!payload["tileOverrides"].is_array() || payload["tileOverrides"].size() > kMaxTileOpsPerMap)
        {
            return RejectAndRevert(*this, mapId, "tile_overrides_invalid_or_excessive", hadActive);
        }

        for (const auto& tileJson : payload["tileOverrides"])
        {
            if (!tileJson.is_object() ||
                !tileJson.contains("x1") || !tileJson["x1"].is_number_integer() ||
                !tileJson.contains("y1") || !tileJson["y1"].is_number_integer() ||
                !tileJson.contains("x2") || !tileJson["x2"].is_number_integer() ||
                !tileJson.contains("y2") || !tileJson["y2"].is_number_integer() ||
                !tileJson.contains("flag") || !tileJson["flag"].is_string())
            {
                return RejectAndRevert(*this, mapId, "tile_override_malformed", hadActive);
            }

            TileOverrideRect rect;
            rect.x1 = tileJson["x1"].get<int>();
            rect.y1 = tileJson["y1"].get<int>();
            rect.x2 = tileJson["x2"].get<int>();
            rect.y2 = tileJson["y2"].get<int>();
            if (rect.x1 < 0 || rect.y1 < 0 || rect.x2 >= kTerrainGridDimension ||
                rect.y2 >= kTerrainGridDimension || rect.x1 > rect.x2 || rect.y1 > rect.y2)
            {
                return RejectAndRevert(*this, mapId, "tile_coords_out_of_bounds", hadActive);
            }

            const auto flag = ParseTileOverrideFlag(tileJson["flag"].get<std::string>());
            if (!flag.has_value())
            {
                return RejectAndRevert(*this, mapId, "unknown_tile_flag", hadActive);
            }
            rect.flag = *flag;
            if (tileJson.contains("borderOnly"))
            {
                if (!tileJson["borderOnly"].is_boolean())
                {
                    return RejectAndRevert(*this, mapId, "invalid_border_only", hadActive);
                }
                rect.borderOnly = tileJson["borderOnly"].get<bool>();
            }
            nextOverride.tileOverrides.push_back(rect);
        }
    }

    if (payload.contains("objectOverrides"))
    {
        if (!payload["objectOverrides"].is_array() || payload["objectOverrides"].size() > kMaxObjectOpsPerMap)
        {
            return RejectAndRevert(*this, mapId, "object_overrides_invalid_or_excessive", hadActive);
        }

        for (const auto& objJson : payload["objectOverrides"])
        {
            if (!objJson.is_object() ||
                !objJson.contains("op") || !objJson["op"].is_string() ||
                !objJson.contains("instanceRef") || !objJson["instanceRef"].is_string() ||
                !objJson.contains("objectId") || !objJson["objectId"].is_number_integer())
            {
                return RejectAndRevert(*this, mapId, "object_override_malformed", hadActive);
            }

            const auto op = ParseObjectOverrideOp(objJson["op"].get<std::string>());
            if (!op.has_value())
            {
                return RejectAndRevert(*this, mapId, "unknown_object_op", hadActive);
            }

            ObjectOverrideEntry entry;
            entry.op = *op;
            entry.instanceRef = objJson["instanceRef"].get<std::string>();
            entry.objectId = objJson["objectId"].get<int>();

            if (!IsSafeInstanceRef(entry.instanceRef) ||
                !IsAllowedObjectId(entry.objectId, payloadSeason, allowedObjectIdsForMap))
            {
                return RejectAndRevert(*this, mapId, "disallowed_object_or_ref", hadActive);
            }

            if (entry.op == ObjectOverrideOp::Place || objJson.contains("position"))
            {
                if (!objJson.contains("position") || !ReadFloat3(objJson["position"], entry.position))
                {
                    return RejectAndRevert(*this, mapId, "invalid_object_position", hadActive);
                }
                if (entry.position[0] < 0.0f || entry.position[0] > kMaxWorldCoordXY ||
                    entry.position[1] < 0.0f || entry.position[1] > kMaxWorldCoordXY ||
                    entry.position[2] < kMinWorldCoordZ || entry.position[2] > kMaxWorldCoordZ)
                {
                    return RejectAndRevert(*this, mapId, "object_position_out_of_bounds", hadActive);
                }
            }

            if (objJson.contains("rotation"))
            {
                if (!ReadFloat3(objJson["rotation"], entry.rotation))
                {
                    return RejectAndRevert(*this, mapId, "invalid_object_rotation", hadActive);
                }
                for (float deg : entry.rotation)
                {
                    if (deg < kMinRotationDeg || deg > kMaxRotationDeg)
                    {
                        return RejectAndRevert(*this, mapId, "object_rotation_out_of_bounds", hadActive);
                    }
                }
            }

            if (objJson.contains("scale"))
            {
                if (!objJson["scale"].is_number())
                {
                    return RejectAndRevert(*this, mapId, "invalid_object_scale", hadActive);
                }
                entry.scale = objJson["scale"].get<float>();
                if (!IsFiniteFloat(entry.scale) || entry.scale < kMinObjectScale || entry.scale > kMaxObjectScale)
                {
                    return RejectAndRevert(*this, mapId, "object_scale_out_of_bounds", hadActive);
                }
            }

            if (objJson.contains("tintRgb") && !objJson["tintRgb"].is_null())
            {
                if (!objJson["tintRgb"].is_string())
                {
                    return RejectAndRevert(*this, mapId, "invalid_object_tint", hadActive);
                }
                const auto parsedTint = ParseStrictHexColorRgb(objJson["tintRgb"].get<std::string>());
                if (!parsedTint.has_value())
                {
                    return RejectAndRevert(*this, mapId, "invalid_object_tint_hex", hadActive);
                }
                entry.tintRgb = *parsedTint;
            }

            nextOverride.objectOverrides.push_back(std::move(entry));
        }
    }

    auto existing = std::find_if(m_activeOverrides.begin(), m_activeOverrides.end(),
                                 [mapId](const VerifiedMapOverride& item) { return item.mapId == mapId; });
    if (existing != m_activeOverrides.end())
    {
        *existing = std::move(nextOverride);
    }
    else
    {
        m_activeOverrides.push_back(std::move(nextOverride));
    }

    return {true, false, mapId, revision, ""};
}

void MapOverrideClient::RevertMapToVanilla(int mapId)
{
    m_activeOverrides.erase(
        std::remove_if(m_activeOverrides.begin(), m_activeOverrides.end(),
                       [mapId](const VerifiedMapOverride& item) { return item.mapId == mapId; }),
        m_activeOverrides.end());
}

void MapOverrideClient::ClearAll()
{
    m_activeOverrides.clear();
    m_snapshotMapId = -1;
    m_vanillaSnapshot.clear();
}

const VerifiedMapOverride* MapOverrideClient::FindActiveOverride(int mapId) const
{
    for (const auto& item : m_activeOverrides)
    {
        if (item.mapId == mapId)
        {
            return &item;
        }
    }
    return nullptr;
}

bool MapOverrideClient::HasActiveOverride(int mapId) const
{
    return FindActiveOverride(mapId) != nullptr;
}

void MapOverrideClient::SnapshotVanillaAndApplyTerrain(
    int mapId,
    std::span<std::uint16_t> terrainWallGrid) const
{
    if (terrainWallGrid.size() < kTerrainGridCellCount)
    {
        return;
    }

    m_snapshotMapId = mapId;
    m_vanillaSnapshot.assign(terrainWallGrid.begin(), terrainWallGrid.begin() + kTerrainGridCellCount);
    ApplyTileOverridesToGrid(FindActiveOverride(mapId), terrainWallGrid, m_vanillaSnapshot);
}

void MapOverrideClient::ApplyTileOverridesToGrid(
    const VerifiedMapOverride* activeOverride,
    std::span<std::uint16_t> terrainWallGrid,
    std::span<const std::uint16_t> vanillaSnapshot)
{
    if (terrainWallGrid.size() < kTerrainGridCellCount || vanillaSnapshot.size() < kTerrainGridCellCount)
    {
        return;
    }

    std::copy_n(vanillaSnapshot.begin(), kTerrainGridCellCount, terrainWallGrid.begin());
    if (activeOverride == nullptr)
    {
        return;
    }

    for (const TileOverrideRect& rect : activeOverride->tileOverrides)
    {
        for (int y = rect.y1; y <= rect.y2; ++y)
        {
            for (int x = rect.x1; x <= rect.x2; ++x)
            {
                if (rect.borderOnly && x != rect.x1 && x != rect.x2 && y != rect.y1 && y != rect.y2)
                {
                    continue;
                }

                const std::size_t idx = static_cast<std::size_t>(y) * kTerrainGridDimension + static_cast<std::size_t>(x);
                std::uint16_t& cell = terrainWallGrid[idx];
                switch (rect.flag)
                {
                case TileOverrideFlag::RestoreVanilla:
                    cell = vanillaSnapshot[idx];
                    break;
                case TileOverrideFlag::Safezone:
                    cell = static_cast<std::uint16_t>((cell | kTileSafezoneBit) & ~kTileNoAttackZoneBit);
                    break;
                case TileOverrideFlag::PkFree:
                    cell = static_cast<std::uint16_t>(cell & ~(kTileSafezoneBit | kTileNoAttackZoneBit));
                    break;
                case TileOverrideFlag::WallBlocked:
                    cell = static_cast<std::uint16_t>((cell | kTileNoMoveBit) & ~kTileSafezoneBit);
                    break;
                }
            }
        }
    }
}

ResolvedObjectVisual MapOverrideClient::ResolveWorldObject(
    int mapId,
    std::string_view instanceRef,
    int originalObjectId,
    std::array<float, 3> originalPos,
    std::array<float, 3> originalRot,
    float originalScale,
    bool officePcCompatMode) const
{
    ResolvedObjectVisual result{false, originalObjectId, originalPos, originalRot, originalScale, std::nullopt};
    const VerifiedMapOverride* active = FindActiveOverride(mapId);
    if (active == nullptr)
    {
        return result;
    }

    for (const ObjectOverrideEntry& entry : active->objectOverrides)
    {
        if (entry.op == ObjectOverrideOp::Place || entry.instanceRef != instanceRef)
        {
            continue;
        }

        if (entry.op == ObjectOverrideOp::Hide)
        {
            result.hidden = true;
            return result;
        }

        if (entry.op == ObjectOverrideOp::Swap)
        {
            result.effectiveObjectId = entry.objectId;
            if (entry.scale > 0.0f)
            {
                result.scale = entry.scale;
            }
            if (!officePcCompatMode && entry.tintRgb.has_value())
            {
                result.tintRgb = entry.tintRgb;
            }
            return result;
        }
    }

    return result;
}

std::vector<ResolvedObjectVisual> MapOverrideClient::GetPlacedObjects(
    int mapId,
    bool officePcCompatMode) const
{
    std::vector<ResolvedObjectVisual> placed;
    const VerifiedMapOverride* active = FindActiveOverride(mapId);
    if (active == nullptr)
    {
        return placed;
    }

    for (const ObjectOverrideEntry& entry : active->objectOverrides)
    {
        if (entry.op != ObjectOverrideOp::Place)
        {
            continue;
        }
        ResolvedObjectVisual visual;
        visual.hidden = false;
        visual.effectiveObjectId = entry.objectId;
        visual.position = entry.position;
        visual.rotation = entry.rotation;
        visual.scale = entry.scale;
        if (!officePcCompatMode)
        {
            visual.tintRgb = entry.tintRgb;
        }
        placed.push_back(visual);
    }

    return placed;
}

bool MapOverrideClient::IsFetchBackedOff(std::int64_t nowMs) const noexcept
{
    return m_backoffUntilMs > 0 && nowMs < m_backoffUntilMs;
}

MapOverrideLoadResult MapOverrideClient::FetchAndApplyForMap(
    int mapId,
    std::string_view seasonCode,
    const std::optional<MapAnnouncement>& announcement,
    std::string_view serverKey,
    std::int64_t nowMs)
{
    constexpr std::int64_t kFailureBackoffMs = 120000; // 2 minutes backoff when portal does not answer.
    const std::int64_t currentMs = nowMs >= 0
        ? nowMs
        : std::chrono::duration_cast<std::chrono::milliseconds>(
              std::chrono::steady_clock::now().time_since_epoch()).count();

    // Clear all cached overrides when switching servers or seasons so nothing leaks across realms.
    const std::string lowerSeason = ToLowerAscii(seasonCode);
    const std::string nextServer(serverKey);
    if ((!m_activeSeasonKey.empty() && m_activeSeasonKey != lowerSeason) ||
        (!m_activeServerKey.empty() && m_activeServerKey != nextServer))
    {
        ClearAll();
        m_backoffUntilMs = 0;
    }
    m_activeSeasonKey = lowerSeason;
    m_activeServerKey = nextServer;

    MapOverrideLoadResult out;
    out.mapId = mapId;

    if (announcement.has_value())
    {
        if (!announcement->enabled)
        {
            RevertMapToVanilla(mapId);
            out.revertedToVanilla = true;
            return out;
        }
        if (!ShouldFetchForAnnouncement(*announcement, seasonCode))
        {
            out.accepted = HasActiveOverride(mapId);
            out.revision = announcement->revision;
            return out;
        }
    }

    if (!m_fetcher)
    {
        out.errorCode = "no_fetcher";
        return out;
    }

    if (!announcement.has_value() && IsFetchBackedOff(currentMs))
    {
        RevertMapToVanilla(mapId);
        out.revertedToVanilla = true;
        out.errorCode = "fetch_backoff";
        return out;
    }

    const std::string raw = m_fetcher(mapId, seasonCode);
    if (raw.empty())
    {
        m_backoffUntilMs = currentMs + kFailureBackoffMs;
        RevertMapToVanilla(mapId);
        out.revertedToVanilla = true;
        out.errorCode = "fetch_empty";
        return out;
    }
    m_backoffUntilMs = 0;

    if (raw.size() > kMaxMapOverrideBytes)
    {
        RevertMapToVanilla(mapId);
        out.revertedToVanilla = true;
        out.errorCode = "payload_too_large";
        return out;
    }

    const json probe = json::parse(raw.begin(), raw.end(), nullptr, false);
    if (probe.is_discarded() || !probe.is_object())
    {
        RevertMapToVanilla(mapId);
        out.revertedToVanilla = true;
        out.errorCode = "invalid_json";
        return out;
    }

    const bool isEnabled = !probe.contains("enabled") || !probe["enabled"].is_boolean() || probe["enabled"].get<bool>();
    const bool isVanilla = probe.contains("isVanilla") && probe["isVanilla"].is_boolean() && probe["isVanilla"].get<bool>();
    if (!isEnabled || isVanilla)
    {
        RevertMapToVanilla(mapId);
        out.revertedToVanilla = true;
        out.errorCode = "feature_disabled";
        return out;
    }

    // Trust boundary: the server (MapOverridePackStore) already verifies the pack signature
    // before serving /portal/maps/{id}/override.json over the player's own connection.
    // The client still enforces hard size, tile, and object bounds here; without a separate
    // server announcement, expectedSha256 is computed locally rather than treated as proof.
    MapAnnouncement effective;
    if (announcement.has_value())
    {
        effective = *announcement;
    }
    else
    {
        effective.mapId = mapId;
        effective.revision = probe.contains("revision") && probe["revision"].is_number_integer()
            ? probe["revision"].get<int>()
            : 1;
        effective.expectedSha256 = ComputeLowerHexSha256(raw);
        effective.byteSize = raw.size();
        effective.enabled = true;
    }

    return LoadVerifiedOverrideJson(raw, effective, seasonCode, {}, announcement.has_value());
}

void MapOverrideClient::FormatWorldObjectRef(int index, char* buffer, std::size_t bufferSize) noexcept
{
    if (buffer == nullptr || bufferSize == 0)
    {
        return;
    }
    const int safeIndex = std::max(0, index);
    std::snprintf(buffer, bufferSize, "obj_%06d", safeIndex);
}

MapOverrideClient& GlobalMapOverrideClient()
{
    static MapOverrideClient instance;
    return instance;
}
} // namespace World::MapInfra
