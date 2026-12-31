// <copyright file="MapStudioLaunchpadService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.IO;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// Manages the fail-closed Hub-Hosted Map Studio launchpad (<c>MS-AS-01</c>):
/// deep-link URL generation, live synced pack status, and <c>Sync Now</c> / <c>Restore Original</c> state.
/// Zero editor, brush, or preset authoring logic lives in HNMO.
/// </summary>
public sealed class MapStudioLaunchpadService
{
    /// <summary>Hub feature switch key for Map Studio (DEFAULT OFF).</summary>
    public const string FeatureId = "map-studio:enabled";

    /// <summary>Default Hub Studio base URL.</summary>
    public const string DefaultHubStudioBaseUrl = "https://hnmo.au/studio/map";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _statusFilePath;
    private readonly Func<EffectiveFeaturePolicyState?> _policyProvider;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of the <see cref="MapStudioLaunchpadService"/> class.</summary>
    /// <param name="statusFilePath">Optional path to the local synced pack status JSON file.</param>
    /// <param name="policyProvider">Optional provider for the current verified Hub feature policy.</param>
    /// <param name="clock">Optional UTC clock for deterministic tests.</param>
    public MapStudioLaunchpadService(
        string? statusFilePath = null,
        Func<EffectiveFeaturePolicyState?>? policyProvider = null,
        Func<DateTimeOffset>? clock = null)
    {
        this._statusFilePath = string.IsNullOrWhiteSpace(statusFilePath)
            ? ResolveDefaultPath()
            : statusFilePath;
        this._policyProvider = policyProvider ?? new Func<EffectiveFeaturePolicyState?>(() => HubFeatureGate.Default.CurrentPolicy);
        this._clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    private static string ResolveDefaultPath()
    {
        var stateFile = DeveloperHub.StateFile;
        var directory = !string.IsNullOrWhiteSpace(stateFile) ? Path.GetDirectoryName(stateFile) : null;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(AppContext.BaseDirectory, "save");
        }

        return Path.Combine(directory, "map-studio-status.json");
    }

    /// <summary>Creates the default singleton instance for DI.</summary>
    /// <returns>A configured <see cref="MapStudioLaunchpadService"/>.</returns>
    public static MapStudioLaunchpadService CreateDefault() => new();

    /// <summary>Represents the locally synced Hub-signed Map Studio pack status.</summary>
    public sealed class MapStudioPackStatus
    {
        /// <summary>Gets or sets a value indicating whether an override pack is currently active.</summary>
        public bool IsActive { get; set; }

        /// <summary>Gets or sets the target map ID.</summary>
        public int MapId { get; set; }

        /// <summary>Gets or sets the preset identifier applied on Hub.</summary>
        public string PresetId { get; set; } = string.Empty;

        /// <summary>Gets or sets the signed pack revision.</summary>
        public int Revision { get; set; }

        /// <summary>Gets or sets when the pack expires (UTC).</summary>
        public DateTimeOffset? ExpiresAtUtc { get; set; }

        /// <summary>Gets or sets when the pack was last synced locally (UTC).</summary>
        public DateTimeOffset? LastSyncedAtUtc { get; set; }
    }

    /// <summary>View model for <c>MapStudioLaunchpad.razor</c>.</summary>
    public sealed class MapStudioViewModel
    {
        /// <summary>Gets or sets a value indicating whether <c>map-studio:enabled</c> is active on Hub.</summary>
        public bool HubEnabled { get; set; }

        /// <summary>Gets or sets the safe Hub deep-link URL (zero secrets/tokens).</summary>
        public string HubStudioUrl { get; set; } = DefaultHubStudioBaseUrl;

        /// <summary>Gets or sets the current synced pack status.</summary>
        public MapStudioPackStatus PackStatus { get; set; } = new();
    }

