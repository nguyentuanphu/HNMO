// <copyright file="HubFeatureGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.PlugIns;
using HNMO.Security.Core;

/// <summary>
/// Runtime Hub feature availability gate combining signed Hub policy evaluation with host-side disable-only pauses.
/// </summary>
public interface IHubFeatureGate
{
    /// <summary>Raised whenever effective feature availability changes (Hub policy update or host-side pause save).</summary>
    event EventHandler? FeatureAvailabilityChanged;

    /// <summary>Gets the current evaluated Hub policy state.</summary>
    EffectiveFeaturePolicyState CurrentPolicy { get; }

    /// <summary>Evaluates the authoritative Hub policy at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">Optional UTC timestamp override (defaults to current UTC).</param>
    /// <returns>The effective policy state.</returns>
    EffectiveFeaturePolicyState EvaluatePolicy(DateTime? nowUtc = null);

    /// <summary>Determines whether a Hub feature or sub-feature identifier is currently allowed.</summary>
    /// <param name="featureId">Feature or sub-feature identifier (aliases supported).</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    bool IsFeatureAllowed(string? featureId);

    /// <summary>Determines whether a Hub feature or sub-feature identifier is allowed at <paramref name="nowUtc"/>.</summary>
    /// <param name="featureId">Feature or sub-feature identifier (aliases supported).</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    bool IsFeatureAllowed(string? featureId, DateTime? nowUtc);

    /// <summary>Determines whether <paramref name="featureId"/> is permitted for a specific <paramref name="realm"/> (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>).</summary>
    /// <param name="featureId">Feature or sub-feature identifier (aliases supported).</param>
    /// <param name="realm">Target realm key.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns><see langword="true"/> when allowed in <paramref name="realm"/>; otherwise <see langword="false"/>.</returns>
    bool IsFeatureAllowedForRealm(string? featureId, string? realm, DateTime? nowUtc = null);

    /// <summary>Determines whether a target <paramref name="realm"/> (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>) is permitted (gating Classic on <c>whitelabel-classic:classic</c>).</summary>
    /// <param name="realm">Target realm key.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    bool IsRealmAllowed(string? realm, DateTime? nowUtc = null);

    /// <summary>
    /// Determines whether a feature is being closed: the rules for this host hold it back (<see cref="HostFeatureRules"/>), and
    /// goods or coins of players may still be in it. Nothing new begins then, but what a player has in it can be ended,
    /// taken back or used up. A switch of the signed policy or a pause by the host still turns the feature off completely.
    /// </summary>
    /// <param name="featureId">Feature or sub-feature identifier (aliases supported).</param>
    /// <returns><see langword="true"/>, when only the ending of what is there is allowed.</returns>
    bool IsFeatureClosing(string? featureId) => false;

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

    /// <summary>Determines whether an AdminPanel route is accessible at <paramref name="nowUtc"/>.</summary>
    /// <param name="routeOrUrl">Relative route or URL.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns><see langword="true"/> when accessible; otherwise <see langword="false"/>.</returns>
    bool IsRouteAllowed(string? routeOrUrl, DateTime? nowUtc);

    /// <summary>Determines whether an audited administrative operation is permitted.</summary>
    /// <param name="operation">Operation identifier.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    bool IsOperationAllowed(string? operation);

    /// <summary>Resolves the canonical blocking feature identifier for a route when gated, or <see langword="null"/>.</summary>
    /// <param name="routeOrUrl">Relative route or URL.</param>
    /// <returns>Canonical blocking feature identifier, or <see langword="null"/>.</returns>
    string? ResolveRouteFeatureId(string? routeOrUrl);

    /// <summary>Returns the currently persisted host-side disable-only paused feature identifiers for the active realm.</summary>
    /// <returns>Normalized paused feature identifiers.</returns>
    IReadOnlyList<string> GetHostPausedFeatures();

    /// <summary>Returns persisted host-wide + realm-scoped paused feature identifiers for <paramref name="realm"/>.</summary>
    /// <param name="realm">Target realm key (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>).</param>
    /// <returns>Normalized paused feature identifiers.</returns>
    IReadOnlyList<string> GetHostPausedFeatures(string? realm);

    /// <summary>Saves disable-only host-side feature pauses (host-wide or per-realm) and notifies subscribers.</summary>
    /// <param name="rawFeatures">Feature or sub-feature identifiers to pause.</param>
    /// <param name="stateFilePath">Optional base state file path override.</param>
    void SetHostPausedFeatures(IEnumerable<string> rawFeatures, string? stateFilePath = null);
}

