// <copyright file="test_map_and_custom.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "doctest.h"

#include "Render/Look/CustomVisualsClient.h"
#include "World/MapInfra/MapOverrideClient.h"

#include <chrono>
#include <string>
#include <thread>
#include <vector>

using namespace Render::Look;
using namespace World::MapInfra;

namespace
{
std::string MakeSampleMapOverrideJson(int mapId = 0, int revision = 7, std::string_view season = "s6.3")
{
    return std::string(R"({
      "mapId": )") + std::to_string(mapId) + R"(,
      "revision": )" + std::to_string(revision) + R"(,
      "seasonCode": ")" + std::string(season) + R"(",
      "tileOverrides": [
        { "x1": 124, "y1": 124, "x2": 126, "y2": 126, "flag": "pk_free" },
        { "x1": 122, "y1": 122, "x2": 128, "y2": 128, "flag": "safezone", "borderOnly": true },
        { "x1": 10, "y1": 10, "x2": 11, "y2": 11, "flag": "wall_blocked" }
      ],
      "objectOverrides": [
        { "op": "hide", "instanceRef": "obj_000142", "objectId": 24 },
        { "op": "swap", "instanceRef": "obj_000143", "objectId": 32, "scale": 1.5, "tintRgb": "#FF8040" },
        {
          "op": "place",
          "instanceRef": "custom_000001",
          "objectId": 108,
          "position": { "x": 12900, "y": 12900, "z": 120 },
          "rotation": { "x": 0, "y": 0, "z": 45 },
          "scale": 1.25,
          "tintRgb": "#FF6A1A"
        }
      ]
    })";
}
} // namespace

TEST_CASE("MapOverrideClient honors zero-polling announcement cache and SHA-256 verification")
{
    MapOverrideClient client;
    const std::string json = MakeSampleMapOverrideJson(0, 7, "s6.3");
    const std::string sha = ComputeLowerHexSha256(json);

    const MapAnnouncement announce{0, 7, sha, json.size(), true};
    CHECK(client.ShouldFetchForAnnouncement(announce, "s6.3"));

    const std::vector<int> allowedObjs{24, 32, 108};
    const auto loadRes = client.LoadVerifiedOverrideJson(json, announce, "s6.3", allowedObjs, true);
    CHECK(loadRes.accepted);
    CHECK_FALSE(loadRes.revertedToVanilla);
    CHECK(client.HasActiveOverride(0));

    // Zero polling / ETag 304 cache hit: matching revision + sha256 does not re-fetch.
    CHECK_FALSE(client.ShouldFetchForAnnouncement(announce, "s6.3"));

    // Bump revision -> fetches again.
    CHECK(client.ShouldFetchForAnnouncement({0, 8, sha, json.size(), true}, "s6.3"));
}

TEST_CASE("MapOverrideClient rejects tamper, >32KB payloads, and disabled flags fail-closed back to vanilla")
{
    MapOverrideClient client;
    const std::string validJson = MakeSampleMapOverrideJson(0, 7, "s6.3");
    const std::string validSha = ComputeLowerHexSha256(validJson);
    const std::vector<int> allowedObjs{24, 32, 108};

    CHECK(client.LoadVerifiedOverrideJson(validJson, {0, 7, validSha, validJson.size(), true}, "s6.3", allowedObjs, true).accepted);

    // 1-byte tamper breaks SHA-256 and auto-reverts active map to vanilla.
    std::string tampered = validJson;
    tampered.back() = ' ';
    const auto tamperRes = client.LoadVerifiedOverrideJson(tampered, {0, 7, validSha, tampered.size(), true}, "s6.3", allowedObjs, true);
    CHECK_FALSE(tamperRes.accepted);
    CHECK(tamperRes.revertedToVanilla);
    CHECK(tamperRes.errorCode == "sha256_mismatch");
    CHECK_FALSE(client.HasActiveOverride(0));

    // Re-load valid, then exceed 32 KB limit -> rejected and reverted fail-closed.
    CHECK(client.LoadVerifiedOverrideJson(validJson, {0, 7, validSha, validJson.size(), true}, "s6.3", allowedObjs, true).accepted);
    const std::string oversized(kMaxMapOverrideBytes + 1, ' ');
    const auto oversizeRes = client.LoadVerifiedOverrideJson(oversized, {0, 8, "", oversized.size(), true}, "s6.3", allowedObjs, false);
    CHECK_FALSE(oversizeRes.accepted);
    CHECK(oversizeRes.revertedToVanilla);
    CHECK(oversizeRes.errorCode == "payload_size_exceeded");
    CHECK_FALSE(client.HasActiveOverride(0));
}

