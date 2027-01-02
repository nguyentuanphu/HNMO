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
using HNMO.GameLogic;
using HNMO.GameLogic.HubBrain;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Caches the active <see cref="HostBrandSnapshot"/> in memory across AdminPanel renders and public API reads,
/// refreshing when shared host brand settings or host settings are saved.
/// </summary>
public sealed class HostBrandState
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);

    private readonly object _sync = new();
    private HostBrandSnapshot? _snapshot;
    private string _cachedSettingsPath = string.Empty;
    private bool _cachedHasHostSettings;
    private FileStamp _cachedFileStamp;
    private DateTime _cachedAtUtc;

    /// <summary>Raised after the shared host brand settings or logo are saved.</summary>
    public event Action? Changed;

    /// <summary>Gets the latest cached brand snapshot, if loaded and still fresh relative to the settings file timestamp and short TTL.</summary>
    public HostBrandSnapshot? Current
    {
        get
        {
            lock (this._sync)
            {
                if (this._snapshot is null)
                {
                    return null;
                }

                if (this.IsExpiredOrModifiedLocked(this._cachedSettingsPath, this._cachedHasHostSettings))
                {
                    this._snapshot = null;
                    return null;
                }

                return this._snapshot;
            }
        }
    }

    /// <summary>Clears any cached brand snapshot so the next read reloads from disk/database.</summary>
    public void Invalidate()
    {
        lock (this._sync)
        {
            this._snapshot = null;
        }
    }

    /// <summary>Signals all listeners that the shared brand changed.</summary>
    public void NotifyChanged() => this.Changed?.Invoke();

    internal static FileStamp ReadFileStamp(string settingsPath)
    {
        if (string.IsNullOrWhiteSpace(settingsPath))
        {
            return default;
        }

        try
        {
            var info = new FileInfo(settingsPath);
            return info.Exists
                ? new FileStamp(true, info.LastWriteTimeUtc.Ticks, info.Length)
                : new FileStamp(false, 0, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return default;
        }
    }

    internal bool TryGet(string settingsPath, bool hasHostSettings, out HostBrandSnapshot snapshot)
    {
        lock (this._sync)
        {
            if (this._snapshot is not null
                && this._cachedHasHostSettings == hasHostSettings
                && string.Equals(this._cachedSettingsPath, settingsPath, StringComparison.OrdinalIgnoreCase)
                && !this.IsExpiredOrModifiedLocked(settingsPath, hasHostSettings))
            {
                snapshot = this._snapshot;
                return true;
            }

            if (this._snapshot is not null
                && string.Equals(this._cachedSettingsPath, settingsPath, StringComparison.OrdinalIgnoreCase))
            {
                this._snapshot = null;
            }

            snapshot = null!;
            return false;
        }
    }

    internal void Set(string settingsPath, bool hasHostSettings, FileStamp fileStamp, HostBrandSnapshot snapshot)
    {
        lock (this._sync)
        {
            this._cachedSettingsPath = settingsPath;
            this._cachedHasHostSettings = hasHostSettings;
            this._cachedFileStamp = fileStamp;
            this._cachedAtUtc = DateTime.UtcNow;
            this._snapshot = snapshot;
        }
    }

    private bool IsExpiredOrModifiedLocked(string settingsPath, bool hasHostSettings) =>
        (DateTime.UtcNow - this._cachedAtUtc) >= CacheTtl
        || (hasHostSettings && ReadFileStamp(settingsPath) != this._cachedFileStamp);

    internal readonly record struct FileStamp(bool Exists, long LastWriteUtcTicks, long Length);
}