/// <summary>
/// Unified runtime gate fusing <see cref="DeveloperHub.EvaluateFeaturePolicy"/> with disable-only
/// pauses in <c>save/hnmo-state.json</c> (host-wide + per-realm <c>s6</c>/<c>s9</c>/<c>classic</c>/<c>arena</c>)
/// without mutating persisted database rows.
/// </summary>
public sealed class HubFeatureGate : IHubFeatureGate
{
    /// <summary>
    /// All 1.1.0 default-OFF Hub feature switches that remain <see langword="false"/> when Hub is off,
    /// unreachable, unverified, expired, or does not explicitly enable the key. The settings a host decides about
    /// are in <see cref="HostChoiceFeatures.Ids"/>.
    /// </summary>
    public static IReadOnlySet<string> DefaultOffFeatureIds { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "inspect_equipment",
        "events_table_reminders",
        "dev-qa:bot-studio",
        "map-studio:enabled",
        "autoplay_human_loop",
        "autoplay_human_loop_referral",
        "autoplay_human_loop_tester",
        "crosshostarena",
        "crossHostArena",
    };

    /// <summary>Section name in <c>hnmo-state.json</c> holding disable-only host and per-realm feature pauses.</summary>
    public const string HostPauseSection = "hostFeaturePauses";

    private static readonly JsonSerializerOptions ReadJsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Guid MuHelperPlugInId = typeof(MuHelperFeaturePlugIn).GUID;

    private static readonly HashSet<Guid> AccountSafetyFailSafePlugInIds =
    [
        typeof(AccountSafetyPlugIn).GUID,
        new Guid("A3E95C72-1F48-4D06-B7C2-94D16E8F0A53"), // HnmoAccountSafetyActionHandlerPlugIn
        new Guid("6D2F8A14-93B7-4E5C-A1D0-58E3C7B92F46"), // HnmoAccountSafetyRequestHandlerPlugIn
        new Guid("F17B4D38-6C2A-49E5-8B93-0D5A2E71C6B4"), // HnmoAccountSafetyViewPlugIn
        new Guid("2C7A9E41-5B83-4D16-A0F2-91E64B3D7C58"), // UnlockChatCommandPlugIn
    ];

    private static string? _hostPauseStatePathOverrideForTests;
    private static Func<string?>? _defaultPauseStatePathOverrideForTests;

    private readonly Func<DateTime?, EffectiveFeaturePolicyState> _policyEvaluator;
    private readonly Func<string?>? _hostPauseStatePathProvider;
    private readonly Func<IReadOnlyList<string>>? _hostPauseReader;
    private readonly Func<string>? _realmResolver;
    private readonly object _pauseCacheLock = new();

    private string? _cachedPath;
    private string? _cachedRealm;
    private bool _cachedSharedExists;
    private long _cachedSharedWriteTicks;
    private long _cachedSharedLength;
    private bool _cachedRealmExists;
    private long _cachedRealmWriteTicks;
    private long _cachedRealmLength;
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

    /// <summary>Initializes a new <see cref="HubFeatureGate"/> with optional parameterless policy provider (tests/default).</summary>
    /// <param name="policyProvider">Optional policy provider (defaults to <see cref="DeveloperHub.EvaluateFeaturePolicy"/>).</param>
    /// <param name="hostPauseStatePathProvider">Optional base state file path provider (defaults to <c>save/hnmo-state.json</c>).</param>
    /// <param name="subscribeToDeveloperHub">Whether to subscribe weakly to <see cref="DeveloperHub.FeaturePolicyChanged"/>.</param>
    public HubFeatureGate(
        Func<EffectiveFeaturePolicyState>? policyProvider = null,
        Func<string?>? hostPauseStatePathProvider = null,
        bool subscribeToDeveloperHub = true)
    {
        this._policyEvaluator = policyProvider is null
            ? (static utc => DeveloperHub.EvaluateFeaturePolicy(utc))
            : (_ => policyProvider());
        this._hostPauseStatePathProvider = hostPauseStatePathProvider;
        if (subscribeToDeveloperHub)
        {
            DeveloperHubWeakBridge.Register(this);
        }
    }