TEST_CASE("MapOverrideClient enforces Classic 0.97d bounds and numeric limits")
{
    MapOverrideClient client;
    const std::string map30Json = MakeSampleMapOverrideJson(30, 1, "classic");
    CHECK_FALSE(client.ShouldFetchForAnnouncement({30, 1, "", map30Json.size(), true}, "classic"));
    const auto classicMapRes = client.LoadVerifiedOverrideJson(
        map30Json, {30, 1, "", map30Json.size(), true}, "classic", {}, false);
    CHECK_FALSE(classicMapRes.accepted);
    CHECK(classicMapRes.errorCode == "classic_map_bounds_exceeded");

    // Out-of-bounds scale 9.0 (> 4.0) rejected.
    const std::string badScaleJson = R"({
      "mapId": 0, "revision": 2, "seasonCode": "s6.3",
      "objectOverrides": [
        { "op": "place", "instanceRef": "c1", "objectId": 108,
          "position": { "x": 1000, "y": 1000, "z": 100 }, "scale": 9.0 }
      ]
    })";
    const auto scaleRes = client.LoadVerifiedOverrideJson(
        badScaleJson, {0, 2, "", badScaleJson.size(), true}, "s6.3", {}, false);
    CHECK_FALSE(scaleRes.accepted);
    CHECK(scaleRes.errorCode == "object_scale_out_of_bounds");

    // Asset/URL path injection in instanceRef rejected.
    const std::string badRefJson = R"({
      "mapId": 0, "revision": 2, "seasonCode": "s6.3",
      "objectOverrides": [
        { "op": "hide", "instanceRef": "evil/Object.bmd", "objectId": 24 }
      ]
    })";
    CHECK_FALSE(client.LoadVerifiedOverrideJson(
        badRefJson, {0, 2, "", badRefJson.size(), true}, "s6.3", {}, false).accepted);
}

TEST_CASE("MapOverrideClient applies terrain attributes, hides/swaps/places objects, and honors Office Compat")
{
    MapOverrideClient client;
    const std::string json = MakeSampleMapOverrideJson(0, 7, "s6.3");
    const std::vector<int> allowedObjs{24, 32, 108};
    CHECK(client.LoadVerifiedOverrideJson(json, {0, 7, "", json.size(), true}, "s6.3", allowedObjs, false).accepted);

    std::vector<std::uint16_t> grid(kTerrainGridCellCount, kTileSafezoneBit);
    client.SnapshotVanillaAndApplyTerrain(0, grid);

    // Interior (125,125) was overridden to pk_free -> safezone bit cleared.
    CHECK((grid[125U * 256U + 125U] & kTileSafezoneBit) == 0);
    // Border (122,125) kept safezone bit via borderOnly safezone rect.
    CHECK((grid[125U * 256U + 122U] & kTileSafezoneBit) != 0);
    // Interior of borderOnly rect (123,123) untouched -> keeps vanilla safezone.
    CHECK((grid[123U * 256U + 123U] & kTileSafezoneBit) != 0);
    // (10,10) walled -> kTileNoMoveBit set, safezone cleared.
    CHECK((grid[10U * 256U + 10U] & kTileNoMoveBit) != 0);
    CHECK((grid[10U * 256U + 10U] & kTileSafezoneBit) == 0);

    // Revert back to vanilla cleanly restores (125,125) and (10,10).
    client.RevertMapToVanilla(0);
    std::vector<std::uint16_t> vanillaSnap(kTerrainGridCellCount, kTileSafezoneBit);
    MapOverrideClient::ApplyTileOverridesToGrid(client.FindActiveOverride(0), grid, vanillaSnap);
    CHECK((grid[125U * 256U + 125U] & kTileSafezoneBit) != 0);
    CHECK((grid[10U * 256U + 10U] & kTileNoMoveBit) == 0);

    // Reload and inspect objects under standard vs Office PC Compat mode.
    CHECK(client.LoadVerifiedOverrideJson(json, {0, 7, "", json.size(), true}, "s6.3", allowedObjs, false).accepted);
    char refBuf[24]{};
    MapOverrideClient::FormatWorldObjectRef(142, refBuf, sizeof(refBuf));
    CHECK(std::string(refBuf) == "obj_000142");

    const auto hiddenObj = client.ResolveWorldObject(0, "obj_000142", 24, {0, 0, 0}, {0, 0, 0}, 1.0f, false);
    CHECK(hiddenObj.hidden);

    const auto swappedStd = client.ResolveWorldObject(0, "obj_000143", 25, {10, 20, 0}, {0, 0, 0}, 1.0f, false);
    CHECK_FALSE(swappedStd.hidden);
    CHECK(swappedStd.effectiveObjectId == 32);
    CHECK(swappedStd.scale == doctest::Approx(1.5f));
    CHECK(swappedStd.tintRgb.has_value());

    const auto swappedOffice = client.ResolveWorldObject(0, "obj_000143", 25, {10, 20, 0}, {0, 0, 0}, 1.0f, true);
    CHECK_FALSE(swappedOffice.hidden);
    CHECK(swappedOffice.effectiveObjectId == 32);
    CHECK_FALSE(swappedOffice.tintRgb.has_value()); // Office Compat strips optional tint while keeping geometry.

    const auto placedOffice = client.GetPlacedObjects(0, true);
    REQUIRE(placedOffice.size() == 1);
    CHECK(placedOffice[0].effectiveObjectId == 108);
    CHECK_FALSE(placedOffice[0].tintRgb.has_value());
}

