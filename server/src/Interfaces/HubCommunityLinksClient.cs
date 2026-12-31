// <copyright file="HubCommunityLinksClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Validated Hub community button state (<c>HVR-110-COMMUNITY-LINKS</c>).</summary>
public sealed record CommunityButtonState(
    bool IsVisible,
    string? Url,
    string LabelEn,
    string LabelVi,
    string TooltipEn,
    string TooltipVi);

/// <summary>Parsed and validated Discord + Zalo community link state.</summary>
public sealed record CommunityLinksState(
    CommunityButtonState Discord,
    CommunityButtonState Zalo,
    bool FromOfflineCache);

/// <summary>
/// Hub-driven Discord &amp; Zalo community button client (<c>HVR-110-COMMUNITY-LINKS</c>):
/// parses Hub <c>communityLinks</c> payloads, caches the last valid state locally for offline use,
/// hides buttons completely when disabled or invalid, and validates URLs strictly
/// (<c>https://discord.gg/</c>, <c>https://discord.com/invite/</c>, <c>https://zalo.me/</c> only)
/// before allowing external browser launch.
/// </summary>
public sealed class HubCommunityLinksClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private readonly object _gate = new();
    private readonly string? _cacheFilePath;
    private readonly Action<string> _browserLauncher;
    private CommunityLinksState? _cached;

    /// <summary>Initializes a new instance of the <see cref="HubCommunityLinksClient"/> class.</summary>
    /// <param name="cacheFilePath">Optional local file path for offline caching.</param>
    /// <param name="browserLauncher">Optional launcher delegate (defaults to <c>Process.Start</c> with <c>UseShellExecute = true</c>).</param>
    public HubCommunityLinksClient(string? cacheFilePath = null, Action<string>? browserLauncher = null)
    {
        this._cacheFilePath = string.IsNullOrWhiteSpace(cacheFilePath) ? null : cacheFilePath;
        this._browserLauncher = browserLauncher ?? DefaultLaunchBrowser;
        this.LoadCacheFromDisk();
    }

    /// <summary>Validates a Discord invite URL (<c>https://discord.gg/</c> or <c>https://discord.com/invite/</c>).</summary>
    /// <param name="rawUrl">Candidate URL.</param>
    /// <returns>Normalized HTTPS URL if valid; otherwise <see langword="null"/>.</returns>
    public static string? ValidateDiscordUrl(string? rawUrl)
    {
        if (!TryNormalizeHttpsUrl(rawUrl, out var uri))
        {
            return null;
        }

        if (uri.Host.Equals("discord.gg", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.Length > 1)
        {
            return uri.AbsoluteUri;
        }

        if (uri.Host.Equals("discord.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.StartsWith("/invite/", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.Length > "/invite/".Length)
        {
            return uri.AbsoluteUri;
        }

        return null;
    }

    /// <summary>Validates a Zalo community URL (<c>https://zalo.me/</c>).</summary>
    /// <param name="rawUrl">Candidate URL.</param>
    /// <returns>Normalized HTTPS URL if valid; otherwise <see langword="null"/>.</returns>
    public static string? ValidateZaloUrl(string? rawUrl)
    {
        if (!TryNormalizeHttpsUrl(rawUrl, out var uri))
        {
            return null;
        }

        if (uri.Host.Equals("zalo.me", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.Length > 1)
        {
            return uri.AbsoluteUri;
        }

        return null;
    }

    /// <summary>Parses a Hub JSON payload containing <c>communityLinks</c> (or root fields) and updates the offline cache.</summary>
    /// <param name="json">Hub JSON payload.</param>
    /// <returns>Validated <see cref="CommunityLinksState"/>.</returns>
    public CommunityLinksState UpdateFromHubJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return this.GetCachedOrHidden();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return this.GetCachedOrHidden();
            }

            var target = root.TryGetProperty("communityLinks", out var nested) && nested.ValueKind == JsonValueKind.Object
                ? nested
                : root;

            var payload = target.Deserialize<HubCommunityLinksPayload>(JsonOptions);
            if (payload is null)
            {
                return this.GetCachedOrHidden();
            }

            string? discordUrl = payload.DiscordEnabled ? ValidateDiscordUrl(payload.DiscordUrl) : null;
            string? zaloUrl = payload.ZaloEnabled ? ValidateZaloUrl(payload.ZaloUrl) : null;

            var state = new CommunityLinksState(
                new CommunityButtonState(
                    discordUrl is not null,
                    discordUrl,
                    "Join Discord",
                    "Tham gia nhóm Discord",
                    "Join the HNMO Discord community",
                    "Tham gia cộng đồng Discord HNMO"),
                new CommunityButtonState(
                    zaloUrl is not null,
                    zaloUrl,
                    "Join Zalo",
                    "Tham gia nhóm Zalo",
                    "Join the HNMO Zalo group",
                    "Tham gia nhóm Zalo HNMO"),
                FromOfflineCache: false);

            lock (this._gate)
            {
                this._cached = state with { FromOfflineCache = true };
                this.SaveCacheToDiskLocked(payload);
            }

            return state;
        }
        catch (JsonException)
        {
            return this.GetCachedOrHidden();
        }
    }

    /// <summary>Returns the last valid cached state (marked <c>FromOfflineCache = true</c>) or hidden buttons if none.</summary>
    /// <returns>Cached or hidden <see cref="CommunityLinksState"/>.</returns>
    public CommunityLinksState GetCachedOrHidden()
    {
        lock (this._gate)
        {
            if (this._cached is not null)
            {
                return this._cached;
            }
        }

        return new CommunityLinksState(
            new CommunityButtonState(false, null, "Join Discord", "Tham gia nhóm Discord", "Join the HNMO Discord community", "Tham gia cộng đồng Discord HNMO"),
            new CommunityButtonState(false, null, "Join Zalo", "Tham gia nhóm Zalo", "Join the HNMO Zalo group", "Tham gia nhóm Zalo HNMO"),
            FromOfflineCache: true);
    }

    /// <summary>Safely launches the validated Discord URL if visible and valid.</summary>
    /// <param name="state">Current community state.</param>
    /// <returns><see langword="true"/> if launched; otherwise <see langword="false"/>.</returns>
    public bool TryOpenDiscord(CommunityLinksState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Discord.IsVisible)
        {
            return false;
        }

        string? safeUrl = ValidateDiscordUrl(state.Discord.Url);
        if (safeUrl is null)
        {
            return false;
        }

        this._browserLauncher(safeUrl);
        return true;
    }

    /// <summary>Safely launches the validated Zalo URL if visible and valid.</summary>
    /// <param name="state">Current community state.</param>
    /// <returns><see langword="true"/> if launched; otherwise <see langword="false"/>.</returns>
    public bool TryOpenZalo(CommunityLinksState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Zalo.IsVisible)
        {
            return false;
        }

        string? safeUrl = ValidateZaloUrl(state.Zalo.Url);
        if (safeUrl is null)
        {
            return false;
        }

        this._browserLauncher(safeUrl);
        return true;
    }

    private static bool TryNormalizeHttpsUrl(string? rawUrl, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        string trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (!parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !parsed.IsDefaultPort ||
            !string.IsNullOrEmpty(parsed.UserInfo))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    private static void DefaultLaunchBrowser(string validatedHttpsUrl)
    {
        Process.Start(new ProcessStartInfo(validatedHttpsUrl)
        {
            UseShellExecute = true,
        });
    }

    private void LoadCacheFromDisk()
    {
        if (this._cacheFilePath is null || !File.Exists(this._cacheFilePath))
        {
            return;
        }

        try
        {
            string json = File.ReadAllText(this._cacheFilePath);
            var state = this.UpdateFromHubJson(json);
            lock (this._gate)
            {
                this._cached = state with { FromOfflineCache = true };
            }
        }
        catch (IOException)
        {
            // Ignore unreadable cache; stay fail-closed hidden.
        }
    }

    private void SaveCacheToDiskLocked(HubCommunityLinksPayload payload)
    {
        if (this._cacheFilePath is null)
        {
            return;
        }

        string? dir = Path.GetDirectoryName(this._cacheFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = $"{this._cacheFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(payload, JsonOptions));
            File.Move(tempPath, this._cacheFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    private sealed class HubCommunityLinksPayload
    {
        [JsonPropertyName("discordEnabled")]
        public bool DiscordEnabled { get; set; }

        [JsonPropertyName("discordUrl")]
        public string? DiscordUrl { get; set; }

        [JsonPropertyName("zaloEnabled")]
        public bool ZaloEnabled { get; set; }

        [JsonPropertyName("zaloUrl")]
        public string? ZaloUrl { get; set; }
    }
}
