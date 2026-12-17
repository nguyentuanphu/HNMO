// <copyright file="HostBrandResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Notifies AdminPanel layout components when the host changes shared brand identity on <c>/brand</c>.
/// </summary>
public sealed class HostBrandState
{
    /// <summary>Raised after the shared host brand settings or logo are saved.</summary>
    public event Action? Changed;

    /// <summary>Signals all listeners that the shared brand changed.</summary>
    public void NotifyChanged() => this.Changed?.Invoke();
}

/// <summary>
/// Resolved snapshot of the unified host brand across AdminPanel, Website, Web Game, Launcher, and Host Window.
/// </summary>
/// <param name="Settings">The owning <see cref="HostSettings"/>.</param>
/// <param name="Brand">The unified <see cref="HostBrandSettings"/>.</param>
/// <param name="EffectiveName">Public display name (trimmed or default).</param>
/// <param name="Monogram">Single-character initial for emblem badges.</param>
/// <param name="AdminLogoUrl">Logo URL safe for AdminPanel rendering (uses <c>/api/website/brand-logo</c> when uploaded).</param>
/// <param name="WebsiteLogoUrl">Logo URL safe for Bridge/Website rendering (uses <c>/website/brand-logo</c> when uploaded).</param>
/// <param name="MigratedFromSeasonSix">Whether legacy Season 6.3 settings were migrated during load.</param>
public sealed record HostBrandSnapshot(
    HostSettings Settings,
    HostBrandSettings Brand,
    string EffectiveName,
    string Monogram,
    string AdminLogoUrl,
    string WebsiteLogoUrl,
    bool MigratedFromSeasonSix);