    /// <summary>Initializes a new <see cref="HubFeatureGate"/> with a time-aware evaluator and optional in-memory host pause reader (tests).</summary>
    /// <param name="policyEvaluator">Time-aware Hub policy evaluator.</param>
    /// <param name="pauseStatePathResolver">Optional base state file path resolver.</param>
    /// <param name="hostPauseReader">Optional in-memory host-pause list supplier.</param>
    /// <param name="subscribeToDeveloperHub">Whether to subscribe weakly to <see cref="DeveloperHub.FeaturePolicyChanged"/>.</param>
    /// <param name="realmResolver">Optional active realm resolver (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>).</param>
    public HubFeatureGate(
        Func<DateTime?, EffectiveFeaturePolicyState> policyEvaluator,
        Func<string?>? pauseStatePathResolver = null,
        Func<IReadOnlyList<string>>? hostPauseReader = null,
        bool subscribeToDeveloperHub = true,
        Func<string>? realmResolver = null)
    {
        ArgumentNullException.ThrowIfNull(policyEvaluator);
        this._policyEvaluator = policyEvaluator;
        this._hostPauseStatePathProvider = pauseStatePathResolver;
        this._hostPauseReader = hostPauseReader;
        this._realmResolver = realmResolver;
        if (subscribeToDeveloperHub)
        {
            DeveloperHubWeakBridge.Register(this);
        }
    }

    /// <inheritdoc />
    public event EventHandler? FeatureAvailabilityChanged;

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

    /// <summary>Optional <c>hnmo-state.json</c> path resolver override for isolated tests exercising <see cref="Default"/>.</summary>
    internal static Func<string?>? DefaultPauseStatePathOverrideForTests
    {
        get => Volatile.Read(ref _defaultPauseStatePathOverrideForTests);
        set
        {
            Volatile.Write(ref _defaultPauseStatePathOverrideForTests, value);
            Default.NotifyChanged();
        }
    }