    /// <summary>Evaluates whether <c>map-studio:enabled</c> is active under fail-closed policy rules.</summary>
    /// <param name="policy">Current Hub policy.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> only when the policy is valid, verified, not expired, and explicitly enables <c>map-studio:enabled</c>.</returns>
    public static bool IsHubEnabled(EffectiveFeaturePolicyState? policy, DateTimeOffset nowUtc)
    {
        if (policy is null || !policy.IsVerified || policy.Status != FeaturePolicyStatus.Valid)
        {
            return false;
        }

        if (policy.ExpiresAt is { } exp && exp <= nowUtc)
        {
            return false;
        }

        return !policy.GlobalDisable.Contains("map-studio:", StringComparer.OrdinalIgnoreCase)
            && !policy.DisabledFeatures.Contains(FeatureId, StringComparer.OrdinalIgnoreCase)
            && policy.EnabledFeatures.Contains(FeatureId, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Builds the opaque Hub Map Studio deep-link URL with zero secrets or credentials.</summary>
    /// <param name="hostId">Opaque host identifier.</param>
    /// <param name="realmKey">Realm key.</param>
    /// <param name="seasonCode">Season code.</param>
    /// <returns>Sanitized HTTPS URL.</returns>
    public static string BuildHubStudioUrl(string? hostId, string? realmKey, string? seasonCode)
    {
        var h = Uri.EscapeDataString(string.IsNullOrWhiteSpace(hostId) ? "default" : hostId.Trim());
        var r = Uri.EscapeDataString(string.IsNullOrWhiteSpace(realmKey) ? "main" : realmKey.Trim());
        var s = Uri.EscapeDataString(string.IsNullOrWhiteSpace(seasonCode) ? "s6.3" : seasonCode.Trim());
        return $"{DefaultHubStudioBaseUrl}?hostId={h}&realmKey={r}&seasonCode={s}";
    }

    /// <summary>Loads the current view model.</summary>
    /// <param name="hostId">Optional opaque host ID.</param>
    /// <param name="realmKey">Optional realm key.</param>
    /// <param name="seasonCode">Optional season code.</param>
    /// <returns>The view model.</returns>
    public MapStudioViewModel LoadViewModel(string? hostId = null, string? realmKey = null, string? seasonCode = null)
    {
        var now = this._clock();
        return new MapStudioViewModel
        {
            HubEnabled = IsHubEnabled(this._policyProvider(), now),
            HubStudioUrl = BuildHubStudioUrl(hostId, realmKey, seasonCode),
            PackStatus = this.LoadPackStatus(),
        };
    }

    /// <summary>Loads the persisted pack status from disk.</summary>
    /// <returns>The status (defaults to inactive vanilla).</returns>
    public MapStudioPackStatus LoadPackStatus()
    {
        lock (this._gate)
        {
            if (!File.Exists(this._statusFilePath))
            {
                return new MapStudioPackStatus();
            }

            try
            {
                var json = File.ReadAllText(this._statusFilePath);
                return JsonSerializer.Deserialize<MapStudioPackStatus>(json, JsonOptions) ?? new MapStudioPackStatus();
            }
            catch
            {
                return new MapStudioPackStatus();
            }
        }
    }

    /// <summary>Runs an on-demand sync using the supplied pull callback (fails closed if Hub is OFF).</summary>
    /// <param name="pullCallback">Optional callback fetching the latest verified pack metadata from Hub.</param>
    /// <param name="error">Error message if rejected.</param>
    /// <returns><see langword="true"/> if sync succeeded; otherwise <see langword="false"/>.</returns>
    public bool TrySyncNow(Func<MapStudioPackStatus?>? pullCallback, out string? error, bool isVi = false)
    {
        var now = this._clock();
        if (!IsHubEnabled(this._policyProvider(), now))
        {
            error = isVi ? "Map Studio đang tắt trên Hub." : "Map Studio is disabled on Hub.";
            return false;
        }

        var pulled = pullCallback?.Invoke();
        if (pulled is null)
        {
            error = isVi ? "Chưa có gói Map Studio đã ký từ Hub." : "No signed Map Studio pack available from Hub.";
            return false;
        }

        pulled.LastSyncedAtUtc = now;
        this.SavePackStatus(pulled);
        error = null;
        return true;
    }

    /// <summary>Clears any active local map override back to 100% vanilla.</summary>
    /// <returns>The cleared status.</returns>
    public MapStudioPackStatus RestoreOriginal()
    {
        var cleared = new MapStudioPackStatus
        {
            IsActive = false,
            MapId = 0,
            PresetId = string.Empty,
            Revision = 0,
            ExpiresAtUtc = null,
            LastSyncedAtUtc = this._clock(),
        };
        this.SavePackStatus(cleared);
        return cleared;
    }

    private void SavePackStatus(MapStudioPackStatus status)
    {
        lock (this._gate)
        {
            var dir = Path.GetDirectoryName(this._statusFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(this._statusFilePath, JsonSerializer.Serialize(status, JsonOptions));
        }
    }
}
