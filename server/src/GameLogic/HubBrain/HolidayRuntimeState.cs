// <copyright file="HolidayRuntimeState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.HubBrain;

using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Persists and evaluates the active Hub holiday pack multipliers so EXP and drop rates
/// require explicit host opt-in (<see cref="HubBrainSettingsStore.HubBrainHostSettings.HolidayOptIn"/>)
/// and automatically revert to vanilla (<c>1.0f</c>) once <c>EndUtc</c> passes, including across restarts.
/// </summary>
public static class HolidayRuntimeState
{
    /// <summary>Section key inside <see cref="HnmoStateStore"/>.</summary>
    public const string SectionKey = "holidayRuntime";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Lock Gate = new();
    private static volatile PersistedHolidayState? _cachedDefault;
    private static bool? _cachedHostOptIn;
    private static string? _defaultStateFileOverride;
    private static string? _defaultSettingsFileOverride;

    /// <summary>Persisted holiday schedule window and rate multipliers.</summary>
    public sealed class PersistedHolidayState
    {
        /// <summary>Gets or sets a value indicating whether a verified holiday pack is stored.</summary>
        public bool IsActive { get; set; }

        /// <summary>Gets or sets the holiday preset identifier.</summary>
        public string HolidayId { get; set; } = string.Empty;

        /// <summary>Gets or sets the target realm key.</summary>
        public string RealmKey { get; set; } = string.Empty;

        /// <summary>Gets or sets the monotonic pack revision.</summary>
        public long Revision { get; set; }

        /// <summary>Gets or sets the holiday start timestamp (UTC).</summary>
        public DateTimeOffset StartUtc { get; set; }

        /// <summary>Gets or sets the holiday end timestamp (UTC).</summary>
        public DateTimeOffset EndUtc { get; set; }

        /// <summary>Gets or sets the pack lease expiration timestamp (UTC).</summary>
        public DateTimeOffset ExpiresAtUtc { get; set; }

        /// <summary>Gets or sets the EXP multiplier.</summary>
        public double ExperienceMultiplier { get; set; } = 1.0;

        /// <summary>Gets or sets the item drop multiplier.</summary>
        public double ItemDropMultiplier { get; set; } = 1.0;

        /// <summary>Gets or sets the Zen drop multiplier.</summary>
        public double ZenDropMultiplier { get; set; } = 1.0;

        /// <summary>Builds an active <see cref="HolidayPackSnapshot"/> when the Hub is temporarily unreachable.</summary>
        public HolidayPackSnapshot ToUnreachableHubSnapshot() => new()
        {
            RealmKey = this.RealmKey,
            IsActive = true,
            Revision = this.Revision,
            StatusEn = $"Holiday '{this.HolidayId}' continues (Hub unreachable).",
            StatusVi = $"Sự kiện '{this.HolidayId}' tiếp tục chạy (tạm mất kết nối Hub).",
        };
    }

    /// <summary>Persists or clears the active holiday multipliers from a verified <see cref="HolidayPackSnapshot"/>.</summary>
    /// <param name="snapshot">The verified snapshot (or vanilla fallback).</param>
    /// <param name="stateFile">Optional state file path override.</param>
    public static void ActivateFromVerifiedSnapshot(HolidayPackSnapshot snapshot, string? stateFile = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var next = snapshot.IsActive && snapshot.Payload is { } p
            ? new PersistedHolidayState
            {
                IsActive = true,
                HolidayId = p.HolidayId,
                RealmKey = snapshot.RealmKey,
                Revision = p.Revision,
                StartUtc = p.StartUtc,
                EndUtc = p.EndUtc,
                ExpiresAtUtc = p.ExpiresAtUtc,
                ExperienceMultiplier = p.ExperienceMultiplier,
                ItemDropMultiplier = p.ItemDropMultiplier,
                ZenDropMultiplier = p.ZenDropMultiplier,
            }
            : new PersistedHolidayState { IsActive = false };

        WriteState(next, stateFile);
    }

    /// <summary>Gets the active holiday EXP multiplier (<c>1.0f</c> when off, unopted, or expired).</summary>
    public static float GetExperienceMultiplier(
        DateTimeOffset? nowUtc = null,
        string? stateFile = null,
        string? settingsFile = null)
        => GetActiveRates(nowUtc, stateFile, settingsFile).ExperienceMultiplier;

    /// <summary>Gets the active holiday drop multipliers (<c>1.0f, 1.0f</c> when off, unopted, or expired).</summary>
    public static (float ItemDropMultiplier, float ZenDropMultiplier) GetDropMultipliers(
        DateTimeOffset? nowUtc = null,
        string? stateFile = null,
        string? settingsFile = null)
    {
        var rates = GetActiveRates(nowUtc, stateFile, settingsFile);
        return (rates.ItemDropMultiplier, rates.ZenDropMultiplier);
    }

    /// <summary>Gets the active holiday EXP, item drop, and Zen drop multipliers.</summary>
    public static (float ExperienceMultiplier, float ItemDropMultiplier, float ZenDropMultiplier) GetActiveRates(
        DateTimeOffset? nowUtc = null,
        string? stateFile = null,
        string? settingsFile = null)
    {
        if (!IsHostOptInEnabled(stateFile, settingsFile))
        {
            return (1.0f, 1.0f, 1.0f);
        }

        var state = LoadCore(stateFile);
        if (state is null || !state.IsActive)
        {
            return (1.0f, 1.0f, 1.0f);
        }

        var utcNow = nowUtc ?? DateTimeOffset.UtcNow;
        if (utcNow < state.StartUtc)
        {
            return (1.0f, 1.0f, 1.0f);
        }

        if (utcNow >= state.EndUtc || utcNow >= state.ExpiresAtUtc)
        {
            WriteState(new PersistedHolidayState { IsActive = false }, stateFile);
            return (1.0f, 1.0f, 1.0f);
        }

        return (
            (float)state.ExperienceMultiplier,
            (float)state.ItemDropMultiplier,
            (float)state.ZenDropMultiplier);
    }