TEST_CASE("CustomVisualsClient enforces 5 KB slice cap, shader-tint Classic/PvP/Office rules")
{
    CustomVisualsClient custom;

    const std::string tintsJson = R"({
      "enabled": true,
      "presets": [
        {
          "itemGroup": 12,
          "itemNumber": 3,
          "minUpgradeLevel": 9,
          "baseTintRgb": "#3399FF",
          "emissiveRgb": "#66CCFF",
          "emissiveStrength": 0.9,
          "disableInPvpZones": true,
          "preservesRealStats": true,
          "mutatesItemSerialization": false,
          "label": { "en": "Frost Wing", "vi": "Cánh Băng" }
        }
      ]
    })";
    CHECK(custom.LoadTintsJson(tintsJson, "classic").accepted);

    const auto pveTint = custom.ResolveItemTint(12, 3, 13, false, false, false);
    CHECK(pveTint.active);
    CHECK(pveTint.emissiveStrength == doctest::Approx(0.9f));
    CHECK(pveTint.preservesRealStats);
    CHECK_FALSE(pveTint.mutatesItemSerialization);

    // PvP zone suppresses when disableInPvpZones == true.
    CHECK_FALSE(custom.ResolveItemTint(12, 3, 13, true, false, false).active);

    // Office Compat / 15fps skips emissive bloom cleanly.
    const auto officeTint = custom.ResolveItemTint(12, 3, 13, false, true, false);
    CHECK(officeTint.active);
    CHECK(officeTint.emissiveStrength == doctest::Approx(0.0f));

    // Classic 0.97d blocks 3rd wings (itemGroup 12, itemNumber >= 36).
    const std::string wing3Json = R"({
      "enabled": true,
      "presets": [{ "itemGroup": 12, "itemNumber": 36, "baseTintRgb": "#FF0000" }]
    })";
    const auto classicRes = custom.LoadTintsJson(wing3Json, "classic");
    CHECK_FALSE(classicRes.accepted);
    CHECK(classicRes.revertedToDefaults);
    CHECK(classicRes.errorCode == "classic_item_bounds_exceeded");

    // > 5,120 bytes slice cap rejected fail-closed.
    const std::string hugeSlice(kMaxClientCustomSliceBytes + 1, ' ');
    CHECK_FALSE(custom.LoadTintsJson(hugeSlice, "s6.3").accepted);
}

