// <copyright file="CustomServerBrandingService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// Manages the Admin Panel Custom Server Branding Editor (<c>AS-110-W3-ADMIN-BRANDING-SETTINGS-UI</c>),
/// unlocked only when the Hub Referral Milestone 1 entitlement is active.
/// </summary>
public sealed class CustomServerBrandingService
{
    /// <summary>Hub entitlement feature ID for Referral Milestone 1 custom server branding.</summary>
    public const string ReferralMilestone1FeatureId = "referral:milestone-1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
    };

    private readonly string _filePath;
    private readonly Func<bool> _entitlementProvider;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly object _sync = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CustomServerBrandingService"/> class.
    /// </summary>
    /// <param name="filePath">Optional local file path; defaults to <c>save/custom-server-branding.json</c>.</param>
    /// <param name="entitlementProvider">Optional Hub Referral Milestone 1 entitlement provider.</param>
    /// <param name="utcNow">Optional UTC clock override for tests.</param>
    public CustomServerBrandingService(
        string? filePath = null,
        Func<bool>? entitlementProvider = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._filePath = string.IsNullOrWhiteSpace(filePath)
            ? ResolveDefaultPath()
            : filePath;
        this._entitlementProvider = entitlementProvider ?? (() => HubFeatureGate.Default.IsFeatureAllowed(HostBrandResolver.WhiteLabelFeatureId));
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Creates the default singleton instance.</summary>
    /// <returns>A configured <see cref="CustomServerBrandingService"/>.</returns>
    public static CustomServerBrandingService CreateDefault() => new();

    /// <summary>Evaluates whether Hub Referral Milestone 1 entitlement is active (fail-closed).</summary>
    /// <param name="policy">The evaluated Hub policy.</param>
    /// <param name="nowUtc">Optional UTC timestamp.</param>
    /// <returns><c>true</c> only when verified, valid, unexpired, and <c>referral:milestone-1</c> is enabled.</returns>
    public static bool IsMilestone1Unlocked(EffectiveFeaturePolicyState? policy, DateTimeOffset? nowUtc = null)
    {
        if (policy is null
            || policy.Status != FeaturePolicyStatus.Valid
            || !policy.IsVerified)
        {
            return false;
        }

        var utc = nowUtc ?? DateTimeOffset.UtcNow;
        if (policy.ExpiresAt is { } expiresAt && utc > expiresAt)
        {
            return false;
        }

        if (policy.DisabledFeatures.Any(f => string.Equals(f?.Trim(), ReferralMilestone1FeatureId, StringComparison.OrdinalIgnoreCase))
            || policy.GlobalDisable.Any(f => string.Equals(f?.Trim(), "referral", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return policy.EnabledFeatures.Any(f => string.Equals(f?.Trim(), ReferralMilestone1FeatureId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Validates that a custom server game name is 3 to 40 characters without HTML angle brackets or control characters.</summary>
    /// <param name="rawName">The candidate game name.</param>
    /// <param name="normalized">The trimmed game name when valid; otherwise empty.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool IsValidGameName(string? rawName, out string normalized)
    {
        var trimmed = (rawName ?? string.Empty).Trim();
        if (trimmed.Length is < 3 or > 40 || trimmed.IndexOfAny(['<', '>']) >= 0 || trimmed.Any(char.IsControl))
        {
            normalized = string.Empty;
            return false;
        }

        normalized = trimmed;
        return true;
    }

    /// <summary>Validates that an optional branding asset URL is empty, a safe relative path (<c>/...</c>), or HTTPS-only.</summary>
    /// <param name="url">The candidate URL.</param>
    /// <returns><c>true</c> if safe; otherwise <c>false</c>.</returns>
    public static bool IsSafeAssetUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return true;
        }

        var trimmed = url.Trim();
        if (trimmed.Length > 512
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Any(char.IsControl))
        {
            return false;
        }

        if (trimmed.StartsWith("/", StringComparison.Ordinal) && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return !trimmed.Contains("..", StringComparison.Ordinal);
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(uri.UserInfo);
    }

    /// <summary>Loads the editor viewmodel with Hub Referral Milestone 1 entitlement state.</summary>
    /// <returns>The <see cref="CustomBrandingViewModel"/>.</returns>
    public CustomBrandingViewModel LoadViewModel() => new()
    {
        IsUnlocked = this._entitlementProvider(),
        Settings = this.LoadSettings(),
    };

    /// <summary>Validates and saves custom server branding when Milestone 1 is unlocked.</summary>
    /// <param name="settings">Candidate branding settings.</param>
    /// <param name="errorMessage">Localized error message on failure.</param>
    /// <param name="isVi">Whether to return Vietnamese error text.</param>
    /// <returns><c>true</c> if saved; otherwise <c>false</c>.</returns>
    public bool TrySave(CustomServerBrandingSettings settings, out string? errorMessage, bool isVi = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        errorMessage = null;

        if (!this._entitlementProvider())
        {
            errorMessage = isVi
                ? "Cần mở khóa Mốc Giới thiệu 1 trên HNMO Hub để chỉnh sửa thương hiệu."
                : "Unlock Referral Milestone 1 on HNMO Hub to edit custom server branding.";
            return false;
        }

        if (!IsValidGameName(settings.GameName, out var gameName))
        {
            errorMessage = isVi
                ? "Tên server phải từ 3 đến 40 ký tự và không chứa ký tự HTML/điều khiển."
                : "Game name must be 3 to 40 characters without HTML or control characters.";
            return false;
        }

        var logoUrl = (settings.LogoUrl ?? string.Empty).Trim();
        var iconUrl = (settings.IconUrl ?? string.Empty).Trim();
        var backgroundUrl = (settings.BackgroundUrl ?? string.Empty).Trim();
        if (!IsSafeAssetUrl(logoUrl) || !IsSafeAssetUrl(iconUrl) || !IsSafeAssetUrl(backgroundUrl))
        {
            errorMessage = isVi
                ? "Đường dẫn logo, biểu tượng và hình nền phải là HTTPS hợp lệ hoặc đường dẫn nội bộ."
                : "Logo, icon, and background URLs must be valid HTTPS URLs or relative asset paths.";
            return false;
        }

        var persisted = new CustomServerBrandingSettings
        {
            GameName = gameName,
            LogoUrl = logoUrl,
            IconUrl = iconUrl,
            BackgroundUrl = backgroundUrl,
            UpdatedAtUtc = this._utcNow(),
        };

        lock (this._sync)
        {
            var directory = Path.GetDirectoryName(this._filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(persisted, JsonOptions);
            var tempPath = this._filePath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tempPath, json, Encoding.UTF8);
                File.Move(tempPath, this._filePath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (IOException)
                {
                    // Best-effort temp cleanup.
                }

                throw;
            }
        }

        AdminHostBranding.Invalidate();
        return true;
    }

    /// <summary>Loads <c>custom-server-branding.json</c> from <paramref name="saveDirectory"/> when Milestone 1 is unlocked.</summary>
    internal static CustomServerBrandingSettings? TryLoadUnlockedForSaveDir(string saveDirectory, EffectiveFeaturePolicyState? policy)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory) || !IsMilestone1Unlocked(policy))
        {
            return null;
        }

        var path = Path.Combine(saveDirectory, "custom-server-branding.json");
        if (!File.Exists(path))
        {
            return null;
        }

        return new CustomServerBrandingService(path, () => true).LoadSettings();
    }

    /// <summary>Loads persisted custom server branding settings.</summary>
    /// <returns>The <see cref="CustomServerBrandingSettings"/>.</returns>
    public CustomServerBrandingSettings LoadSettings()
    {
        lock (this._sync)
        {
            if (!File.Exists(this._filePath))
            {
                return new CustomServerBrandingSettings();
            }

            try
            {
                var json = File.ReadAllText(this._filePath, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<CustomServerBrandingSettings>(json, JsonOptions)
                    ?? new CustomServerBrandingSettings();
                loaded.GameName = IsValidGameName(loaded.GameName, out var validName)
                    ? validName
                    : string.Empty;
                return loaded;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return new CustomServerBrandingSettings();
            }
        }
    }

    private static string ResolveDefaultPath()
    {
        var stateFile = DeveloperHub.StateFile;
        var directory = !string.IsNullOrWhiteSpace(stateFile)
            ? Path.GetDirectoryName(stateFile)
            : null;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(AppContext.BaseDirectory, "save");
        }

        return Path.Combine(directory, "custom-server-branding.json");
    }

    /// <summary>Viewmodel for the Custom Server Branding Editor.</summary>
    public sealed class CustomBrandingViewModel
    {
        /// <summary>Gets or sets whether Hub Referral Milestone 1 entitlement is active.</summary>
        public bool IsUnlocked { get; set; }

        /// <summary>Gets or sets the current branding settings.</summary>
        public CustomServerBrandingSettings Settings { get; set; } = new();
    }

    /// <summary>Custom server branding settings (game name, logo, icon, background).</summary>
    public sealed class CustomServerBrandingSettings
    {
        /// <summary>Gets or sets the custom game name.</summary>
        [JsonPropertyName("gameName")]
        public string GameName { get; set; } = string.Empty;

        /// <summary>Gets or sets the logo URL or relative file path.</summary>
        [JsonPropertyName("logoUrl")]
        public string LogoUrl { get; set; } = string.Empty;

        /// <summary>Gets or sets the icon URL or relative file path.</summary>
        [JsonPropertyName("iconUrl")]
        public string IconUrl { get; set; } = string.Empty;

        /// <summary>Gets or sets the background URL or relative file path.</summary>
        [JsonPropertyName("backgroundUrl")]
        public string BackgroundUrl { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC timestamp when settings were last saved.</summary>
        [JsonPropertyName("updatedAtUtc")]
        public DateTimeOffset? UpdatedAtUtc { get; set; }
    }
}