/// <summary>
/// Resolved snapshot of the unified host brand across AdminPanel, Website, Web Game, Launcher, and Host Window.
/// </summary>
/// <param name="Settings">The owning <see cref="HostSettings"/>.</param>
/// <param name="Brand">The unified <see cref="HostBrandSettings"/>.</param>
/// <param name="EffectiveName">Public display name (sanitized or default).</param>
/// <param name="Monogram">Single-character initial for emblem badges.</param>
/// <param name="AdminLogoUrl">Logo URL safe for AdminPanel rendering (uploaded logo only).</param>
/// <param name="WebsiteLogoUrl">Logo URL safe for Bridge/Website rendering (uploaded logo only, or legacy DB fallback when no host settings service exists).</param>
/// <param name="MigratedFromSeasonSix">Whether legacy Season 6.3 settings were migrated during load.</param>
/// <param name="IconUrl">Optional icon URL or safe local asset path from unlocked custom branding or Hub fallback.</param>
/// <param name="BackgroundUrl">Optional background URL or safe local asset path from unlocked custom branding or Hub fallback.</param>
public sealed record HostBrandSnapshot(
    HostSettings Settings,
    HostBrandSettings Brand,
    string EffectiveName,
    string Monogram,
    string AdminLogoUrl,
    string WebsiteLogoUrl,
    bool MigratedFromSeasonSix,
    string IconUrl = "",
    string BackgroundUrl = "");

/// <summary>Explains why custom white-label branding is locked for the current host.</summary>
internal enum WhiteLabelLockReason
{
    /// <summary>White-label branding is allowed.</summary>
    None,

    /// <summary>The host folder is not linked to a Google / HNMO Hub account yet.</summary>
    NeedsGoogle,

    /// <summary>The host locally paused white-label branding in Server settings.</summary>
    HostPaused,

    /// <summary>HNMO Hub disabled the white-label function for this linked host.</summary>
    HostDisabled,

    /// <summary>HNMO Hub disabled white-label branding via safety/feature policy.</summary>
    SafetyDisabled,
}

/// <summary>
/// Loads, migrates (from Season 6.3 <see cref="GameNameConfiguration"/> once when unset with sanitization),
/// persists, caches, and syncs the unified <see cref="HostBrandSettings"/>.
/// </summary>
public static class HostBrandResolver
{
    /// <summary>Canonical Hub feature identifier controlling host white-label branding and logo customization.</summary>
    internal const string WhiteLabelFeatureId = "whitelabel-classic:whitelabel-client";

    /// <summary>Resolves why white-label branding is locked, or <see cref="WhiteLabelLockReason.None"/> when allowed.</summary>
    /// <param name="featureGate">Optional Hub feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns>The lock reason.</returns>
    internal static WhiteLabelLockReason GetWhiteLabelLockReason(IHubFeatureGate? featureGate)
    {
        var gate = featureGate ?? HubFeatureGate.Default;
        if (gate.IsFeatureAllowed(WhiteLabelFeatureId))
        {
            return WhiteLabelLockReason.None;
        }

        if (HostFeatureSource.Current() is { } hostRules && !hostRules.IsAllowed(HostFeatureKeys.OwnBrand))
        {
            return hostRules.IsLinked ? WhiteLabelLockReason.HostDisabled : WhiteLabelLockReason.NeedsGoogle;
        }

        return HubFeaturePolicySnapshot.FromGate(gate).IsHostPaused(WhiteLabelFeatureId)
            ? WhiteLabelLockReason.HostPaused
            : WhiteLabelLockReason.SafetyDisabled;
    }

    /// <summary>Returns the lock reason and localized EN/VI explanation for why white-label branding cannot be edited.</summary>
    /// <param name="featureGate">Optional Hub feature gate override.</param>
    /// <param name="isVi"><c>true</c> for Vietnamese, <c>false</c> for English.</param>
    /// <returns>The lock reason and localized message (empty when allowed).</returns>
    internal static (WhiteLabelLockReason Reason, string Message) DescribeWhiteLabelLock(IHubFeatureGate? featureGate, bool isVi)
    {
        var reason = GetWhiteLabelLockReason(featureGate);
        var text = reason switch
        {
            WhiteLabelLockReason.None => string.Empty,
            WhiteLabelLockReason.NeedsGoogle => L(
                isVi,
                "Your server name is free. Sign in with Google to use your own logo, colours and background.",
                "Tên server dùng tự do. Đăng nhập Google để dùng logo, màu và hình nền riêng."),
            WhiteLabelLockReason.HostPaused => L(
                isVi,
                "Paused by you (Server settings).",
                "Bạn đã tạm dừng (Cài đặt server)."),
            WhiteLabelLockReason.HostDisabled => L(
                isVi,
                "This function is off for your server. HNMO has switched it off. What you set here before is kept.",
                "Chức năng này đang tắt cho server của bạn. HNMO đã tắt chức năng này. Những gì bạn đã cài ở đây vẫn được giữ nguyên."),
            _ => L(
                isVi,
                "Turned off by HNMO for safety.",
                "Đã tạm tắt bởi HNMO vì lý do an toàn."),
        };
        return (reason, text);
    }