TEST_CASE("CustomVisualsClient handles weather auto-revert, balanced/Office throttling, and Classic bounds")
{
    CustomVisualsClient custom;
    const std::string weatherJson = R"({
      "enabled": true,
      "entries": [
        {
          "mapId": 0,
          "weatherMode": "festival_lanterns",
          "intensity": 0.8,
          "optionalTintRgb": "#FFAA33",
          "startUnixSeconds": 1000,
          "endUnixSeconds": 2000
        }
      ]
    })";
    CHECK(custom.LoadWeatherJson(weatherJson, "classic").accepted);

    const auto stdWeather = custom.ResolveWeatherForMap(0, 1500, false, false, false);
    CHECK(stdWeather.active);
    CHECK(stdWeather.mode == CustomWeatherMode::FestivalLanterns);
    CHECK(stdWeather.particleScale == doctest::Approx(1.0f));
    CHECK(stdWeather.tintRgb.has_value());

    // Low-spec/mobile halves particles.
    CHECK(custom.ResolveWeatherForMap(0, 1500, true, false, false).particleScale == doctest::Approx(0.5f));

    // Office Compat / 15fps skips FestivalLanterns & bloom.
    CHECK_FALSE(custom.ResolveWeatherForMap(0, 1500, false, true, false).active);
    CHECK_FALSE(custom.ResolveWeatherForMap(0, 1500, false, false, true).active);

    // Past endUnixSeconds automatically reverts to None.
    CHECK_FALSE(custom.ResolveWeatherForMap(0, 2000, false, false, false).active);
}

TEST_CASE("CustomVisualsClient sanitizes overhead titles and strips PvM bonuses & transform rings in PvP")
{
    CustomVisualsClient custom;

    CHECK(CustomVisualsClient::SanitizeOverheadTitleText("Anh Hùng Lorencia").has_value());
    CHECK_FALSE(CustomVisualsClient::SanitizeOverheadTitleText("").has_value());
    CHECK_FALSE(CustomVisualsClient::SanitizeOverheadTitleText("1234567890123456789012345").has_value()); // 25 > 24
    CHECK_FALSE(CustomVisualsClient::SanitizeOverheadTitleText("<script>alert(1)</script>").has_value());
    CHECK_FALSE(CustomVisualsClient::SanitizeOverheadTitleText("Bad\xE2\x80\xAETitle").has_value()); // BiDi U+202E
    CHECK_FALSE(CustomVisualsClient::SanitizeOverheadTitleText("Zero\xE2\x80\x8BWidth").has_value()); // ZW U+200B

    const std::string blockedHost = std::string("https://") + "github" + ".com/foo";
    CHECK_FALSE(CustomVisualsClient::SanitizeOverheadTitleText(blockedHost).has_value());

    const std::string titlesJson = R"({
      "enabled": true,
      "titles": [{ "titleId": "hero_1", "en": "Dragon Slayer", "vi": "Dũng Sĩ Rồng" }],
      "guildCrestGlow": { "enabled": true, "colorHex": "#FFD700", "intensity": 0.75, "zeroGameplayStatChange": true }
    })";
    CHECK(custom.LoadTitlesJson(titlesJson).accepted);

    const auto viTitle = custom.ResolveOverheadTitle("hero_1", "vi", true, false, false);
    CHECK(viTitle.hasTitle);
    CHECK(viTitle.sanitizedTitleText == "Dũng Sĩ Rồng");
    CHECK(viTitle.crestGlowActive);
    CHECK(viTitle.zeroGameplayStatChange);

    // Office Compat suppresses crest glow while preserving sanitized text & zero stat change.
    const auto officeTitle = custom.ResolveOverheadTitle("hero_1", "en", true, true, false);
    CHECK(officeTitle.sanitizedTitleText == "Dragon Slayer");
    CHECK_FALSE(officeTitle.crestGlowActive);
    CHECK(officeTitle.zeroGameplayStatChange);

    const std::string ranksJson = R"({
      "enabled": true,
      "ranks": [{
        "rankId": "r3",
        "labelEn": "Guardian Knight",
        "labelVi": "Kỵ Sĩ Hộ Vệ",
        "pvmDamageBonusPercent": 8,
        "pvmDefenseBonusPercent": 5,
        "pvmExpBonusPercent": 10,
        "pvpBonusDisabled": true
      }],
      "transformRings": [{
        "ringId": "snowman",
        "transformMonsterId": 152,
        "safezoneOnly": true,
        "zeroPvpAdvantage": true
      }]
    })";
    CHECK(custom.LoadRanksAndRingsJson(ranksJson).accepted);

    const auto pveSafe = custom.ResolveRankAndRingVisual("r3", "snowman", "vi", false, true);
    CHECK(pveSafe.effectivePvmDamageBonusPercent == 8);
    CHECK(pveSafe.transformActive);
    CHECK(pveSafe.transformMonsterId == 152);
    CHECK(pveSafe.hitboxUnchanged);
    CHECK(pveSafe.zeroPvpAdvantage);

    // Outside safezone suppresses safezoneOnly ring.
    CHECK_FALSE(custom.ResolveRankAndRingVisual("r3", "snowman", "en", false, false).transformActive);

    // PvP / Duel / CS / Cross-Host Arena strictly drops all PvM bonuses to 0% and suppresses transform ring.
    const auto pvpZone = custom.ResolveRankAndRingVisual("r3", "snowman", "en", true, true);
    CHECK(pvpZone.effectivePvmDamageBonusPercent == 0);
    CHECK(pvpZone.effectivePvmDefenseBonusPercent == 0);
    CHECK(pvpZone.effectivePvmExpBonusPercent == 0);
    CHECK_FALSE(pvpZone.transformActive);
    CHECK(pvpZone.hitboxUnchanged);
    CHECK(pvpZone.zeroPvpAdvantage);
}