    /// <summary>Resolves the default <c>save/hnmo-state.json</c> path used for host-wide local feature pauses.</summary>
    /// <returns>The resolved path.</returns>
    public static string? ResolveDefaultPauseStatePath()
    {
        if (Volatile.Read(ref _hostPauseStatePathOverrideForTests) is { } directPath)
        {
            return directPath;
        }

        if (Volatile.Read(ref _defaultPauseStatePathOverrideForTests) is { } overrideFn)
        {
            return overrideFn();
        }

        return Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName);
    }

    /// <summary>Normalizes and deduplicates raw feature identifiers, canonicalizing known aliases (e.g. <c>boss-alerts</c> -&gt; <c>boss-focus</c>).</summary>
    /// <param name="rawFeatures">Raw feature identifiers.</param>
    /// <returns>Normalized unique identifiers capped at <see cref="SecurityLicenseParser.MaxFeatureCount"/>.</returns>
    public static IReadOnlyList<string> NormalizeFeatureList(IEnumerable<string?>? rawFeatures)
    {
        if (rawFeatures is null)
        {
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in rawFeatures)
        {
            if (result.Count >= SecurityLicenseParser.MaxFeatureCount)
            {
                break;
            }

            var normalized = FeatureGateCatalog.NormalizeFeatureId(raw);
            if (normalized is not null && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public EffectiveFeaturePolicyState CurrentPolicy => this._policyEvaluator(null);

    /// <inheritdoc />
    public EffectiveFeaturePolicyState EvaluatePolicy(DateTime? nowUtc = null)
        => this._policyEvaluator(nowUtc);

    /// <inheritdoc />
    public bool IsFeatureAllowed(string? featureId)
        => this.IsFeatureAllowedForRealm(featureId, realm: null, nowUtc: null);

    /// <inheritdoc />
    public bool IsFeatureAllowed(string? featureId, DateTime? nowUtc)
        => this.IsFeatureAllowedForRealm(featureId, realm: null, nowUtc);

    /// <inheritdoc />
    public bool IsFeatureClosing(string? featureId)
    {
        var canonical = FeatureGateCatalog.NormalizeFeatureId(featureId);
        return canonical is not null
            && HostFeatureMap.ClosingFeatures.Contains(canonical)
            && HostFeatureSource.Current()?.IsAllowed(HostFeatureMap.Features[canonical]) == false
            && this._policyEvaluator(null).IsFeatureAllowed(canonical)
            && !this.IsPausedLocally(canonical, realm: null);
    }

    /// <inheritdoc />
    public bool IsFeatureAllowedForRealm(string? featureId, string? realm, DateTime? nowUtc = null)
    {
        var canonical = FeatureGateCatalog.NormalizeFeatureId(featureId);
        if (canonical is null)
        {
            return false;
        }

        var policy = this._policyEvaluator(nowUtc);
        if (HostChoiceFeatures.Ids.Contains(canonical))
        {
            if (!HostChoiceFeatures.IsOpen(canonical, policy))
            {
                return false;
            }
        }
        else if (DefaultOffFeatureIds.Contains(canonical))
        {
            if (!IsStrictDefaultOffPolicySwitchEnabled(policy, canonical, nowUtc))
            {
                return false;
            }
        }
        else if (!policy.IsFeatureAllowed(canonical))
        {
            return false;
        }

        if (HostFeatureMap.Features.TryGetValue(canonical, out var hostKey)
            && HostFeatureSource.Current(nowUtc)?.IsAllowed(hostKey) == false)
        {
            return false;
        }

        return !this.IsPausedLocally(canonical, realm);
    }

    /// <inheritdoc />
    public bool IsRealmAllowed(string? realm, DateTime? nowUtc = null)
    {
        var normalized = HnmoStateStore.NormalizeRealmKey(realm);
        return !string.Equals(normalized, "classic", StringComparison.Ordinal)
            || this.IsFeatureAllowedForRealm("whitelabel-classic:classic", normalized, nowUtc);
    }

    /// <inheritdoc />
    public bool IsGroupExplicitlyDisabled(string? groupId)
        => this.IsGroupExplicitlyDisabled(groupId, realm: null, nowUtc: null);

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

        return this.IsFeatureAllowed(featureId)
            || (FeaturePolicyMap.StaysWhileClosing(plugInId) && this.IsFeatureClosing(featureId));
    }

    /// <inheritdoc />
    public bool IsRouteAllowed(string? routeOrUrl)
        => this.ResolveRouteFeatureId(routeOrUrl, nowUtc: null) is null;

    /// <inheritdoc />
    public bool IsRouteAllowed(string? routeOrUrl, DateTime? nowUtc)
        => this.ResolveRouteFeatureId(routeOrUrl, nowUtc) is null;

    /// <inheritdoc />
    public string? ResolveRouteFeatureId(string? routeOrUrl)
        => this.ResolveRouteFeatureId(routeOrUrl, nowUtc: null);

    /// <inheritdoc />
    public bool IsOperationAllowed(string? operation)
    {
        if (operation is not null
            && HostFeatureMap.Operations.TryGetValue(operation.Trim(), out var hostKey)
            && !HostFeatureSource.IsAllowed(hostKey))
        {
            return false;
        }

        if (!FeatureGateCatalog.TryGetFeatureIdForOperation(operation, out var featureId))
        {
            return true;
        }

        return this.IsFeatureAllowed(featureId);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetHostPausedFeatures()
        => this.ReadPausedState(realmOverride: null).List;

    /// <inheritdoc />
    public IReadOnlyList<string> GetHostPausedFeatures(string? realm)
        => this.ReadPausedState(realm).List;

    /// <inheritdoc />
    public void SetHostPausedFeatures(IEnumerable<string> rawFeatures, string? stateFilePath = null)
        => this.SetHostPausedFeatures(rawFeatures, stateFilePath, realm: null);

    /// <summary>Saves host-wide (when <paramref name="realm"/> is <c>null</c>) or realm-scoped (<c>s6</c>/<c>s9</c>/<c>classic</c>/<c>arena</c>) disable-only pauses.</summary>
    /// <param name="rawFeatures">Feature or sub-feature identifiers to pause.</param>
    /// <param name="stateFilePath">Optional base state file path override.</param>
    /// <param name="realm">Optional target realm; <c>null</c> updates host-wide pauses.</param>
    public void SetHostPausedFeatures(IEnumerable<string> rawFeatures, string? stateFilePath, string? realm)
    {
        var normalized = NormalizeFeatureList(rawFeatures).ToList();
        var path = string.IsNullOrWhiteSpace(stateFilePath) ? this.ResolvePauseStatePath() : stateFilePath;
        if (!string.IsNullOrWhiteSpace(path))
        {
            // Every realm's panel changes this section, so it is read and written in one step.
            HnmoStateStore.OpenShared(path)?.UpdateSection<HostPauseState>(
                HostPauseSection,
                stored =>
                {
                    var existing = stored ?? new HostPauseState();
                    if (string.IsNullOrWhiteSpace(realm))
                    {
                        existing.PauseFeatures = normalized;
                        return existing;
                    }

                    existing.PauseFeaturesByRealm ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                    var normalizedRealm = HnmoStateStore.NormalizeRealmKey(realm);
                    if (normalized.Count == 0)
                    {
                        existing.PauseFeaturesByRealm.Remove(normalizedRealm);
                    }
                    else
                    {
                        existing.PauseFeaturesByRealm[normalizedRealm] = normalized;
                    }

                    return existing;
                },
                ReadJsonOptions);
        }

        this.NotifyChanged();
        if (!ReferenceEquals(this, Default) && string.Equals(path, ResolveDefaultPauseStatePath(), StringComparison.OrdinalIgnoreCase))
        {
            Default.NotifyChanged();
        }
    }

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

    private string? ResolveRouteFeatureId(string? routeOrUrl, DateTime? nowUtc)
    {
        if (HostFeatureMap.KeyOfRoute(FeatureGateCatalog.NormalizeRoute(routeOrUrl)) is { } routeKey
            && HostFeatureSource.Current(nowUtc)?.IsAllowed(routeKey) == false)
        {
            return HostFeatureSource.IdPrefix + routeKey;
        }

        if (!FeatureGateCatalog.TryGetFeatureIdForRoute(routeOrUrl, out var featureId, out var requiresExplicitGroupDisable))
        {
            return null;
        }

        if (requiresExplicitGroupDisable)
        {
            return this.IsGroupExplicitlyDisabled(featureId, realm: null, nowUtc) ? featureId : null;
        }

        if (this.IsFeatureAllowed(featureId, nowUtc))
        {
            return null;
        }

        // Closed for this host only: the page says what to do about it instead of "turned off by HNMO".
        return HostFeatureMap.Features.TryGetValue(featureId, out var hostKey)
            && HostFeatureSource.Current(nowUtc)?.IsAllowed(hostKey) == false
                ? HostFeatureSource.IdPrefix + hostKey
                : featureId;
    }

    private bool IsGroupExplicitlyDisabled(string? groupId, string? realm, DateTime? nowUtc)
    {
        var canonical = FeatureGateCatalog.NormalizeFeatureId(groupId);
        if (canonical is null || canonical.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var policy = this._policyEvaluator(nowUtc);
        if (ContainsNormalized(policy.GlobalDisable, canonical) || ContainsNormalized(policy.DisabledFeatures, canonical))
        {
            return true;
        }

        return this.IsPausedLocally(canonical, realm);
    }

    private bool IsPausedLocally(string canonicalFeatureId, string? realm)
    {
        var paused = this.ReadPausedState(realm).Set;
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

    private (IReadOnlyList<string> List, HashSet<string> Set) ReadPausedState(string? realmOverride)
    {
        if (this._hostPauseReader is { } reader)
        {
            var overridden = NormalizeFeatureList(reader());
            return (overridden, new HashSet<string>(overridden, StringComparer.Ordinal));
        }

        var realm = HnmoStateStore.NormalizeRealmKey(realmOverride ?? this._realmResolver?.Invoke());
        var basePath = this.ResolvePauseStatePath();
        var sharedPath = HnmoStateStore.ResolveSharedStateFilePath(basePath);
        var realmPath = HnmoStateStore.ResolveRealmStateFilePath(basePath, realm);
        var samePath = string.Equals(sharedPath, realmPath, StringComparison.OrdinalIgnoreCase);

        var (sharedExists, sharedWriteTicks, sharedLength) = ProbeFile(sharedPath);
        var (realmExists, realmWriteTicks, realmLength) = samePath ? (false, 0L, 0L) : ProbeFile(realmPath);

        if (string.IsNullOrWhiteSpace(realmOverride))
        {
            var generation = Volatile.Read(ref this._generation);
            lock (this._pauseCacheLock)
            {
                if (string.Equals(this._cachedPath, sharedPath, StringComparison.Ordinal)
                    && string.Equals(this._cachedRealm, realm, StringComparison.Ordinal)
                    && this._cachedSharedExists == sharedExists
                    && this._cachedSharedWriteTicks == sharedWriteTicks
                    && this._cachedSharedLength == sharedLength
                    && this._cachedRealmExists == realmExists
                    && this._cachedRealmWriteTicks == realmWriteTicks
                    && this._cachedRealmLength == realmLength
                    && this._cachedGeneration == generation)
                {
                    return (this._cachedPausedList, this._cachedPausedSet);
                }

                var loaded = LoadMergedHostPausedFeatures(sharedPath, realmPath, realm);
                var loadedSet = new HashSet<string>(loaded, StringComparer.Ordinal);
                this._cachedPath = sharedPath;
                this._cachedRealm = realm;
                this._cachedSharedExists = sharedExists;
                this._cachedSharedWriteTicks = sharedWriteTicks;
                this._cachedSharedLength = sharedLength;
                this._cachedRealmExists = realmExists;
                this._cachedRealmWriteTicks = realmWriteTicks;
                this._cachedRealmLength = realmLength;
                this._cachedGeneration = generation;
                this._cachedPausedList = loaded;
                this._cachedPausedSet = loadedSet;
                return (loaded, loadedSet);
            }
        }

        var uncached = LoadMergedHostPausedFeatures(sharedPath, realmPath, realm);
        return (uncached, new HashSet<string>(uncached, StringComparer.Ordinal));
    }

    private static (bool Exists, long WriteTicks, long Length) ProbeFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return (false, 0L, 0L);
        }

        try
        {
            var info = new FileInfo(path);
            return info.Exists ? (true, info.LastWriteTimeUtc.Ticks, info.Length) : (false, 0L, 0L);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, 0L, 0L);
        }
    }

    private static IReadOnlyList<string> LoadMergedHostPausedFeatures(
        string? sharedPath,
        string? realmPath,
        string realm)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // A file which is gone counts with its last good state, see LastGoodStateSection.
        if (!string.IsNullOrWhiteSpace(sharedPath))
        {
            AppendPausedFromFile(sharedPath, realm, result, seen);
        }

        if (!string.IsNullOrWhiteSpace(realmPath) && !string.Equals(sharedPath, realmPath, StringComparison.OrdinalIgnoreCase))
        {
            AppendPausedFromFile(realmPath, realm, result, seen);
        }

        return result;
    }

    private static void AppendPausedFromFile(string path, string realm, List<string> target, HashSet<string> seen)
    {
        try
        {
            if (LastGoodStateSection.Read(path, HostPauseSection) is not { ValueKind: JsonValueKind.Object } section)
            {
                return;
            }

            foreach (var prop in section.EnumerateObject())
            {
                if (string.Equals(prop.Name, "PauseFeatures", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.Array)
                {
                    AddArrayEntries(prop.Value, target, seen);
                }
                else if (string.Equals(prop.Name, "PauseFeaturesByRealm", StringComparison.OrdinalIgnoreCase)
                         && prop.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var realmEntry in prop.Value.EnumerateObject())
                    {
                        if (string.Equals(HnmoStateStore.NormalizeRealmKey(realmEntry.Name), realm, StringComparison.Ordinal)
                            && realmEntry.Value.ValueKind == JsonValueKind.Array)
                        {
                            AddArrayEntries(realmEntry.Value, target, seen);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Corrupted/locked local pause state must fail open to existing Hub policy rather than crash requests.
        }
    }

    private static void AddArrayEntries(JsonElement listElement, List<string> target, HashSet<string> seen)
    {
        foreach (var item in listElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var normalized = FeatureGateCatalog.NormalizeFeatureId(item.GetString());
            if (normalized is not null && seen.Add(normalized))
            {
                target.Add(normalized);
            }
        }
    }

    private string? ResolvePauseStatePath()
    {
        if (this._hostPauseStatePathProvider is not null)
        {
            return this._hostPauseStatePathProvider();
        }

        return ResolveDefaultPauseStatePath();
    }

    private static bool IsStrictDefaultOffPolicySwitchEnabled(EffectiveFeaturePolicyState policy, string canonical, DateTime? nowUtc)
    {
        if (!policy.IsVerified || policy.Status != FeaturePolicyStatus.Valid)
        {
            return false;
        }

        var utcNow = new DateTimeOffset(DateTime.SpecifyKind(nowUtc ?? DateTime.UtcNow, DateTimeKind.Utc), TimeSpan.Zero);
        if (policy.ExpiresAt is { } expiresAt && expiresAt <= utcNow)
        {
            return false;
        }

        if (ContainsWithParentPrefix(policy.GlobalDisable, canonical) || ContainsWithParentPrefix(policy.DisabledFeatures, canonical))
        {
            return false;
        }

        return ContainsNormalized(policy.EnabledFeatures, canonical);
    }

    private static bool ContainsWithParentPrefix(IReadOnlyList<string> items, string canonical)
    {
        if (ContainsNormalized(items, canonical))
        {
            return true;
        }

        var sep = canonical.IndexOf(':');
        return sep > 0 && ContainsNormalized(items, canonical[..sep]);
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

    private sealed class HostPauseState
    {
        public List<string> PauseFeatures { get; set; } = [];

        public Dictionary<string, List<string>>? PauseFeaturesByRealm { get; set; }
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