/// <summary>
/// Loads, migrates (from Season 6.3 <see cref="GameNameConfiguration"/> once when unset),
/// persists, and syncs the unified <see cref="HostBrandSettings"/>.
/// </summary>
public static class HostBrandResolver
{
    /// <summary>Resolves the active settings file path.</summary>
    /// <param name="hostSettingsService">Optional registered settings service.</param>
    /// <returns>The full settings JSON file path.</returns>
    public static string ResolveSettingsPath(IHostSettingsService? hostSettingsService) =>
        hostSettingsService is { SettingsFilePath.Length: > 0 }
            ? hostSettingsService.SettingsFilePath
            : HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);

    /// <summary>
    /// Loads unified host brand settings, automatically migrating Season 6.3's <see cref="GameNameConfiguration"/>
    /// once when shared brand is still unset.
    /// </summary>
    /// <param name="hostSettingsService">Optional settings service.</param>
    /// <param name="persistence">Optional database persistence provider.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved <see cref="HostBrandSnapshot"/>.</returns>
    public static async Task<HostBrandSnapshot> LoadAsync(
        IHostSettingsService? hostSettingsService,
        IPersistenceContextProvider? persistence,
        CancellationToken cancellationToken = default)
    {
        var settingsPath = ResolveSettingsPath(hostSettingsService);
        var hasHostSettings = hostSettingsService is not null;
        var settings = hasHostSettings
            ? SafeLoadSettings(hostSettingsService, settingsPath)
            : new HostSettings();
        settings.Brand ??= new HostBrandSettings();

        var migrated = false;
        GameNameConfiguration? legacy = null;
        if (persistence is not null)
        {
            legacy = await ReadSeasonSixConfigSafeAsync(persistence, cancellationToken).ConfigureAwait(false);
        }

        if (legacy is not null
            && !settings.Brand.MigratedFromSeasonSix
            && string.IsNullOrWhiteSpace(settings.Brand.Name)
            && hasHostSettings)
        {
            migrated = settings.ApplySeasonSixBrandMigration(
                legacy.Name,
                legacy.ShortDescription,
                legacy.LogoUrl,
                legacy.AccentColor,
                legacy.BackgroundColor,
                legacy.PanelColor,
                legacy.TextColor,
                legacy.WebsiteLink,
                legacy.DiscordLink,
                legacy.ZaloLink,
                legacy.FacebookLink);
            if (migrated)
            {
                await TryPersistAsync(hostSettingsService, settingsPath, settings, cancellationToken).ConfigureAwait(false);
            }
        }

        // If shared brand is still blank (e.g. unit tests with DB only and no settings service), fall back safely to S6.3 values.
        var brand = settings.Brand.Clone();
        if (string.IsNullOrWhiteSpace(brand.Name) && legacy is not null)
        {
            if (!string.IsNullOrWhiteSpace(legacy.Name))
            {
                brand.Name = legacy.Name.Trim();
            }

            if (string.IsNullOrWhiteSpace(brand.ShortDescription) && !string.IsNullOrWhiteSpace(legacy.ShortDescription))
            {
                brand.ShortDescription = legacy.ShortDescription.Trim();
            }

            if (string.IsNullOrWhiteSpace(brand.LogoUrl) && string.IsNullOrWhiteSpace(brand.LogoFileName) && !string.IsNullOrWhiteSpace(legacy.LogoUrl))
            {
                brand.LogoUrl = legacy.LogoUrl.Trim();
            }

            if (string.IsNullOrWhiteSpace(brand.AccentColor))
            {
                brand.AccentColor = legacy.AccentColor?.Trim() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(brand.BackgroundColor))
            {
                brand.BackgroundColor = legacy.BackgroundColor?.Trim() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(brand.PanelColor))
            {
                brand.PanelColor = legacy.PanelColor?.Trim() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(brand.TextColor))
            {
                brand.TextColor = legacy.TextColor?.Trim() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(brand.WebsiteLink))
            {
                brand.WebsiteLink = legacy.WebsiteLink?.Trim() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(brand.DiscordLink))
            {
                brand.DiscordLink = legacy.DiscordLink?.Trim() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(brand.ZaloLink))
            {
                brand.ZaloLink = legacy.ZaloLink?.Trim() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(brand.FacebookLink))
            {
                brand.FacebookLink = legacy.FacebookLink?.Trim() ?? string.Empty;
            }
        }

        var hasStoredLogo = !string.IsNullOrWhiteSpace(brand.LogoFileName)
            && HostBrandLogoProcessor.TryLoadLogo(settingsPath, brand.LogoFileName) is not null;

        var adminLogo = hasStoredLogo
            ? (string.IsNullOrWhiteSpace(brand.LogoVersion) ? "/api/website/brand-logo" : $"/api/website/brand-logo?v={Uri.EscapeDataString(brand.LogoVersion.Trim())}")
            : SafeLogoUrl(brand.LogoUrl);

        var websiteLogo = hasStoredLogo
            ? (string.IsNullOrWhiteSpace(brand.LogoVersion) ? "/website/brand-logo" : $"/website/brand-logo?v={Uri.EscapeDataString(brand.LogoVersion.Trim())}")
            : SafeLogoUrl(brand.LogoUrl);

        return new HostBrandSnapshot(
            settings,
            brand,
            brand.EffectiveName,
            brand.Monogram,
            adminLogo,
            websiteLogo,
            migrated);
    }

    /// <summary>
    /// Saves updated unified brand settings (and optionally syncs to Season 6.3's <see cref="GameNamePlugIn"/> row).
    /// </summary>
    /// <param name="hostSettingsService">Optional host settings service.</param>
    /// <param name="persistence">Optional database persistence provider.</param>
    /// <param name="pluginOperations">Optional plug-in write operations.</param>
    /// <param name="updatedBrand">The updated brand configuration.</param>
    /// <param name="pendingUploadedLogo">Optional processed uploaded logo file name and bytes.</param>
    /// <param name="removeUploadedLogo">Whether to delete any stored logo file.</param>
    /// <param name="notifier">Optional notifier to refresh active AdminPanel header components.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated <see cref="HostBrandSnapshot"/>.</returns>
    public static async Task<HostBrandSnapshot> SaveAsync(
        IHostSettingsService? hostSettingsService,
        IPersistenceContextProvider? persistence,
        PluginWriteOperations? pluginOperations,
        HostBrandSettings updatedBrand,
        (string FileName, byte[] Bytes)? pendingUploadedLogo,
        bool removeUploadedLogo,
        HostBrandState? notifier = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedBrand);
        var settingsPath = ResolveSettingsPath(hostSettingsService);
        var settings = SafeLoadSettings(hostSettingsService, settingsPath);
        settings.Brand ??= new HostBrandSettings();

        var target = updatedBrand.Clone();
        target.Name = target.Name.Trim();
        target.ShortDescription = target.ShortDescription.Trim();
        target.WebsiteLink = target.WebsiteLink.Trim();
        target.DiscordLink = target.DiscordLink.Trim();
        target.ZaloLink = target.ZaloLink.Trim();
        target.FacebookLink = target.FacebookLink.Trim();
        target.LogoUrl = target.LogoUrl.Trim();
        target.AccentColor = target.AccentColor.Trim();
        target.BackgroundColor = target.BackgroundColor.Trim();
        target.PanelColor = target.PanelColor.Trim();
        target.TextColor = target.TextColor.Trim();
        target.MigratedFromSeasonSix = true;

        if (removeUploadedLogo)
        {
            HostBrandLogoProcessor.DeleteLogo(settingsPath);
            target.LogoFileName = string.Empty;
            target.LogoVersion = string.Empty;
        }
        else if (pendingUploadedLogo is { Bytes.Length: > 0 } upload)
        {
            var savedFileName = HostBrandLogoProcessor.SaveProcessedLogo(settingsPath, upload.FileName, upload.Bytes);
            target.LogoFileName = savedFileName;
            target.LogoVersion = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
            target.LogoUrl = string.Empty;
        }

        settings.Brand = target;
        await TryPersistAsync(hostSettingsService, settingsPath, settings, cancellationToken).ConfigureAwait(false);

        if (persistence is not null && pluginOperations is not null)
        {
            await TrySyncPluginAsync(persistence, pluginOperations, target, cancellationToken).ConfigureAwait(false);
        }

        notifier?.NotifyChanged();
        return await LoadAsync(hostSettingsService, persistence, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Converts unified <see cref="HostBrandSettings"/> into a public <see cref="WebsiteBrand"/>.</summary>
    public static WebsiteBrand ToWebsiteBrand(HostBrandSettings brand, string? resolvedLogoUrl = null)
    {
        ArgumentNullException.ThrowIfNull(brand);
        return WebsiteBrand.FromConfiguration(ToGameNameConfiguration(brand, resolvedLogoUrl));
    }

    /// <summary>Builds a compatible <see cref="GameNameConfiguration"/> projection from <see cref="HostBrandSettings"/>.</summary>
    public static GameNameConfiguration ToGameNameConfiguration(HostBrandSettings brand, string? resolvedLogoUrl = null)
    {
        ArgumentNullException.ThrowIfNull(brand);
        return new GameNameConfiguration
        {
            Name = brand.EffectiveName,
            ShortDescription = brand.ShortDescription,
            LogoUrl = resolvedLogoUrl ?? brand.EffectiveWebsiteLogoUrl,
            AccentColor = brand.AccentColor,
            BackgroundColor = brand.BackgroundColor,
            PanelColor = brand.PanelColor,
            TextColor = brand.TextColor,
            WebsiteLink = brand.WebsiteLink,
            DiscordLink = brand.DiscordLink,
            ZaloLink = brand.ZaloLink,
            FacebookLink = brand.FacebookLink,
        };
    }

    /// <summary>Validates a logo URL for safe inclusion in admin/public API payloads.</summary>
    public static string SafeLogoUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 500
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return string.Empty;
        }

        if (trimmed.StartsWith("/", StringComparison.Ordinal))
        {
            return !trimmed.StartsWith("//", StringComparison.Ordinal) ? trimmed : string.Empty;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return string.Empty;
        }

        var isLocalHttp = uri.Scheme == Uri.UriSchemeHttp
            && (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase));
        return uri.Scheme == Uri.UriSchemeHttps || isLocalHttp
            ? uri.AbsoluteUri
            : string.Empty;
    }

    private static HostSettings SafeLoadSettings(IHostSettingsService? service, string settingsPath)
    {
        try
        {
            return service?.Load() ?? HostSettingsStore.TryLoad(settingsPath) ?? new HostSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new HostSettings();
        }
    }

    private static async Task TryPersistAsync(
        IHostSettingsService? service,
        string settingsPath,
        HostSettings settings,
        CancellationToken cancellationToken)
    {
        try
        {
            if (service is not null)
            {
                await service.SaveAsync(settings, null, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep read-only test mocks non-fatal.
        }
    }

    private static async Task<GameNameConfiguration?> ReadSeasonSixConfigSafeAsync(
        IPersistenceContextProvider persistence,
        CancellationToken cancellationToken)
    {
        try
        {
            return await PlugInSettings.ReadActiveAsync<GameNameConfiguration>(persistence, typeof(GameNamePlugIn), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task TrySyncPluginAsync(
        IPersistenceContextProvider persistence,
        PluginWriteOperations pluginOperations,
        HostBrandSettings brand,
        CancellationToken cancellationToken)
    {
        try
        {
            var (_, _, existing) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(persistence, typeof(GameNamePlugIn), cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                return;
            }

            var synced = ToGameNameConfiguration(brand, brand.EffectiveWebsiteLogoUrl);
            var holder = new PlugInConfiguration();
            holder.SetConfiguration(synced, null);
            var json = holder.CustomConfiguration ?? "{}";
            var id = typeof(GameNamePlugIn).GUID;
            var preview = await pluginOperations.ReplaceFromPanelAsync(id, synced, json, false, null, cancellationToken).ConfigureAwait(false);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await pluginOperations.ReplaceFromPanelAsync(id, synced, json, true, token, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is AdminOperationException or InvalidOperationException or JsonException)
        {
            // Best-effort sync to legacy S6.3 plug-in; hnmo-settings.json remains the canonical shared source.
        }
    }
}