TEST_CASE("MapOverrideClient FetchAndApplyForMap handles switch-off, broken, oversized, backoff, server/season switch, and all 4 seasons")
{
    MapOverrideClient client;
    std::string response;
    int fetchCalls = 0;
    client.SetOverrideFetcher([&](int, std::string_view) {
        ++fetchCalls;
        return response;
    });

    // All four seasons load cleanly on map 0.
    for (const std::string_view season : {"s6", "s9", "arena", "classic"})
    {
        response = MakeSampleMapOverrideJson(0, 3, season);
        const auto res = client.FetchAndApplyForMap(0, season, std::nullopt, "srv-a:44405", 1000);
        CHECK(res.accepted);
        CHECK_FALSE(res.revertedToVanilla);
        CHECK(client.HasActiveOverride(0));
    }

    // Switch off (enabled: false) reverts back to vanilla.
    response = R"({"mapId": 0, "revision": 4, "enabled": false})";
    const auto offRes = client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 2000);
    CHECK_FALSE(offRes.accepted);
    CHECK(offRes.revertedToVanilla);
    CHECK_FALSE(client.HasActiveOverride(0));

    // Switch off (isVanilla: true) also reverts back to vanilla after an active load.
    response = MakeSampleMapOverrideJson(0, 5, "s6");
    CHECK(client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 3000).accepted);
    response = R"({"mapId": 0, "revision": 6, "isVanilla": true})";
    const auto vanillaRes = client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 4000);
    CHECK_FALSE(vanillaRes.accepted);
    CHECK(vanillaRes.revertedToVanilla);
    CHECK_FALSE(client.HasActiveOverride(0));

    // Broken JSON reverts fail-closed to vanilla.
    response = MakeSampleMapOverrideJson(0, 7, "s6");
    CHECK(client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 5000).accepted);
    response = "{not valid json";
    const auto brokenRes = client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 6000);
    CHECK_FALSE(brokenRes.accepted);
    CHECK(brokenRes.revertedToVanilla);
    CHECK_FALSE(client.HasActiveOverride(0));

    // Oversized payload (> 32 KB) reverts fail-closed to vanilla.
    response = MakeSampleMapOverrideJson(0, 8, "s6");
    CHECK(client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 7000).accepted);
    response = std::string(kMaxMapOverrideBytes + 1, ' ');
    const auto bigRes = client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 8000);
    CHECK_FALSE(bigRes.accepted);
    CHECK(bigRes.revertedToVanilla);
    CHECK(bigRes.errorCode == "payload_too_large");
    CHECK_FALSE(client.HasActiveOverride(0));

    // Empty response (unreachable portal) reverts and engages 2-minute backoff.
    response = MakeSampleMapOverrideJson(0, 9, "s6");
    CHECK(client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 9000).accepted);
    response.clear();
    const int callsBeforeEmpty = fetchCalls;
    const auto emptyRes = client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 10000);
    CHECK_FALSE(emptyRes.accepted);
    CHECK(emptyRes.revertedToVanilla);
    CHECK(emptyRes.errorCode == "fetch_empty");
    CHECK(client.IsFetchBackedOff(10000 + 60000));
    CHECK_FALSE(client.IsFetchBackedOff(10000 + 120000));
    CHECK_FALSE(client.HasActiveOverride(0));

    // Subsequent fetch within backoff skips network call immediately.
    const auto backoffRes = client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 15000);
    CHECK(backoffRes.errorCode == "fetch_backoff");
    CHECK(backoffRes.revertedToVanilla);
    CHECK(fetchCalls == callsBeforeEmpty + 1);

    // Switching to another server clears previous server's override and resets backoff.
    response = MakeSampleMapOverrideJson(0, 10, "s6");
    CHECK(client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-a:44405", 200000).accepted);
    CHECK(client.HasActiveOverride(0));
    response.clear();
    const auto otherSrvRes = client.FetchAndApplyForMap(0, "s6", std::nullopt, "srv-b:44405", 201000);
    CHECK_FALSE(otherSrvRes.accepted);
    CHECK(otherSrvRes.revertedToVanilla);
    CHECK_FALSE(client.HasActiveOverride(0));

    // Switching season clears cached override immediately.
    response = MakeSampleMapOverrideJson(1, 1, "s6");
    CHECK(client.FetchAndApplyForMap(1, "s6", std::nullopt, "srv-b:44405", 400000).accepted);
    CHECK(client.HasActiveOverride(1));
    response.clear();
    const auto otherSeasonRes = client.FetchAndApplyForMap(0, "s9", std::nullopt, "srv-b:44405", 401000);
    CHECK_FALSE(otherSeasonRes.accepted);
    CHECK_FALSE(client.HasActiveOverride(1));
}

