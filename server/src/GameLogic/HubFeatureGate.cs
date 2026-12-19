// <copyright file="HubFeatureGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.MuHelper;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Runtime Hub feature availability gate combining signed Hub policy evaluation with host-side disable-only pauses.
/// </summary>
public interface IHubFeatureGate
{
    /// <summary>Raised whenever effective feature availability changes (Hub policy update or host-side pause save).</summary>
    event EventHandler? FeatureAvailabilityChanged;

    /// <summary>Gets the current evaluated Hub policy state.</summary>
    EffectiveFeaturePolicyState CurrentPolicy { get; }

    /// <summary>Determines whether a Hub feature or sub-feature identifier is currently allowed.</summary>
    /// <param name="featureId">Feature or sub-feature identifier (aliases supported).</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    bool IsFeatureAllowed(string? featureId);

    /// <summary>
    /// Determines whether a top-level Hub feature group has been explicitly disabled by Hub kill-switch,
    /// host override, or host-side local pause (as opposed to individual sub-features simply being unentitled).
    /// </summary>
    /// <param name="groupId">Canonical group identifier.</param>
    /// <returns><see langword="true"/> when the group itself is explicitly disabled; otherwise <see langword="false"/>.</returns>
    bool IsGroupExplicitlyDisabled(string? groupId);

    /// <summary>Determines whether a plugin GUID should remain activated at runtime.</summary>
    /// <param name="plugInId">The <see cref="PlugInAttribute"/> GUID.</param>
    /// <returns><see langword="true"/> when allowed or fail-safe protected; otherwise <see langword="false"/>.</returns>
    bool IsPlugInAllowed(Guid plugInId);

    /// <summary>Determines whether an AdminPanel route is accessible under current feature availability.</summary>
    /// <param name="routeOrUrl">Relative route or URL.</param>
    /// <returns><see langword="true"/> when accessible; otherwise <see langword="false"/>.</returns>
    bool IsRouteAllowed(string? routeOrUrl);

    /// <summary>Determines whether an audited administrative operation is permitted.</summary>
    /// <param name="operation">Operation identifier.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    bool IsOperationAllowed(string? operation);

    /// <summary>Resolves the canonical blocking feature identifier for a route when gated, or <see langword="null"/>.</summary>
    /// <param name="routeOrUrl">Relative route or URL.</param>
    /// <returns>Canonical blocking feature identifier, or <see langword="null"/>.</returns>
    string? ResolveRouteFeatureId(string? routeOrUrl);

    /// <summary>Returns the currently persisted host-side disable-only paused feature identifiers.</summary>
    /// <returns>Normalized paused feature identifiers.</returns>
    IReadOnlyList<string> GetHostPausedFeatures();
}

/// <summary>
/// Default Layer 2 runtime gate fusing <see cref="DeveloperHub.EvaluateFeaturePolicy"/> with host-side disable-only
/// pauses in <c>save/hnmo-state.json</c> (<c>hostFeaturePauses</c>) without mutating persisted database rows.
/// </summary>
public sealed class HubFeatureGate : IHubFeatureGate
{
    private const string HostPauseSection = "hostFeaturePauses";

    private static readonly Guid MuHelperPlugInId = typeof(MuHelperFeaturePlugIn).GUID;

    private static readonly HashSet<Guid> AccountSafetyFailSafePlugInIds =
    [
        typeof(AccountSafetyPlugIn).GUID,
        new Guid("A3E95C72-1F48-4D06-B7C2-94D16E8F0A53"), // HnmoAccountSafetyActionHandlerPlugIn
        new Guid("6D2F8A14-93B7-4E5C-A1D0-58E3C7B92F46"), // HnmoAccountSafetyRequestHandlerPlugIn
        new Guid("F17B4D38-6C2A-49E5-8B93-0D5A2E71C6B4"), // HnmoAccountSafetyViewPlugIn
        new Guid("2C7A9E41-5B83-4D16-A0F2-91E64B3D7C58"), // UnlockChatCommandPlugIn (required for existing vault PIN unlock)
    ];

