// <copyright file="SavedServerEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A player-saved server card displayed in the launcher's right-hand server list.
/// </summary>
public sealed class SavedServerEntry
{
    /// <summary>Gets or sets the unique server identifier (if provided by host).</summary>
    [JsonPropertyName("serverId")]
    public string ServerId { get; set; } = string.Empty;

    /// <summary>Gets or sets the display name shown on the server card.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the ConnectServer hostname or IP address.</summary>
    [JsonPropertyName("host")]
    public string Host { get; set; } = string.Empty;

    /// <summary>Gets or sets the base ConnectServer TCP port (defaults to 44406).</summary>
    [JsonPropertyName("port")]
    public int Port { get; set; } = 44406;

    /// <summary>Gets or sets the server website origin URL.</summary>
    [JsonPropertyName("websiteUrl")]
    public string? WebsiteUrl { get; set; }

    /// <summary>Gets or sets the optional server logo URL.</summary>
    [JsonPropertyName("logoUrl")]
    public string? LogoUrl { get; set; }

    /// <summary>Gets or sets the optional logo content hash for cache invalidation.</summary>
    [JsonPropertyName("logoHash")]
    public string? LogoHash { get; set; }

    /// <summary>Gets or sets the optional brand accent hex color (<c>#RRGGBB</c>).</summary>
    [JsonPropertyName("accentColor")]
    public string? AccentColor { get; set; }

    /// <summary>Gets or sets the optional brand background hex color (<c>#RRGGBB</c>).</summary>
    [JsonPropertyName("backgroundColor")]
    public string? BackgroundColor { get; set; }

    /// <summary>Gets or sets the optional brand panel hex color (<c>#RRGGBB</c>).</summary>
    [JsonPropertyName("panelColor")]
    public string? PanelColor { get; set; }

    /// <summary>Gets or sets the optional brand text hex color (<c>#RRGGBB</c>).</summary>
    [JsonPropertyName("textColor")]
    public string? TextColor { get; set; }

    /// <summary>Gets or sets the optional tagline/slogan displayed under the selected server.</summary>
    [JsonPropertyName("tagline")]
    public string? Tagline { get; set; }

    /// <summary>Gets or sets the server version reported by <c>/api/website/launcher-info</c>.</summary>
    [JsonPropertyName("serverVersion")]
    public string? ServerVersion { get; set; }

    /// <summary>Gets or sets the minimum desktop client version required by this server.</summary>
    [JsonPropertyName("minClientVersion")]
    public string? MinClientVersion { get; set; }

    /// <summary>Gets or sets the live reachability status (<c>online</c>, <c>offline</c>, <c>checking</c>, <c>unknown</c>).</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "unknown";

    /// <summary>Gets or sets the player's last selected season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    [JsonPropertyName("selectedSeason")]
    public string SelectedSeason { get; set; } = "s6";

    /// <summary>Gets or sets the optional signed-in website ticket account name.</summary>
    [JsonPropertyName("lastUsername")]
    public string? LastUsername { get; set; }

    /// <summary>Gets or sets the optional pending single-use desktop ticket (not persisted across restarts).</summary>
    [JsonIgnore]
    public string? PendingTicket { get; set; }

    /// <summary>Gets or sets the optional web-play destination path/URL advertised by <c>/api/website/launcher-info</c>.</summary>
    [JsonPropertyName("webPlayUrl")]
    public string? WebPlayUrl { get; set; }

    /// <summary>Gets or sets the optional per-server client update manifest URL override.</summary>
    [JsonPropertyName("clientManifestUrl")]
    public string? ClientManifestUrl { get; set; }

    /// <summary>Gets or sets the optional per-server pak manifest URL override.</summary>
    [JsonPropertyName("pakManifestUrl")]
    public string? PakManifestUrl { get; set; }

    /// <summary>
    /// Gets or sets the optional pinned Ed25519 SPKI PEM public key used to verify this server's
    /// remote client update manifests.
    /// </summary>
    [JsonPropertyName("clientUpdatePublicKeyPem")]
    public string? ClientUpdatePublicKeyPem { get; set; }

    /// <summary>Gets or sets the list of seasons published by this server.</summary>
    [JsonPropertyName("seasons")]
    public List<ServerSeasonOption> Seasons { get; set; } = new();

    /// <summary>Gets or sets cached server news announcements.</summary>
    [JsonPropertyName("notices")]
    public List<ServerNoticeItem> Notices { get; set; } = new();

    /// <summary>Gets or sets the addresses for phones, as the server told them last. They aren't saved: they change with the network.</summary>
    [JsonIgnore]
    public List<PhonePlayAddress> PhonePlay { get; set; } = new();

    /// <summary>Gets or sets support and community links.</summary>
    [JsonPropertyName("supportLinks")]
    public ServerSupportLinks? SupportLinks { get; set; }

    /// <summary>Gets or sets the most recent TCP ping in milliseconds.</summary>
    [JsonPropertyName("lastPingMs")]
    public int? LastPingMs { get; set; }

    /// <summary>Gets or sets the timestamp when reachability/info was last checked.</summary>
    [JsonPropertyName("lastCheckedUtc")]
    public DateTimeOffset? LastCheckedUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether this entry came from the Hub public directory.</summary>
    [JsonIgnore]
    public bool IsPublicDirectory { get; set; }

    /// <summary>Gets or sets a value indicating whether this entry was discovered on localhost or LAN.</summary>
    [JsonIgnore]
    public bool IsLanDiscovered { get; set; }

    /// <summary>Gets or sets values of a newer launcher, which are kept as they are.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? MoreValues { get; set; }

    /// <summary>
    /// Computes the canonical unique key identifying this server card.
    /// </summary>
    /// <returns>Server key string.</returns>
    public string GetStableKey() =>
        !string.IsNullOrWhiteSpace(this.ServerId)
            ? $"{this.ServerId.Trim()}@{this.GetCredentialKey()}"
            : this.GetCredentialKey();

    /// <summary>
    /// Computes the key of the saved login: the website which gets the password and the host which gets the game login.
    /// Anybody can write a link with a website that is known and a host of their own, so both count.
    /// </summary>
    /// <returns>Origin-scoped credential key.</returns>
    public string GetCredentialKey() => ServerCatalog.GetCredentialKey(this.Host, this.Port, this.WebsiteUrl);

    /// <summary>Gets the key under which 1.0.9 and older launchers saved a login. It is only for finding such a login.</summary>
    /// <returns>The old key.</returns>
    public string GetLegacyCredentialKey() =>
        !string.IsNullOrWhiteSpace(this.ServerId)
            ? this.ServerId.Trim()
            : $"{this.Host.Trim().ToLowerInvariant()}:{this.Port}";
}