TEST_CASE("CustomVisualsClient loads AD combined /portal/custom-visuals slice across 4 seasons with fail-closed backoff and async generation guard")
{
    CustomVisualsClient custom;
    std::string response;
    int responseStatus = 200;
    std::string responseEtag = "\"rev-7\"";
    std::string lastSentEtag;
    int fetchCalls = 0;
    custom.SetSliceFetcher([&](std::string_view, std::string_view ifNoneMatch) -> CustomVisualsClient::CustomVisualsFetchResponse {
        ++fetchCalls;
        lastSentEtag = std::string(ifNoneMatch);
        return {responseStatus, response, responseEtag};
    });

    const std::string adSlice = R"({
      "enabled": true,
      "realmKey": "s6",
      "revision": 7,
      "zeroGameplayStatChange": true,
      "pvpBonusZero": true,
      "titles": [{ "id": "champ", "titleEn": "Hero!", "titleVi": "Anh hùng" }],
      "tints": [{ "itemGroup": 12, "itemNumber": 3, "baseTintRgb": "#FFAA00", "emissiveRgb": "#00FF88", "emissiveStrength": 1.2, "statBonus": 0 }],
      "weather": [{ "enabled": true, "mapNumber": 0, "mode": "festival-lanterns", "intensity": 0.8 }],
      "rankBadges": [{ "tierIndex": 1, "pvmDamageBonusPercent": 10, "pvmDefenseBonusPercent": 10, "pvmExpBonusPercent": 15, "pvpDamageBonusPercent": 0 }]
    })";

    // All four seasons accept valid slice.
    for (const std::string_view season : {"s6", "s9", "arena", "classic"})
    {
        response = adSlice;
        responseStatus = 200;
        responseEtag = "\"rev-7\"";
        const auto res = custom.FetchAndApplyForSeason(season, "srv-a:44405", 1000);
        CHECK(res.accepted);
        CHECK(custom.HasActiveTints());
        CHECK(custom.HasActiveWeather());
        CHECK(custom.HasActiveTitles());
        CHECK(custom.HasActiveRanksOrRings());
        CHECK(custom.LastEtag() == "\"rev-7\"");

        // PvP strictly zeroes rank bonuses.
        const auto pvpRank = custom.ResolveRankAndRingVisual("tier_1", "", "en", true, true);
        CHECK(pvpRank.effectivePvmDamageBonusPercent == 0);
        CHECK(pvpRank.effectivePvmDefenseBonusPercent == 0);
        CHECK(pvpRank.effectivePvmExpBonusPercent == 0);

        // EN + VI title resolution.
        CHECK(custom.ResolveOverheadTitle("champ", "en", false, false).sanitizedTitleText == "Hero!");
        CHECK(custom.ResolveOverheadTitle("champ", "vi", false, false).sanitizedTitleText == "Anh hùng");
    }

    // ETag is sent on subsequent request, and 304 Not Modified preserves active visuals without backoff.
    response.clear();
    responseStatus = 304;
    const auto res304 = custom.FetchAndApplyForSeason("classic", "srv-a:44405", 1500);
    CHECK(res304.accepted);
    CHECK(lastSentEtag == "\"rev-7\"");
    CHECK(custom.LastEtag() == "\"rev-7\"");
    CHECK(custom.HasActiveTints());
    CHECK(custom.HasActiveWeather());
    CHECK(custom.HasActiveTitles());
    CHECK(custom.HasActiveRanksOrRings());
    CHECK_FALSE(custom.IsFetchBackedOff(1500));

    // Classic 0.97d purity: 3rd wings (12, 36) rejected from tints slice while keeping other sections safe.
    responseStatus = 200;
    response = R"({
      "enabled": true,
      "tints": [{ "itemGroup": 12, "itemNumber": 36, "baseTintRgb": "#FFAA00" }]
    })";
    CHECK(custom.FetchAndApplyForSeason("classic", "srv-a:44405", 2000).accepted);
    CHECK_FALSE(custom.HasActiveTints());

    // enabled: false reverts everything to defaults.
    responseStatus = 200;
    response = R"({"enabled": false})";
    const auto offRes = custom.FetchAndApplyForSeason("s6", "srv-a:44405", 3000);
    CHECK_FALSE(offRes.accepted);
    CHECK(offRes.revertedToDefaults);
    CHECK_FALSE(custom.HasActiveTints());
    CHECK_FALSE(custom.HasActiveWeather());
    CHECK_FALSE(custom.HasActiveTitles());
    CHECK_FALSE(custom.HasActiveRanksOrRings());

    // Broken JSON on 200 OK must NOT remember or overwrite the ETag.
    responseStatus = 200;
    response = adSlice;
    responseEtag = "\"rev-good\"";
    CHECK(custom.FetchAndApplyForSeason("s6", "srv-a:44405", 3500).accepted);
    CHECK(custom.LastEtag() == "\"rev-good\"");
    response = "{broken-json";
    responseEtag = "\"rev-broken\"";
    const auto brokenRes = custom.FetchAndApplyForSeason("s6", "srv-a:44405", 3600);
    CHECK_FALSE(brokenRes.accepted);
    CHECK(custom.LastEtag().empty());

    // Empty response (204 or unreachable) triggers 2-minute backoff.
    responseStatus = 200;
    response = adSlice;
    CHECK(custom.FetchAndApplyForSeason("s6", "srv-a:44405", 4000).accepted);
    response.clear();
    responseStatus = 204;
    const int beforeEmpty = fetchCalls;
    CHECK(custom.FetchAndApplyForSeason("s6", "srv-a:44405", 5000).errorCode == "fetch_empty");
    CHECK(custom.IsFetchBackedOff(5000 + 60000));
    CHECK_FALSE(custom.IsFetchBackedOff(5000 + 120000));
    CHECK(custom.FetchAndApplyForSeason("s6", "srv-a:44405", 8000).errorCode == "fetch_backoff");
    CHECK(fetchCalls == beforeEmpty + 1);

    // Server change clears previous server's visuals and resets backoff.
    responseStatus = 200;
    response = adSlice;
    CHECK(custom.FetchAndApplyForSeason("s6", "srv-a:44405", 200000).accepted);
    CHECK(custom.HasActiveTitles());
    response.clear();
    responseStatus = 0;
    CHECK_FALSE(custom.FetchAndApplyForSeason("s6", "srv-b:44405", 201000).accepted);
    CHECK_FALSE(custom.HasActiveTitles());
    CHECK(custom.LastEtag().empty());

    // Generation counter increments across async requests so stale replies never overwrite newer ones.
    const auto genBefore = custom.FetchGeneration();
    const int callsBeforeAsync = fetchCalls;
    custom.RequestAsyncFetchForSeason("s6", "srv-c:44405", 300000);
    CHECK(custom.FetchGeneration() == genBefore + 1);
    custom.RequestAsyncFetchForSeason("s9", "srv-c:44405", 300001);
    CHECK(custom.FetchGeneration() == genBefore + 2);

    // Wait briefly for the detached test threads to finish before stack-local references go out of scope.
    for (int wait = 0; wait < 200 && fetchCalls < callsBeforeAsync + 2; ++wait)
    {
        std::this_thread::sleep_for(std::chrono::milliseconds(5));
    }
    std::this_thread::sleep_for(std::chrono::milliseconds(20));
}