    /// <summary>Returns the currently active holiday state if opted in and within window; otherwise <see langword="null"/>.</summary>
    public static PersistedHolidayState? GetActiveSnapshot(
        DateTimeOffset? nowUtc = null,
        string? stateFile = null,
        string? settingsFile = null)
    {
        if (!IsHostOptInEnabled(stateFile, settingsFile))
        {
            return null;
        }

        var state = LoadCore(stateFile);
        if (state is null || !state.IsActive)
        {
            return null;
        }

        var utcNow = nowUtc ?? DateTimeOffset.UtcNow;
        if (utcNow < state.StartUtc)
        {
            return null;
        }

        if (utcNow >= state.EndUtc || utcNow >= state.ExpiresAtUtc)
        {
            WriteState(new PersistedHolidayState { IsActive = false }, stateFile);
            return null;
        }

        return state;
    }

    /// <summary>Stops any running holiday immediately and clears its persisted runtime state.</summary>
    public static void StopNow(string? stateFile = null)
    {
        WriteState(new PersistedHolidayState { IsActive = false }, stateFile);
        NotifySettingsChanged();
    }

    /// <summary>Invalidates the cached host opt-in flag after <c>hub-brain-settings.json</c> changes.</summary>
    public static void NotifySettingsChanged()
    {
        lock (Gate)
        {
            _cachedHostOptIn = null;
        }
    }

    /// <summary>Clears the in-memory cache (simulating a server restart) and restores default paths.</summary>
    public static void ResetCacheForTests()
    {
        lock (Gate)
        {
            _cachedDefault = null;
            _cachedHostOptIn = null;
            _defaultStateFileOverride = null;
            _defaultSettingsFileOverride = null;
        }
    }

    /// <summary>Clears only the in-memory cached state while keeping test file overrides (simulating a restart).</summary>
    public static void ClearInMemoryCacheOnlyForTests()
    {
        lock (Gate)
        {
            _cachedDefault = null;
            _cachedHostOptIn = null;
        }
    }

    /// <summary>Redirects default state and settings paths for isolated tests until disposed.</summary>
    public static IDisposable OverrideDefaultFilesForTests(string stateFile, string settingsFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFile);
        lock (Gate)
        {
            _defaultStateFileOverride = stateFile;
            _defaultSettingsFileOverride = settingsFile;
            _cachedDefault = null;
        }

        return new TestOverrideScope();
    }

    private static bool IsHostOptInEnabled(string? stateFile, string? settingsFile)
    {
        lock (Gate)
        {
            if (stateFile is null && settingsFile is null && _cachedHostOptIn is { } cached)
            {
                return cached;
            }

            var effectiveSettings = ResolveSettingsPath(settingsFile, stateFile);
            var enabled = HubBrainSettingsStore.TryLoad(effectiveSettings, out var hostSettings) && hostSettings.HolidayOptIn;
            if (stateFile is null && settingsFile is null)
            {
                _cachedHostOptIn = enabled;
            }

            return enabled;
        }
    }

    private static PersistedHolidayState? LoadCore(string? stateFile)
    {
        lock (Gate)
        {
            if (stateFile is null && _cachedDefault is { } cached)
            {
                return cached;
            }

            var effectiveFile = ResolveStorePath(stateFile);
            var store = HnmoStateStore.Open(effectiveFile);
            var loaded = store?.ReadSection<PersistedHolidayState>(SectionKey, JsonOptions) ?? new PersistedHolidayState();
            if (stateFile is null)
            {
                _cachedDefault = loaded;
            }

            return loaded;
        }
    }

    private static void WriteState(PersistedHolidayState next, string? stateFile)
    {
        lock (Gate)
        {
            var effectiveFile = ResolveStorePath(stateFile);
            var store = HnmoStateStore.Open(effectiveFile);
            if (store is not null)
            {
                lock (store.SyncRoot)
                {
                    store.WriteSection(SectionKey, next, JsonOptions);
                }
            }

            if (stateFile is null || PathsEqual(effectiveFile, ResolveStorePath(null)))
            {
                _cachedDefault = next;
            }
        }
    }

    private static string ResolveStorePath(string? stateFile)
        => !string.IsNullOrWhiteSpace(stateFile)
            ? stateFile
            : (!string.IsNullOrWhiteSpace(_defaultStateFileOverride) ? _defaultStateFileOverride : HnmoStateStore.StateFileName);

    private static string ResolveSettingsPath(string? settingsFile, string? stateFile)
    {
        if (!string.IsNullOrWhiteSpace(settingsFile))
        {
            return settingsFile;
        }

        if (!string.IsNullOrWhiteSpace(_defaultSettingsFileOverride))
        {
            return _defaultSettingsFileOverride;
        }

        return HubBrainSettingsStore.ResolvePathNextToStateFile(ResolveStorePath(stateFile))
            ?? HubBrainSettingsStore.DefaultFileName;
    }

    private static bool PathsEqual(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed class TestOverrideScope : IDisposable
    {
        public void Dispose() => ResetCacheForTests();
    }
}