    private static string L(bool isVi, string en, string vi) => isVi ? vi : en;

    /// <summary>Creates the neutral non-white-label brand snapshot returned when white-labeling is disabled.</summary>
    /// <returns>Neutral HNMO default brand snapshot.</returns>
    internal static HostBrandSnapshot CreateNeutralSnapshot()
    {
        var neutralBrand = new HostBrandSettings();
        return new(
            Settings: new HostSettings { Brand = neutralBrand },
            Brand: neutralBrand,
            EffectiveName: HostBrandSettings.DefaultName,
            Monogram: "H",
            AdminLogoUrl: string.Empty,
            WebsiteLogoUrl: string.Empty,
            MigratedFromSeasonSix: false);
    }

    /// <summary>Resolves the active settings file path.</summary>
    /// <param name="hostSettingsService">Optional registered settings service.</param>
    /// <returns>The full settings JSON file path.</returns>
    public static string ResolveSettingsPath(IHostSettingsService? hostSettingsService) =>
        hostSettingsService is { SettingsFilePath.Length: > 0 }
            ? hostSettingsService.SettingsFilePath
            : HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);

    /// <summary>
    /// Loads unified host brand settings, reusing <paramref name="cache"/> across renders and API calls
    /// until settings are saved or invalidated, and automatically sanitizing any migrated Season 6.3 settings.
    /// </summary>
    /// <param name="hostSettingsService">Optional settings service.</param>
    /// <param name="persistence">Optional database persistence provider.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved <see cref="HostBrandSnapshot"/>.</returns>
    public static Task<HostBrandSnapshot> LoadAsync(
        IHostSettingsService? hostSettingsService,
        IPersistenceContextProvider? persistence,
        CancellationToken cancellationToken = default) =>
        LoadAsync(hostSettingsService, persistence, cache: null, featureGate: null, cancellationToken);

    /// <summary>
    /// Loads unified host brand settings, reusing <paramref name="cache"/> across renders and API calls
    /// until settings are saved or invalidated, and checking logo presence via <see cref="HostBrandLogoProcessor.HasLogoFile"/>.
    /// </summary>
    /// <param name="hostSettingsService">Optional settings service.</param>
    /// <param name="persistence">Optional database persistence provider.</param>
    /// <param name="cache">Optional shared singleton brand cache.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved <see cref="HostBrandSnapshot"/>.</returns>
    public static Task<HostBrandSnapshot> LoadAsync(
        IHostSettingsService? hostSettingsService,
        IPersistenceContextProvider? persistence,
        HostBrandState? cache,
        CancellationToken cancellationToken = default) =>
        LoadAsync(hostSettingsService, persistence, cache, featureGate: null, cancellationToken);

    /// <summary>
    /// Loads unified host brand settings while enforcing <paramref name="featureGate"/> for
    /// <c>whitelabel-classic:whitelabel-client</c>, returning neutral HNMO defaults when disabled.
    /// </summary>
    /// <param name="hostSettingsService">Optional settings service.</param>
    /// <param name="persistence">Optional database persistence provider.</param>
    /// <param name="cache">Optional shared singleton brand cache.</param>
    /// <param name="featureGate">Optional Hub feature gate override (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved <see cref="HostBrandSnapshot"/>.</returns>
    public static async Task<HostBrandSnapshot> LoadAsync(
        IHostSettingsService? hostSettingsService,
        IPersistenceContextProvider? persistence,
        HostBrandState? cache,
        IHubFeatureGate? featureGate,
        CancellationToken cancellationToken = default)
    {
        if (!(featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(WhiteLabelFeatureId))
        {
            return CreateNeutralSnapshot();
        }

        var hasHostSettings = hostSettingsService is not null;
        var settingsPath = hasHostSettings ? ResolveSettingsPath(hostSettingsService) : string.Empty;

        if (hasHostSettings && cache is not null && cache.TryGet(settingsPath, hasHostSettings: true, out var cached))
        {
            return cached;
        }

        var loadedStamp = hasHostSettings ? HostBrandState.ReadFileStamp(settingsPath) : default;
        var settings = hasHostSettings
            ? SafeLoadSettings(hostSettingsService, settingsPath)
            : new HostSettings();
        settings.Brand ??= new HostBrandSettings();

        var migrated = false;
        GameNameConfiguration? legacy = null;
        if (persistence is not null && (!hasHostSettings || (!settings.Brand.MigratedFromSeasonSix && string.IsNullOrWhiteSpace(settings.Brand.Name))))
        {
            legacy = await ReadSeasonSixConfigSafeAsync(persistence, cancellationToken).ConfigureAwait(false);
        }

        if (hasHostSettings
            && legacy is not null
            && !settings.Brand.MigratedFromSeasonSix
            && string.IsNullOrWhiteSpace(settings.Brand.Name))
        {
            migrated = settings.ApplySeasonSixBrandMigration(
                legacy.Name,
                legacy.ShortDescription,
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
                await TryPersistAsync(hostSettingsService, settings, cancellationToken).ConfigureAwait(false);
                loadedStamp = HostBrandState.ReadFileStamp(settingsPath);
            }
        }

        var brand = settings.Brand.Clone();
        if (!hasHostSettings && legacy is not null)
        {
            ApplySanitizedFallback(brand, legacy);
        }

        // Existence check only (File.Exists via HasLogoFile) — never reads image bytes on renders/API metadata queries.
        var hasStoredLogo = hasHostSettings
            && !string.IsNullOrWhiteSpace(brand.LogoFileName)
            && HostBrandLogoProcessor.HasLogoFile(settingsPath, brand.LogoFileName);

        var adminLogo = hasStoredLogo
            ? (string.IsNullOrWhiteSpace(brand.LogoVersion) ? "/api/website/brand-logo" : $"/api/website/brand-logo?v={Uri.EscapeDataString(brand.LogoVersion.Trim())}")
            : string.Empty;

        var websiteLogo = hasStoredLogo
            ? (string.IsNullOrWhiteSpace(brand.LogoVersion) ? "/website/brand-logo" : $"/website/brand-logo?v={Uri.EscapeDataString(brand.LogoVersion.Trim())}")
            : (!hasHostSettings && legacy is not null ? SafeLegacyLogoUrl(legacy.LogoUrl) : string.Empty);

        var hasStoredIcon = hasHostSettings
            && !string.IsNullOrWhiteSpace(brand.IconFileName)
            && HostBrandLogoProcessor.HasSlotFile(settingsPath, "icon", brand.IconFileName);
        var hasStoredBackground = hasHostSettings
            && !string.IsNullOrWhiteSpace(brand.BackgroundFileName)
            && HostBrandLogoProcessor.HasSlotFile(settingsPath, "background", brand.BackgroundFileName);

        var iconUrl = hasStoredIcon
            ? (string.IsNullOrWhiteSpace(brand.IconVersion) ? "/api/website/brand-icon" : $"/api/website/brand-icon?v={Uri.EscapeDataString(brand.IconVersion.Trim())}")
            : string.Empty;
        var backgroundUrl = hasStoredBackground
            ? (string.IsNullOrWhiteSpace(brand.BackgroundVersion) ? "/api/website/brand-background" : $"/api/website/brand-background?v={Uri.EscapeDataString(brand.BackgroundVersion.Trim())}")
            : string.Empty;

        var customDir = hasHostSettings
            ? System.IO.Path.GetDirectoryName(settingsPath)
            : (!string.IsNullOrWhiteSpace(DeveloperHub.StateFile) ? System.IO.Path.GetDirectoryName(DeveloperHub.StateFile) : null);
        // Single lock rule (whitelabel-classic:whitelabel-client already verified at entry):
        // Carry over legacy custom-server-branding.json values without deleting the file; existing /brand values always win.
        if (!string.IsNullOrWhiteSpace(customDir))
        {
            var legacyCustomPath = System.IO.Path.Combine(customDir, "custom-server-branding.json");
            if (System.IO.File.Exists(legacyCustomPath))
            {
                var customBranding = new CustomServerBrandingService(legacyCustomPath, () => true).LoadSettings();
                if (string.IsNullOrWhiteSpace(brand.Name)
                    && CustomServerBrandingService.IsValidGameName(customBranding.GameName, out var customGameName))
                {
                    brand.Name = customGameName;
                }

                if (string.IsNullOrWhiteSpace(websiteLogo)
                    && !string.IsNullOrWhiteSpace(customBranding.LogoUrl)
                    && CustomServerBrandingService.IsSafeAssetUrl(customBranding.LogoUrl))
                {
                    websiteLogo = customBranding.LogoUrl;
                    if (string.IsNullOrWhiteSpace(adminLogo))
                    {
                        adminLogo = customBranding.LogoUrl;
                    }
                }

                if (string.IsNullOrWhiteSpace(iconUrl)
                    && !string.IsNullOrWhiteSpace(customBranding.IconUrl)
                    && CustomServerBrandingService.IsSafeAssetUrl(customBranding.IconUrl))
                {
                    iconUrl = customBranding.IconUrl;
                }

                if (string.IsNullOrWhiteSpace(backgroundUrl)
                    && !string.IsNullOrWhiteSpace(customBranding.BackgroundUrl)
                    && CustomServerBrandingService.IsSafeAssetUrl(customBranding.BackgroundUrl))
                {
                    backgroundUrl = customBranding.BackgroundUrl;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(customDir)
            && TryLoadVerifiedBrandPackForSaveDir(customDir, (featureGate ?? HubFeatureGate.Default).CurrentPolicy) is { } brandPack)
        {
            if (string.IsNullOrWhiteSpace(brand.Name) && !string.IsNullOrWhiteSpace(brandPack.ServerName))
            {
                brand.Name = brandPack.ServerName.Trim();
            }

            if (string.IsNullOrWhiteSpace(brand.ShortDescription) && !string.IsNullOrWhiteSpace(brandPack.Tagline.En))
            {
                brand.ShortDescription = brandPack.Tagline.En.Trim();
            }

            var packLogo = brandPack.Assets.FirstOrDefault(a => string.Equals(a?.Slot, "logo", StringComparison.OrdinalIgnoreCase))?.Url;
            if (string.IsNullOrWhiteSpace(websiteLogo) && !string.IsNullOrWhiteSpace(packLogo))
            {
                websiteLogo = packLogo;
                if (string.IsNullOrWhiteSpace(adminLogo))
                {
                    adminLogo = packLogo;
                }
            }
        }

        var snapshot = new HostBrandSnapshot(
            settings,
            brand,
            brand.EffectiveName,
            brand.Monogram,
            adminLogo,
            websiteLogo,
            migrated,
            iconUrl,
            backgroundUrl);

        if (hasHostSettings && cache is not null)
        {
            cache.Set(settingsPath, hasHostSettings: true, loadedStamp, snapshot);
        }

        return snapshot;
    }

    /// <summary>
    /// Saves updated unified brand settings, updates the in-memory cache immediately,
    /// raises <see cref="HostBrandState.Changed"/>, and syncs Season 6.3's <see cref="GameNamePlugIn"/> row.
    /// </summary>
    /// <param name="hostSettingsService">Optional host settings service.</param>
    /// <param name="persistence">Optional database persistence provider.</param>
    /// <param name="pluginOperations">Optional plug-in write operations.</param>
    /// <param name="updatedBrand">The updated brand configuration.</param>
    /// <param name="pendingUploadedLogo">Optional processed uploaded logo file name and bytes.</param>
    /// <param name="removeUploadedLogo">Whether to delete any stored logo file.</param>
    /// <param name="notifier">Optional singleton brand cache and notifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated <see cref="HostBrandSnapshot"/>.</returns>
    public static Task<HostBrandSnapshot> SaveAsync(
        IHostSettingsService? hostSettingsService,
        IPersistenceContextProvider? persistence,
        PluginWriteOperations? pluginOperations,
        HostBrandSettings updatedBrand,
        (string FileName, byte[] Bytes)? pendingUploadedLogo,
        bool removeUploadedLogo,
        HostBrandState? notifier = null,
        CancellationToken cancellationToken = default) =>
        SaveAsync(
            hostSettingsService,
            persistence,
            pluginOperations,
            updatedBrand,
            pendingUploadedLogo,
            removeUploadedLogo,
            pendingUploadedIcon: null,
            removeUploadedIcon: false,
            pendingUploadedBackground: null,
            removeUploadedBackground: false,
            notifier,
            cancellationToken);

    /// <summary>
    /// Saves updated unified brand settings including optional checked icon and background picture uploads.
    /// </summary>
    public static async Task<HostBrandSnapshot> SaveAsync(
        IHostSettingsService? hostSettingsService,
        IPersistenceContextProvider? persistence,
        PluginWriteOperations? pluginOperations,
        HostBrandSettings updatedBrand,
        (string FileName, byte[] Bytes)? pendingUploadedLogo,
        bool removeUploadedLogo,
        (string FileName, byte[] Bytes)? pendingUploadedIcon,
        bool removeUploadedIcon,
        (string FileName, byte[] Bytes)? pendingUploadedBackground,
        bool removeUploadedBackground,
        HostBrandState? notifier = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedBrand);
        var hasHostSettings = hostSettingsService is not null;
        var settingsPath = ResolveSettingsPath(hostSettingsService);
        var settings = SafeLoadSettings(hostSettingsService, settingsPath);
        settings.Brand ??= new HostBrandSettings();
        if (hasHostSettings)
        {
            HostSettingsStore.ThrowIfNotSavable(settingsPath, settings); // before a logo is taken away or replaced
        }

        var target = updatedBrand.Clone();
        target.Name = HostBrandSettings.SanitizeName(target.Name);
        target.ShortDescription = HostBrandSettings.SanitizeDescription(target.ShortDescription);
        target.WebsiteLink = HostBrandSettings.SanitizeHttpsLink(target.WebsiteLink);
        target.DiscordLink = HostBrandSettings.SanitizeHttpsLink(target.DiscordLink);
        target.ZaloLink = HostBrandSettings.SanitizeHttpsLink(target.ZaloLink);
        target.FacebookLink = HostBrandSettings.SanitizeHttpsLink(target.FacebookLink);
        target.AccentColor = HostBrandSettings.SanitizeHexColor(target.AccentColor);
        target.BackgroundColor = HostBrandSettings.SanitizeHexColor(target.BackgroundColor);
        target.PanelColor = HostBrandSettings.SanitizeHexColor(target.PanelColor);
        target.TextColor = HostBrandSettings.SanitizeHexColor(target.TextColor);
        target.MigratedFromSeasonSix = true;

        var nowVersion = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (removeUploadedLogo)
        {
            if (hasHostSettings)
            {
                HostBrandLogoProcessor.DeleteLogo(settingsPath);
            }

            target.LogoFileName = string.Empty;
            target.LogoVersion = string.Empty;
        }
        else if (pendingUploadedLogo is { Bytes.Length: > 0 } upload && hasHostSettings)
        {
            var savedFileName = HostBrandLogoProcessor.SaveProcessedLogo(settingsPath, upload.FileName, upload.Bytes);
            target.LogoFileName = savedFileName;
            target.LogoVersion = nowVersion;
        }

        if (removeUploadedIcon)
        {
            if (hasHostSettings)
            {
                HostBrandLogoProcessor.DeleteSlot(settingsPath, "icon");
            }

            target.IconFileName = string.Empty;
            target.IconVersion = string.Empty;
        }
        else if (pendingUploadedIcon is { Bytes.Length: > 0 } iconUpload && hasHostSettings)
        {
            var iconFileName = HostBrandLogoProcessor.MapFileNameForSlot("icon", iconUpload.FileName);
            target.IconFileName = HostBrandLogoProcessor.SaveProcessedSlot(settingsPath, "icon", iconFileName, iconUpload.Bytes);
            target.IconVersion = nowVersion;
        }

        if (removeUploadedBackground)
        {
            if (hasHostSettings)
            {
                HostBrandLogoProcessor.DeleteSlot(settingsPath, "background");
            }

            target.BackgroundFileName = string.Empty;
            target.BackgroundVersion = string.Empty;
        }
        else if (pendingUploadedBackground is { Bytes.Length: > 0 } bgUpload && hasHostSettings)
        {
            var bgFileName = HostBrandLogoProcessor.MapFileNameForSlot("background", bgUpload.FileName);
            target.BackgroundFileName = HostBrandLogoProcessor.SaveProcessedSlot(settingsPath, "background", bgFileName, bgUpload.Bytes);
            target.BackgroundVersion = nowVersion;
        }

        settings.Brand = target;
        await TryPersistAsync(hostSettingsService, settings, cancellationToken).ConfigureAwait(false);

        if (persistence is not null && pluginOperations is not null)
        {
            await TrySyncPluginAsync(persistence, pluginOperations, target, cancellationToken).ConfigureAwait(false);
        }

        AdminHostBranding.Invalidate();
        notifier?.Invalidate();
        var fresh = await LoadAsync(hostSettingsService, persistence, notifier, cancellationToken).ConfigureAwait(false);
        notifier?.NotifyChanged();
        return fresh;
    }

    /// <summary>Converts unified <see cref="HostBrandSettings"/> into a public <see cref="WebsiteBrand"/>.</summary>
    /// <param name="brand">Unified host brand settings.</param>
    /// <param name="resolvedLogoUrl">Optional resolved logo URL.</param>
    /// <returns>The validated <see cref="WebsiteBrand"/>.</returns>
    public static WebsiteBrand ToWebsiteBrand(HostBrandSettings brand, string? resolvedLogoUrl = null)
    {
        ArgumentNullException.ThrowIfNull(brand);
        return WebsiteBrand.FromConfiguration(ToGameNameConfiguration(brand, resolvedLogoUrl));
    }

    /// <summary>Builds a compatible <see cref="GameNameConfiguration"/> projection from <see cref="HostBrandSettings"/>.</summary>
    /// <param name="brand">Unified host brand settings.</param>
    /// <param name="resolvedLogoUrl">Optional resolved logo URL.</param>
    /// <returns>The projected <see cref="GameNameConfiguration"/>.</returns>
    public static GameNameConfiguration ToGameNameConfiguration(HostBrandSettings brand, string? resolvedLogoUrl = null)
    {
        ArgumentNullException.ThrowIfNull(brand);
        return new GameNameConfiguration
        {
            Name = brand.EffectiveName,
            ShortDescription = HostBrandSettings.SanitizeDescription(brand.ShortDescription),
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

    private static void ApplySanitizedFallback(HostBrandSettings brand, GameNameConfiguration legacy)
    {
        if (string.IsNullOrWhiteSpace(brand.Name))
        {
            brand.Name = HostBrandSettings.SanitizeName(legacy.Name);
        }

        if (string.IsNullOrWhiteSpace(brand.ShortDescription))
        {
            brand.ShortDescription = HostBrandSettings.SanitizeDescription(legacy.ShortDescription);
        }

        if (string.IsNullOrWhiteSpace(brand.AccentColor))
        {
            brand.AccentColor = HostBrandSettings.SanitizeHexColor(legacy.AccentColor);
        }

        if (string.IsNullOrWhiteSpace(brand.BackgroundColor))
        {
            brand.BackgroundColor = HostBrandSettings.SanitizeHexColor(legacy.BackgroundColor);
        }

        if (string.IsNullOrWhiteSpace(brand.PanelColor))
        {
            brand.PanelColor = HostBrandSettings.SanitizeHexColor(legacy.PanelColor);
        }

        if (string.IsNullOrWhiteSpace(brand.TextColor))
        {
            brand.TextColor = HostBrandSettings.SanitizeHexColor(legacy.TextColor);
        }

        if (string.IsNullOrWhiteSpace(brand.WebsiteLink))
        {
            brand.WebsiteLink = HostBrandSettings.SanitizeHttpsLink(legacy.WebsiteLink);
        }

        if (string.IsNullOrWhiteSpace(brand.DiscordLink))
        {
            brand.DiscordLink = HostBrandSettings.SanitizeHttpsLink(legacy.DiscordLink);
        }

        if (string.IsNullOrWhiteSpace(brand.ZaloLink))
        {
            brand.ZaloLink = HostBrandSettings.SanitizeHttpsLink(legacy.ZaloLink);
        }

        if (string.IsNullOrWhiteSpace(brand.FacebookLink))
        {
            brand.FacebookLink = HostBrandSettings.SanitizeHttpsLink(legacy.FacebookLink);
        }
    }

    private static string SafeLegacyLogoUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 500
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || HostBrandSettings.IsDisallowedHiddenUnicode(c))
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
            return new HostSettings { IsOldCopy = true };
        }
    }

    private static async Task TryPersistAsync(
        IHostSettingsService? service,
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
            var current = new PlugInConfiguration();
            current.SetConfiguration(existing, null);
            if (string.Equals(current.CustomConfiguration, holder.CustomConfiguration, StringComparison.Ordinal))
            {
                return; // A save loads the whole game configuration twice: seconds, for nothing.
            }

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

    internal static BrandPackPayload? TryLoadVerifiedBrandPackForSaveDir(
        string saveDir,
        EffectiveFeaturePolicyState? policy,
        IReadOnlyList<byte[]>? overrideTrustedKeys = null,
        string? overrideHostId = null,
        DateTimeOffset? overrideNowUtc = null)
    {
        const string featureSwitch = "hub-brain:cloud-brand-studio";
        var nowUtc = overrideNowUtc ?? DateTimeOffset.UtcNow;
        var enabled = policy is not null
            && policy.IsVerified
            && policy.Status == FeaturePolicyStatus.Valid
            && (policy.ExpiresAt is null || nowUtc <= policy.ExpiresAt)
            && policy.EnabledFeatures.Any(f => string.Equals(f?.Trim(), featureSwitch, StringComparison.OrdinalIgnoreCase))
            && !policy.DisabledFeatures.Any(f => string.Equals(f?.Trim(), featureSwitch, StringComparison.OrdinalIgnoreCase))
            && !policy.GlobalDisable.Any(f => string.Equals(f?.Trim(), featureSwitch, StringComparison.OrdinalIgnoreCase));
        if (!enabled)
        {
            return null;
        }

        var path = Path.Combine(saveDir, "hub-brain", "brand-pack.json");
        var keysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        foreach (var key in overrideTrustedKeys ?? SecurityKeys.Documents)
        {
            if (Ed25519Verifier.TryParsePemPublicKey(key, rawKey, out var kid) && !string.IsNullOrWhiteSpace(kid))
            {
                keysByKid[kid] = key;
            }
        }

        var context = new SignedPackVerificationContext
        {
            HostId = overrideHostId ?? HostMachineIdentity.MachineId,
            NowUtc = nowUtc,
            AllowEqualRevisionOnReload = true,
            TrustedKeysByKid = keysByKid,
            VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                [featureSwitch] = true,
            },
        };

        var result = BrandAndFeedVerifiers.ReloadBrandPackFromDisk(path, context);
        return result.IsValid ? result.Payload : null;
    }
}