    private static string? _hostPauseStatePathOverrideForTests;

    private readonly Func<EffectiveFeaturePolicyState> _policyProvider;
    private readonly Func<string?>? _hostPauseStatePathProvider;
    private readonly object _pauseCacheLock = new();

    private string? _cachedPath;
    private bool _cachedExists;
    private long _cachedLastWriteTicks;
    private long _cachedLength;
    private int _cachedGeneration;
    private IReadOnlyList<string> _cachedPausedList = [];
    private HashSet<string> _cachedPausedSet = new(StringComparer.Ordinal);
    private int _generation;

    /// <summary>Singleton runtime feature gate bound to <see cref="DeveloperHub"/>.</summary>
    public static HubFeatureGate Default { get; } = new();

    [ModuleInitializer]
    internal static void InitializeProcessDefaults()
    {
        LoginLimitsStore.IsConnectionLimitsFeatureEnabled ??= static () => Default.IsFeatureAllowed("enterprise-security:connection-limits");
    }

    /// <summary>Initializes a new <see cref="HubFeatureGate"/> using optional overrides (tests).</summary>
    /// <param name="policyProvider">Optional policy provider (defaults to <see cref="DeveloperHub.EvaluateFeaturePolicy"/>).</param>
    /// <param name="hostPauseStatePathProvider">Optional host pause file path provider (defaults to <c>save/hnmo-state.json</c>).</param>
    /// <param name="subscribeToDeveloperHub">Whether to subscribe weakly to <see cref="DeveloperHub.FeaturePolicyChanged"/>.</param>
    public HubFeatureGate(
        Func<EffectiveFeaturePolicyState>? policyProvider = null,
        Func<string?>? hostPauseStatePathProvider = null,
        bool subscribeToDeveloperHub = true)
    {
        this._policyProvider = policyProvider ?? (() => DeveloperHub.EvaluateFeaturePolicy());
        this._hostPauseStatePathProvider = hostPauseStatePathProvider;
        if (subscribeToDeveloperHub)
        {
            DeveloperHubWeakBridge.Register(this);
        }
    }

    /// <summary>Gets or sets a test override for the default host pause state path (<c>save/hnmo-state.json</c>).</summary>
    internal static string? HostPauseStatePathOverrideForTests
    {
        get => Volatile.Read(ref _hostPauseStatePathOverrideForTests);
        set
        {
            Volatile.Write(ref _hostPauseStatePathOverrideForTests, value);
            Default.NotifyChanged();
        }
    }

    /// <inheritdoc />
    public event EventHandler? FeatureAvailabilityChanged;

    /// <inheritdoc />
    public EffectiveFeaturePolicyState CurrentPolicy => this._policyProvider();

    /// <inheritdoc />
    public bool IsFeatureAllowed(string? featureId)
    {
        var canonical = FeatureGateCatalog.NormalizeFeatureId(featureId);
        if (canonical is null)
        {
            return false;
        }

        if (!this.CurrentPolicy.IsFeatureAllowed(canonical))
        {
            return false;
        }

        return !this.IsPausedLocally(canonical);
    }

