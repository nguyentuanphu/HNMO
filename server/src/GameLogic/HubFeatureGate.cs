// <copyright file="HubFeatureGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.PlugIns;
using HNMO.Security.Core;

/// <summary>
/// Runtime feature availability gate combining Hub-signed policy (<see cref="DeveloperHub.EvaluateFeaturePolicy"/>)
/// with disable-only host-side feature pauses persisted in <c>save/hnmo-state.json</c>.
/// </summary>
public interface IHubFeatureGate
{
    /// <summary>Occurs when Hub policy updates or host-side local pauses change runtime availability.</summary>
    event EventHandler? FeatureAvailabilityChanged;

    /// <summary>Evaluates the authoritative Hub policy at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">Optional UTC timestamp override (defaults to current UTC).</param>
    /// <returns>The effective policy state.</returns>
    EffectiveFeaturePolicyState EvaluatePolicy(DateTime? nowUtc = null);

    /// <summary>Determines whether <paramref name="featureId"/> is permitted at runtime after Hub policy and host pauses.</summary>
    /// <param name="featureId">Feature or sub-feature identifier (aliases supported).</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns><see langword="true"/> if allowed; <see langword="false"/> when Hub-killed, gated out, or host-paused.</returns>
    bool IsFeatureAllowed(string? featureId, DateTime? nowUtc = null);

    /// <summary>Determines whether an AdminPanel route is permitted under current Hub policy and host pauses.</summary>
    /// <param name="route">AdminPanel relative route or URL.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns><see langword="true"/> if unmapped (primary admin/core) or mapped feature is allowed; otherwise <see langword="false"/>.</returns>
    bool IsRouteAllowed(string? route, DateTime? nowUtc = null);

    /// <summary>Gets the canonical normalized list of locally paused feature identifiers.</summary>
    /// <returns>Normalized paused feature identifiers.</returns>
    IReadOnlyList<string> GetHostPausedFeatures();

    /// <summary>Saves disable-only host-side feature pauses and notifies subscribers.</summary>
    /// <param name="rawFeatures">Feature or sub-feature identifiers to pause.</param>
    /// <param name="stateFilePath">Optional state file path override.</param>
    void SetHostPausedFeatures(IEnumerable<string> rawFeatures, string? stateFilePath = null);
}

/// <summary>
/// Unified runtime feature gate combining cryptographically verified <see cref="DeveloperHub"/> policy with
/// disable-only local host pauses stored under <see cref="HostPauseSection"/> in <c>save/hnmo-state.json</c>.
/// Host pauses can never unlock a feature disabled or unentitled by the Hub.
/// </summary>
public sealed class HubFeatureGate : IHubFeatureGate
{
    /// <summary>Section name in <c>save/hnmo-state.json</c> holding disable-only local host feature pauses.</summary>
    public const string HostPauseSection = "hostFeaturePauses";

    private static readonly JsonSerializerOptions ReadJsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly Func<DateTime?, EffectiveFeaturePolicyState> _policyEvaluator;
    private readonly Func<string?>? _pauseStatePathResolver;
    private readonly Func<IReadOnlyList<string>>? _hostPauseReader;

    /// <summary>Initializes a new instance of the <see cref="HubFeatureGate"/> class.</summary>
    /// <param name="policyEvaluator">Optional Hub policy evaluator override (defaults to <see cref="DeveloperHub.EvaluateFeaturePolicy"/>).</param>
    /// <param name="pauseStatePathResolver">Optional <c>hnmo-state.json</c> path resolver (defaults to <see cref="ResolveDefaultPauseStatePath"/>).</param>
    /// <param name="hostPauseReader">Optional in-memory host-pause list supplier (tests).</param>
    /// <param name="subscribeToDeveloperHub">Whether to forward <see cref="DeveloperHub.FeaturePolicyChanged"/> into <see cref="FeatureAvailabilityChanged"/>.</param>
    public HubFeatureGate(
        Func<DateTime?, EffectiveFeaturePolicyState>? policyEvaluator = null,
        Func<string?>? pauseStatePathResolver = null,
        Func<IReadOnlyList<string>>? hostPauseReader = null,
        bool subscribeToDeveloperHub = true)
    {
        this._policyEvaluator = policyEvaluator ?? (utc => DeveloperHub.EvaluateFeaturePolicy(utc));
        this._pauseStatePathResolver = pauseStatePathResolver ?? ResolveDefaultPauseStatePath;
        this._hostPauseReader = hostPauseReader;
        if (subscribeToDeveloperHub)
        {
            var weakSelf = new WeakReference<HubFeatureGate>(this);
            void OnHubPolicyChanged(object? sender, EffectiveFeaturePolicyState _)
            {
                if (weakSelf.TryGetTarget(out var gate))
                {
                    gate.RaiseAvailabilityChanged();
                }
                else
                {
                    DeveloperHub.FeaturePolicyChanged -= OnHubPolicyChanged;
                }
            }

            DeveloperHub.FeaturePolicyChanged += OnHubPolicyChanged;
        }
    }

