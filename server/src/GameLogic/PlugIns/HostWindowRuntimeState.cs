// <copyright file="HostWindowRuntimeState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Text.Json;
using System.Threading;

/// <summary>
/// Persists and applies runtime host-window toggles backed by <see cref="HnmoStateStore"/> (<c>hostWindow</c> section).
/// </summary>
public static class HostWindowRuntimeState
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "hostWindow";

    /// <summary>Experience multiplier applied when <see cref="HostWindowToggleState.WeekendBoost"/> is enabled.</summary>
    public const float WeekendBoostExperienceMultiplier = 2.0f;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false, PropertyNameCaseInsensitive = true };
    private static readonly Lock Gate = new();
    private static HostWindowToggleState? _cachedDefault;
    private static string? _defaultStateFileOverride;

    /// <summary>Loads the persisted toggle state for <paramref name="stateFile"/> (or the default season store when <c>null</c>).</summary>
    /// <param name="stateFile">Optional state file path override (used in isolated tests).</param>
    /// <returns>A snapshot copy of the current <see cref="HostWindowToggleState"/>.</returns>
    public static HostWindowToggleState Load(string? stateFile = null)
    {
        lock (Gate)
        {
            if (stateFile is null && _cachedDefault is not null)
            {
                return Clone(_cachedDefault);
            }

            var effectiveFile = ResolveStorePath(stateFile);
            var store = HnmoStateStore.Open(effectiveFile);
            var loaded = store?.ReadSection<HostWindowToggleState>(SectionKey, JsonOptions) ?? new HostWindowToggleState();
            if (stateFile is null)
            {
                _cachedDefault = Clone(loaded);
            }

            return Clone(loaded);
        }
    }

    /// <summary>Persists and activates <see cref="HostWindowToggleState.MaintenanceMode"/>.</summary>
    /// <param name="enabled">Desired maintenance mode state.</param>
    /// <param name="stateFile">Optional state file path override.</param>
    /// <returns>The updated <see cref="HostWindowToggleState"/>.</returns>
    public static HostWindowToggleState SetMaintenanceMode(bool enabled, string? stateFile = null)
        => Update(
            state =>
            {
                state.MaintenanceMode = enabled;
                state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            },
            stateFile);

    /// <summary>Persists and activates <see cref="HostWindowToggleState.WeekendBoost"/>.</summary>
    /// <param name="enabled">Desired weekend 2x EXP boost state.</param>
    /// <param name="stateFile">Optional state file path override.</param>
    /// <returns>The updated <see cref="HostWindowToggleState"/>.</returns>
    public static HostWindowToggleState SetWeekendBoost(bool enabled, string? stateFile = null)
        => Update(
            state =>
            {
                state.WeekendBoost = enabled;
                state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            },
            stateFile);

    /// <summary>Gets whether maintenance mode is currently active.</summary>
    /// <param name="stateFile">Optional state file path override.</param>
    /// <returns><c>true</c> if maintenance mode is active; otherwise <c>false</c>.</returns>
    public static bool IsMaintenanceModeActive(string? stateFile = null)
        => Load(stateFile).MaintenanceMode;

    /// <summary>Gets the active host-window experience multiplier (<c>2.0f</c> when weekend boost is on, else <c>1.0f</c>).</summary>
    /// <param name="stateFile">Optional state file path override.</param>
    /// <returns>The experience rate multiplier.</returns>
    public static float GetExperienceMultiplier(string? stateFile = null)
        => Load(stateFile).WeekendBoost ? WeekendBoostExperienceMultiplier : 1.0f;

    /// <summary>Clears the in-memory cache and any test store override so tests reload cleanly from disk.</summary>
    public static void ResetCacheForTests()
    {
        lock (Gate)
        {
            _cachedDefault = null;
            _defaultStateFileOverride = null;
        }
    }

    /// <summary>Redirects the default state file path for isolated tests until disposed.</summary>
    /// <param name="stateFile">The temporary state file path.</param>
    /// <returns>A disposable scope restoring the default state file path.</returns>
    public static IDisposable OverrideDefaultStateFileForTests(string stateFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateFile);
        lock (Gate)
        {
            _defaultStateFileOverride = stateFile;
            _cachedDefault = null;
        }

        return new TestOverrideScope();
    }

    private static string ResolveStorePath(string? stateFile)
        => !string.IsNullOrWhiteSpace(stateFile)
            ? stateFile
            : (!string.IsNullOrWhiteSpace(_defaultStateFileOverride) ? _defaultStateFileOverride : HnmoStateStore.StateFileName);

    private static HostWindowToggleState Update(Action<HostWindowToggleState> mutate, string? stateFile)
    {
        lock (Gate)
        {
            var store = HnmoStateStore.Open(ResolveStorePath(stateFile));
            HostWindowToggleState current;
            if (store is not null)
            {
                lock (store.SyncRoot)
                {
                    current = store.ReadSection<HostWindowToggleState>(SectionKey, JsonOptions) ?? new HostWindowToggleState();
                    mutate(current);
                    store.WriteSection(SectionKey, current, JsonOptions);
                }
            }
            else
            {
                current = new HostWindowToggleState();
                mutate(current);
            }

            if (stateFile is null)
            {
                _cachedDefault = Clone(current);
            }

            return Clone(current);
        }
    }

    private static HostWindowToggleState Clone(HostWindowToggleState source) => new()
    {
        MaintenanceMode = source.MaintenanceMode,
        WeekendBoost = source.WeekendBoost,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };

    private sealed class TestOverrideScope : IDisposable
    {
        public void Dispose() => ResetCacheForTests();
    }
}