    /// <inheritdoc />
    public bool IsGroupExplicitlyDisabled(string? groupId)
    {
        var canonical = FeatureGateCatalog.NormalizeFeatureId(groupId);
        if (canonical is null || canonical.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var policy = this.CurrentPolicy;
        if (ContainsNormalized(policy.GlobalDisable, canonical) || ContainsNormalized(policy.DisabledFeatures, canonical))
        {
            return true;
        }

        return this.IsPausedLocally(canonical);
    }

    /// <inheritdoc />
    public bool IsPlugInAllowed(Guid plugInId)
    {
        // Classic MU Helper stays ON when only Ultimate Autoplay (Alt+Z) sub-features are unentitled/disabled;
        // it is deactivated only if the parent ultimate-autoplay group itself is explicitly killed or paused.
        if (plugInId == MuHelperPlugInId)
        {
            return !this.IsGroupExplicitlyDisabled("ultimate-autoplay");
        }

        // Fail-safe: keep existing item locks & vault PIN verification active when account-safety is disabled
        // so locked accounts and items cannot become unlocked/unprotected on downgrade.
        if (AccountSafetyFailSafePlugInIds.Contains(plugInId))
        {
            return true;
        }

        if (!FeaturePolicyMap.TryGetFeatureId(plugInId, out var featureId))
        {
            return true;
        }

        return this.IsFeatureAllowed(featureId);
    }

    /// <inheritdoc />
    public bool IsRouteAllowed(string? routeOrUrl)
        => this.ResolveRouteFeatureId(routeOrUrl) is null;

    /// <inheritdoc />
    public string? ResolveRouteFeatureId(string? routeOrUrl)
    {
        if (!FeatureGateCatalog.TryGetFeatureIdForRoute(routeOrUrl, out var featureId, out var requiresExplicitGroupDisable))
        {
            return null;
        }

        if (requiresExplicitGroupDisable)
        {
            return this.IsGroupExplicitlyDisabled(featureId) ? featureId : null;
        }

        return this.IsFeatureAllowed(featureId) ? null : featureId;
    }

    /// <inheritdoc />
    public bool IsOperationAllowed(string? operation)
    {
        if (!FeatureGateCatalog.TryGetFeatureIdForOperation(operation, out var featureId))
        {
            return true;
        }

        return this.IsFeatureAllowed(featureId);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetHostPausedFeatures()
        => this.ReadPausedState().List;

    /// <summary>Invalidates cached pause state and notifies listeners that feature availability changed.</summary>
    public void NotifyChanged()
    {
        Interlocked.Increment(ref this._generation);
        this.FeatureAvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Attaches this runtime gate to a <see cref="PlugInManager"/>, reconciles runtime activations without
    /// modifying persisted <c>IsActive</c>, and keeps <see cref="UltimateAutoPlayPlugIn"/> client policies live-synced.
    /// </summary>
    /// <param name="plugInManager">Target plugin manager.</param>
    /// <returns>A disposable binding handle.</returns>
    public IDisposable BindPlugInManager(PlugInManager plugInManager)
    {
        ArgumentNullException.ThrowIfNull(plugInManager);
        plugInManager.SetRuntimePolicyGate(this.IsPlugInAllowed);
        return new PlugInManagerBinding(this, plugInManager);
    }

    private bool IsPausedLocally(string canonicalFeatureId)
    {
        var paused = this.ReadPausedState().Set;
        if (paused.Count == 0)
        {
            return false;
        }

        if (paused.Contains(canonicalFeatureId))
        {
            return true;
        }

        return FeatureGateCatalog.TryGetGroupId(canonicalFeatureId, out var groupId) && paused.Contains(groupId);
    }

    private (IReadOnlyList<string> List, HashSet<string> Set) ReadPausedState()
    {
        var path = this.ResolvePauseStatePath();
        var generation = Volatile.Read(ref this._generation);

        bool exists;
        long writeTicks = 0;
        long length = 0;
        if (string.IsNullOrWhiteSpace(path))
        {
            exists = false;
        }
        else
        {
            try
            {
                var info = new FileInfo(path);
                exists = info.Exists;
                if (exists)
                {
                    writeTicks = info.LastWriteTimeUtc.Ticks;
                    length = info.Length;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                exists = false;
            }
        }

        lock (this._pauseCacheLock)
        {
            if (string.Equals(this._cachedPath, path, StringComparison.Ordinal)
                && this._cachedExists == exists
                && this._cachedLastWriteTicks == writeTicks
                && this._cachedLength == length
                && this._cachedGeneration == generation)
            {
                return (this._cachedPausedList, this._cachedPausedSet);
            }

            var parsed = exists && !string.IsNullOrWhiteSpace(path)
                ? LoadHostPausedFeatures(path)
                : [];
            var set = new HashSet<string>(parsed, StringComparer.Ordinal);

            this._cachedPath = path;
            this._cachedExists = exists;
            this._cachedLastWriteTicks = writeTicks;
            this._cachedLength = length;
            this._cachedGeneration = generation;
            this._cachedPausedList = parsed;
            this._cachedPausedSet = set;
            return (parsed, set);
        }
    }

    private string? ResolvePauseStatePath()
    {
        if (this._hostPauseStatePathProvider is not null)
        {
            return this._hostPauseStatePathProvider();
        }

        if (HostPauseStatePathOverrideForTests is { } testPath)
        {
            return testPath;
        }

        return Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
    }

    private static IReadOnlyList<string> LoadHostPausedFeatures(string path)
    {
        try
        {
            var sections = HnmoStateStore.TryReadSections(path);
            if (sections is null || !sections.TryGetValue(HostPauseSection, out var section))
            {
                return [];
            }

            if (section.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            JsonElement listElement = default;
            var found = false;
            foreach (var prop in section.EnumerateObject())
            {
                if (string.Equals(prop.Name, "PauseFeatures", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.Array)
                {
                    listElement = prop.Value;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return [];
            }

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in listElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var normalized = FeatureGateCatalog.NormalizeFeatureId(item.GetString());
                if (normalized is not null && seen.Add(normalized))
                {
                    result.Add(normalized);
                }
            }

            return result;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool ContainsNormalized(IReadOnlyList<string> items, string canonical)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(FeatureGateCatalog.NormalizeFeatureId(items[i]), canonical, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class PlugInManagerBinding : IDisposable
    {
        private readonly HubFeatureGate _gate;
        private readonly WeakReference<PlugInManager> _managerRef;
        private int _disposed;

        public PlugInManagerBinding(HubFeatureGate gate, PlugInManager plugInManager)
        {
            this._gate = gate;
            this._managerRef = new WeakReference<PlugInManager>(plugInManager);
            this._gate.FeatureAvailabilityChanged += this.OnAvailabilityChanged;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                this._gate.FeatureAvailabilityChanged -= this.OnAvailabilityChanged;
            }
        }

        private void OnAvailabilityChanged(object? sender, EventArgs e)
        {
            if (!this._managerRef.TryGetTarget(out var manager))
            {
                this.Dispose();
                return;
            }

            manager.ApplyRuntimePolicy();
            manager.NotifyObservedConfigurationRefresh(typeof(UltimateAutoPlayPlugIn));
        }
    }

    private static class DeveloperHubWeakBridge
    {
        private static readonly object Gate = new();
        private static readonly List<WeakReference<HubFeatureGate>> Instances = [];
        private static bool _subscribed;

        public static void Register(HubFeatureGate instance)
        {
            lock (Gate)
            {
                if (!_subscribed)
                {
                    DeveloperHub.FeaturePolicyChanged += OnDeveloperHubPolicyChanged;
                    _subscribed = true;
                }

                Instances.RemoveAll(r => !r.TryGetTarget(out _));
                Instances.Add(new WeakReference<HubFeatureGate>(instance));
            }
        }

        private static void OnDeveloperHubPolicyChanged(object? sender, EffectiveFeaturePolicyState state)
        {
            List<HubFeatureGate> live = [];
            lock (Gate)
            {
                for (int i = Instances.Count - 1; i >= 0; i--)
                {
                    if (Instances[i].TryGetTarget(out var target))
                    {
                        live.Add(target);
                    }
                    else
                    {
                        Instances.RemoveAt(i);
                    }
                }
            }

            foreach (var target in live)
            {
                target.NotifyChanged();
            }
        }
    }
}
