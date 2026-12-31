// <copyright file="MapOverridePackStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MapStudio;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using HNMO.Interfaces.SignedStudio;

/// <summary>
/// Loads, verifies fail-closed via <see cref="SignedMapPackVerifier"/>, and caches active
/// <see cref="MapOverrideSnapshot"/> instances per <c>(realmKey, mapId)</c>.
/// </summary>
public sealed class MapOverridePackStore
{
    private readonly string _packsDirectory;
    private readonly SignedMapPackVerifier _verifier;
    private readonly ConcurrentDictionary<string, MapOverrideSnapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="MapOverridePackStore"/> class.
    /// </summary>
    /// <param name="packsDirectory">Directory containing signed <c>map-override.json</c> files.</param>
    /// <param name="verifier">Optional verifier instance.</param>
    public MapOverridePackStore(string packsDirectory, SignedMapPackVerifier? verifier = null)
    {
        this._packsDirectory = packsDirectory ?? throw new ArgumentNullException(nameof(packsDirectory));
        this._verifier = verifier ?? new SignedMapPackVerifier();
    }

    /// <summary>
    /// Attempts to load and verify a signed <c>map-override.json</c> envelope from bytes and cache it.
    /// Any verification failure reverts the target to vanilla.
    /// </summary>
    /// <param name="envelopeUtf8">Raw UTF-8 envelope bytes.</param>
    /// <param name="context">Verification context.</param>
    /// <param name="allowedClassicObjectIds">Optional Classic 0.97d object allowlist.</param>
    /// <param name="protectedTiles">Optional protected spawn/gate tile rectangles.</param>
    /// <returns>The resulting <see cref="MapOverrideSnapshot"/> (vanilla on failure).</returns>
    public MapOverrideSnapshot LoadAndVerify(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context,
        IReadOnlySet<int>? allowedClassicObjectIds = null,
        IReadOnlyList<ProtectedTileRect>? protectedTiles = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = this._verifier.Verify(envelopeUtf8, context, allowedClassicObjectIds, protectedTiles);
        if (!result.IsValid || result.Payload is null)
        {
            var vanilla = MapOverrideSnapshot.Vanilla(
                context.RealmKey,
                result.MessageEn,
                result.MessageVi);
            return vanilla;
        }

        var payload = result.Payload;
        var snapshot = new MapOverrideSnapshot
        {
            RealmKey = context.RealmKey,
            IsVanilla = false,
            Revision = payload.Revision,
            Payload = payload,
            StatusEn = $"Map override active (rev #{payload.Revision}).",
            StatusVi = $"Đang áp dụng bản đồ tùy chỉnh (phiên bản #{payload.Revision}).",
        };
        this._snapshots[CacheKey(context.RealmKey, payload.MapId)] = snapshot;
        return snapshot;
    }

    /// <summary>
    /// Loads and verifies a signed pack file from disk (<c>studio-packs/{realm}/map-{mapId}.json</c>
    /// or <c>studio-packs/map-override.json</c>) if present.
    /// </summary>
    /// <param name="mapId">Target map ID.</param>
    /// <param name="context">Verification context.</param>
    /// <param name="allowedClassicObjectIds">Optional Classic 0.97d object allowlist.</param>
    /// <param name="protectedTiles">Optional protected spawn/gate tile rectangles.</param>
    /// <returns>The active <see cref="MapOverrideSnapshot"/> or vanilla fallback.</returns>
    public MapOverrideSnapshot GetOrLoadFromDisk(
        int mapId,
        SignedPackVerificationContext context,
        IReadOnlySet<int>? allowedClassicObjectIds = null,
        IReadOnlyList<ProtectedTileRect>? protectedTiles = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var key = CacheKey(context.RealmKey, mapId);
        if (this._snapshots.TryGetValue(key, out var cached))
        {
            if (cached.IsVanilla || (cached.Payload is not null && cached.Payload.ExpiresAtUtc > context.NowUtc))
            {
                return cached;
            }

            var expired = MapOverrideSnapshot.Vanilla(
                context.RealmKey,
                "Map override expired; reverted to vanilla.",
                "Gói bản đồ đã hết hạn; đã khôi phục bản gốc.");
            this._snapshots[key] = expired;
            return expired;
        }

        var realmSpecific = Path.Combine(this._packsDirectory, NormalizeRealm(context.RealmKey), $"map-{mapId}.json");
        var sharedFile = Path.Combine(this._packsDirectory, "map-override.json");
        var path = File.Exists(realmSpecific) ? realmSpecific : (File.Exists(sharedFile) ? sharedFile : null);
        if (path is null)
        {
            return MapOverrideSnapshot.Vanilla(context.RealmKey);
        }

        var bytes = File.ReadAllBytes(path);
        var loaded = this.LoadAndVerify(bytes, context, allowedClassicObjectIds, protectedTiles);
        if (!loaded.IsVanilla && loaded.Payload?.MapId == mapId)
        {
            return loaded;
        }

        return MapOverrideSnapshot.Vanilla(context.RealmKey, loaded.StatusEn, loaded.StatusVi);
    }

    /// <summary>
    /// Clears any cached override for <paramref name="realmKey"/> (and optional <paramref name="mapId"/>),
    /// reverting to vanilla.
    /// </summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="mapId">Optional map ID; clears all maps for the realm when <c>null</c>.</param>
    public void RestoreVanilla(string realmKey, int? mapId = null)
    {
        var normalized = NormalizeRealm(realmKey);
        if (mapId.HasValue)
        {
            this._snapshots.TryRemove(CacheKey(normalized, mapId.Value), out _);
            return;
        }

        var prefix = normalized + ":";
        foreach (var k in this._snapshots.Keys)
        {
            if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                this._snapshots.TryRemove(k, out _);
            }
        }
    }

    private static string NormalizeRealm(string? realmKey) =>
        string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();

    private static string CacheKey(string realmKey, int mapId) =>
        $"{NormalizeRealm(realmKey)}:{mapId}";
}