    /// <inheritdoc />
    public event EventHandler? FeatureAvailabilityChanged;

    /// <summary>Gets the process-wide default runtime feature gate.</summary>
    public static HubFeatureGate Default { get; } = new(subscribeToDeveloperHub: true);

    /// <summary>Optional <c>hnmo-state.json</c> path override for isolated tests exercising <see cref="Default"/>.</summary>
    internal static Func<string?>? DefaultPauseStatePathOverrideForTests { get; set; }

    /// <summary>Resolves the default <c>save/hnmo-state.json</c> path used for local host feature pauses.</summary>
    /// <returns>The resolved path.</returns>
    public static string? ResolveDefaultPauseStatePath()
    {
        if (DefaultPauseStatePathOverrideForTests is { } overrideFn)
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

            var normalized = SecurityLicenseParser.NormalizeFeatureId(raw);
            if (normalized is not null && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public EffectiveFeaturePolicyState EvaluatePolicy(DateTime? nowUtc = null)
        => this._policyEvaluator(nowUtc);

    /// <inheritdoc />
    public bool IsFeatureAllowed(string? featureId, DateTime? nowUtc = null)
    {
        var canonical = SecurityLicenseParser.NormalizeFeatureId(featureId);
        if (canonical is null)
        {
            return false;
        }

        if (!this.EvaluatePolicy(nowUtc).IsFeatureAllowed(canonical))
        {
            return false;
        }

        return !IsPausedByHost(canonical, this.GetHostPausedFeatures());
    }

    /// <inheritdoc />
    public bool IsRouteAllowed(string? route, DateTime? nowUtc = null)
    {
        if (!FeaturePolicyMap.TryGetRouteFeatureId(route, out var featureId))
        {
            return true;
        }

        return this.IsFeatureAllowed(featureId, nowUtc);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetHostPausedFeatures()
    {
        if (this._hostPauseReader is { } reader)
        {
            return NormalizeFeatureList(reader());
        }

        var path = this._pauseStatePathResolver?.Invoke();
        if (string.IsNullOrWhiteSpace(path))
        {
            return [];
        }

        try
        {
            var section = HnmoStateStore.Open(path)?.ReadSection<HostPauseState>(HostPauseSection, ReadJsonOptions);
            return NormalizeFeatureList(section?.PauseFeatures);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <inheritdoc />
    public void SetHostPausedFeatures(IEnumerable<string> rawFeatures, string? stateFilePath = null)
    {
        var normalized = NormalizeFeatureList(rawFeatures).ToList();
        var path = string.IsNullOrWhiteSpace(stateFilePath) ? this._pauseStatePathResolver?.Invoke() : stateFilePath;
        if (!string.IsNullOrWhiteSpace(path))
        {
            HnmoStateStore.Open(path)?.WriteSection(
                HostPauseSection,
                new HostPauseState { PauseFeatures = normalized },
                JsonSerializerOptions.Default);
        }

        this.RaiseAvailabilityChanged();
        if (!ReferenceEquals(this, Default) && string.Equals(path, ResolveDefaultPauseStatePath(), StringComparison.OrdinalIgnoreCase))
        {
            Default.RaiseAvailabilityChanged();
        }
    }

    /// <summary>Notifies listeners subscribed to this gate instance (for example after external store updates).</summary>
    public void NotifyChanged() => this.RaiseAvailabilityChanged();

    /// <summary>Binds a <see cref="PlugInManager"/> to this unified gate so policy/pause changes deactivate or re-enable plugins live.</summary>
    /// <param name="plugInManager">Target plugin manager.</param>
    /// <returns>An <see cref="IDisposable"/> subscription handle.</returns>
    public IDisposable BindPlugInManager(PlugInManager plugInManager)
        => FeaturePolicyMap.BindToHubFeatureGate(plugInManager, this);

    internal static bool IsPausedByHost(string canonicalFeatureId, IReadOnlyList<string> pausedFeatures)
    {
        if (pausedFeatures.Count == 0)
        {
            return false;
        }

        var sep = canonicalFeatureId.IndexOf(':');
        var parentId = sep > 0 ? canonicalFeatureId[..sep] : null;
        for (int i = 0; i < pausedFeatures.Count; i++)
        {
            var paused = SecurityLicenseParser.NormalizeFeatureId(pausedFeatures[i]);
            if (paused is null)
            {
                continue;
            }

            if (string.Equals(paused, canonicalFeatureId, StringComparison.Ordinal)
                || (parentId is not null && string.Equals(paused, parentId, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private void RaiseAvailabilityChanged() => this.FeatureAvailabilityChanged?.Invoke(this, EventArgs.Empty);

    private sealed class HostPauseState
    {
        public List<string> PauseFeatures { get; set; } = [];
    }
}
