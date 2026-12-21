// <copyright file="AdminHostBranding.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;

/// <summary>
/// Resolves and caches the configured host server name for Admin Panel page titles while sanitizing unsafe input and
/// leaving HNMO attribution intact.
/// </summary>
internal static class AdminHostBranding
{
    /// <summary>Maximum displayed host name length matching <see cref="GameNameConfiguration.Name"/>.</summary>
    internal const int MaxHostNameLength = 60;

    private static readonly Guid GameNamePlugInId = typeof(GameNamePlugIn).GUID;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(1);
    private static readonly ConditionalWeakTable<IPersistenceContextProvider, CachedHostName> HostNameCache = new();
    private static long _cacheEpoch;

    static AdminHostBranding()
    {
        PluginWriteOperations.PlugInConfigurationChanged += static pluginId =>
        {
            if (pluginId == GameNamePlugInId)
            {
                Invalidate();
            }
        };
    }

    /// <summary>Invalidates all cached host brand names (for example after branding or host settings save).</summary>
    public static void Invalidate() => Interlocked.Increment(ref _cacheEpoch);

    /// <summary>Strips ASCII/Unicode control characters and bidi formatting characters, then trims whitespace.</summary>
    /// <param name="value">Raw user input or persisted configuration string.</param>
    /// <returns>The sanitized string.</returns>
    public static string StripControlAndBidiChars(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return new string(value.Where(static c => !IsUnsafeControlOrBidi(c)).ToArray()).Trim();
    }

    /// <summary>Sanitizes and bounds a host brand name for safe display in document titles and headings.</summary>
    /// <param name="value">Raw configured host brand name.</param>
    /// <returns>A safe, non-empty host name capped to <see cref="MaxHostNameLength"/>.</returns>
    public static string SanitizeHostName(string? value)
    {
        var cleaned = StripControlAndBidiChars(value);
        if (cleaned.Length == 0)
        {
            return GameNameConfiguration.DefaultName;
        }

        if (cleaned.Length > MaxHostNameLength)
        {
            cleaned = cleaned[..MaxHostNameLength].TrimEnd();
        }

        return cleaned.Length > 0 ? cleaned : GameNameConfiguration.DefaultName;
    }

    /// <summary>Reads and caches the active host brand name from unified host settings or legacy <see cref="GameNamePlugIn"/>.</summary>
    /// <param name="services">The DI service provider.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sanitized non-empty display name of the host server.</returns>
    public static async Task<string> ResolveHostNameAsync(IServiceProvider? services, CancellationToken cancellationToken = default)
    {
        var featureGate = services?.GetService(typeof(IHubFeatureGate)) as IHubFeatureGate ?? HubFeatureGate.Default;
        if (!featureGate.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId))
        {
            return GameNameConfiguration.DefaultName;
        }

        var persistence = services?.GetService(typeof(IPersistenceContextProvider)) as IPersistenceContextProvider;
        var brandState = services?.GetService(typeof(HostBrandState)) as HostBrandState;
        if (services?.GetService(typeof(IHostSettingsService)) is IHostSettingsService hostSettings
            && HasConfiguredHostSettings(hostSettings))
        {
            var snapshot = await HostBrandResolver.LoadAsync(hostSettings, persistence, brandState, featureGate, cancellationToken).ConfigureAwait(false);
            return SanitizeHostName(snapshot.EffectiveName);
        }

        if (brandState?.Current is { } cachedSnapshot)
        {
            return SanitizeHostName(cachedSnapshot.EffectiveName);
        }

        if (persistence is null)
        {
            return GameNameConfiguration.DefaultName;
        }

        var epoch = Volatile.Read(ref _cacheEpoch);
        var now = DateTimeOffset.UtcNow;
        if (HostNameCache.TryGetValue(persistence, out var cached)
            && cached.Epoch == epoch
            && now < cached.ExpiresAtUtc)
        {
            return cached.HostName;
        }

        if (SharedPlugInSettingsRegistry.Current is null)
        {
            try
            {
                // Unit tests often pass Mock.Of<IPersistenceContextProvider>(), where CreateNewTypedContext returns null.
                using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
                if (context is null)
                {
                    return GameNameConfiguration.DefaultName;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                return GameNameConfiguration.DefaultName;
            }
        }

        var settings = await PlugInSettings.ReadActiveAsync<GameNameConfiguration>(persistence, typeof(GameNamePlugIn), cancellationToken).ConfigureAwait(false);
        var resolved = SanitizeHostName(settings?.Name);
        if (!cancellationToken.IsCancellationRequested && Volatile.Read(ref _cacheEpoch) == epoch)
        {
            HostNameCache.AddOrUpdate(persistence, new CachedHostName(resolved, epoch, DateTimeOffset.UtcNow + CacheDuration));
        }

        return resolved;
    }

    /// <summary>Formats the browser document title for an Admin Panel screen.</summary>
    /// <param name="hostName">The resolved host server name.</param>
    /// <param name="pageTitle">Optional subpage title; empty uses the localized Admin suffix.</param>
    /// <returns>Formatted browser document title.</returns>
    public static string FormatDocumentTitle(string hostName, string? pageTitle = null)
    {
        var effectiveHost = SanitizeHostName(hostName);
        var effectivePage = StripControlAndBidiChars(pageTitle);
        return effectivePage.Length == 0
            ? $"{effectiveHost} — {Resources.NavAdmin}"
            : $"{effectiveHost}: {effectivePage}";
    }

    private static bool HasConfiguredHostSettings(IHostSettingsService service)
    {
        if (!string.IsNullOrWhiteSpace(service.SettingsFilePath))
        {
            return true;
        }

        try
        {
            return service.Load() is not null;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private static bool IsUnsafeControlOrBidi(char c) =>
        char.IsControl(c)
        || c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u061C';

    private sealed record CachedHostName(string HostName, long Epoch, DateTimeOffset ExpiresAtUtc);
}
