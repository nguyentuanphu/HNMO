// <copyright file="MapOverridePackStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MapStudio;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using HNMO.Interfaces.SignedStudio;

/// <summary>
/// Loads, verifies fail-closed via <see cref="SignedMapPackVerifier"/>, and caches active
/// <see cref="MapOverrideSnapshot"/> instances per <c>(realmKey, mapId)</c>.
/// </summary>
public sealed class MapOverridePackStore
{
    private readonly string _packsDirectory;
    private readonly SignedMapPackVerifier _verifier;
    private readonly ConcurrentDictionary<string, CachedPackEntry> _snapshots = new(StringComparer.OrdinalIgnoreCase);
    private int _diskReadCount;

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

    internal int DiskReadCount => Volatile.Read(ref this._diskReadCount);

    internal int SnapshotCount => this._snapshots.Count;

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
        var snapshot = this.VerifyBytesOnly(envelopeUtf8, context, allowedClassicObjectIds, protectedTiles);
        if (!snapshot.IsVanilla && snapshot.Payload is not null)
        {
            this._snapshots[CacheKey(context.RealmKey, snapshot.Payload.MapId)] =
                new CachedPackEntry(null, -1, DateTime.MinValue, snapshot);
        }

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
        if (mapId is < 0 or > 255)
        {
            return MapOverrideSnapshot.Vanilla(context.RealmKey);
        }

        var key = CacheKey(context.RealmKey, mapId);
        var (diskPath, diskLength, diskLastWriteUtc) = this.ResolveDiskFile(context.RealmKey, mapId);

        if (this._snapshots.TryGetValue(key, out var cached)
            && cached.Matches(diskPath, diskLength, diskLastWriteUtc))
        {
            if (cached.Snapshot.IsVanilla)
            {
                return cached.Snapshot;
            }

            if (cached.Snapshot.Payload is not null && cached.Snapshot.Payload.ExpiresAtUtc > context.NowUtc)
            {
                return cached.Snapshot;
            }

            var expired = MapOverrideSnapshot.Vanilla(
                context.RealmKey,
                "Map override expired; reverted to vanilla.",
                "Gói bản đồ đã hết hạn; đã khôi phục bản gốc.");
            this._snapshots[key] = new CachedPackEntry(diskPath, diskLength, diskLastWriteUtc, expired);
            return expired;
        }

        if (diskPath is null)
        {
            return MapOverrideSnapshot.Vanilla(context.RealmKey);
        }

        byte[] bytes;
        try
        {
            Interlocked.Increment(ref this._diskReadCount);
            bytes = File.ReadAllBytes(diskPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var missing = MapOverrideSnapshot.Vanilla(context.RealmKey);
            this._snapshots[key] = new CachedPackEntry(null, 0, DateTime.MinValue, missing);
            return missing;
        }

        var loaded = this.VerifyBytesOnly(bytes, context, allowedClassicObjectIds, protectedTiles);
        var resultSnapshot = (!loaded.IsVanilla && loaded.Payload?.MapId == mapId)
            ? loaded
            : MapOverrideSnapshot.Vanilla(context.RealmKey, loaded.StatusEn, loaded.StatusVi);
        this._snapshots[key] = new CachedPackEntry(diskPath, diskLength, diskLastWriteUtc, resultSnapshot);
        return resultSnapshot;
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

    private MapOverrideSnapshot VerifyBytesOnly(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context,
        IReadOnlySet<int>? allowedClassicObjectIds,
        IReadOnlyList<ProtectedTileRect>? protectedTiles)
    {
        var result = this._verifier.Verify(envelopeUtf8, context, allowedClassicObjectIds, protectedTiles);
        if (!result.IsValid || result.Payload is null)
        {
            return MapOverrideSnapshot.Vanilla(
                context.RealmKey,
                result.MessageEn,
                result.MessageVi);
        }

        var payload = result.Payload;
        return new MapOverrideSnapshot
        {
            RealmKey = context.RealmKey,
            IsVanilla = false,
            Revision = payload.Revision,
            Payload = payload,
            StatusEn = $"Map override active (rev #{payload.Revision}; web game only).",
            StatusVi = $"Đang áp dụng bản đồ tùy chỉnh (phiên bản #{payload.Revision}; chỉ trong game web).",
        };
    }

    private (string? Path, long Length, DateTime LastWriteUtc) ResolveDiskFile(string realmKey, int mapId)
    {
        try
        {
            var realmSpecific = Path.Combine(this._packsDirectory, NormalizeRealm(realmKey), $"map-{mapId}.json");
            if (File.Exists(realmSpecific))
            {
                var info = new FileInfo(realmSpecific);
                return (info.FullName, info.Length, info.LastWriteTimeUtc);
            }

            var sharedFile = Path.Combine(this._packsDirectory, "map-override.json");
            if (File.Exists(sharedFile))
            {
                var info = new FileInfo(sharedFile);
                return (info.FullName, info.Length, info.LastWriteTimeUtc);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, 0, DateTime.MinValue);
        }

        return (null, 0, DateTime.MinValue);
    }

    private sealed record CachedPackEntry(
        string? FilePath,
        long FileLength,
        DateTime LastWriteUtc,
        MapOverrideSnapshot Snapshot)
    {
        public bool Matches(string? path, long length, DateTime lastWriteUtc) =>
            string.Equals(this.FilePath, path, StringComparison.OrdinalIgnoreCase)
            && this.FileLength == length
            && this.LastWriteUtc == lastWriteUtc;
    }
}
