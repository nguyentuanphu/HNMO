// <copyright file="HostSettings.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Unified host settings stored in <c>save/hnmo-settings.json</c> and shared by the
/// web bridge, game server, and admin panel.
/// </summary>
public sealed class HostSettings
{
    /// <summary>
    /// Gets or sets the web game HTTP port.
    /// </summary>
    public int WebPort { get; set; } = 8080;

    /// <summary>
    /// Gets or sets the admin panel HTTP port (bound to loopback).
    /// </summary>
    public int AdminPort { get; set; } = 8095;

    /// <summary>
    /// Gets or sets the connect server TCP port.
    /// </summary>
    public int ConnectServerPort { get; set; } = 44406;

    /// <summary>
    /// Gets or sets the PostgreSQL database TCP port.
    /// </summary>
    public int DatabasePort { get; set; } = 55432;

    /// <summary>
    /// Gets or sets the public domain or IP address players use to reach the web game.
    /// </summary>
    public string PublicAddress { get; set; } = "localhost";

    /// <summary>
    /// Gets or sets the address the game servers tell players for public hosting behind a router or cloud NAT, whose
    /// public IP is not on this computer's network card (gateway mode). Empty (the default) keeps the local behaviour:
    /// the servers are started with <c>-resolveIP:loopback</c> and every player is told the address they reached this
    /// computer on. <c>public</c> asks a public IP service; any other value is a DNS name or an IPv4 address.
    /// Players on this computer or a private network (LAN) are still told the address they used.
    /// </summary>
    public string GameAddress { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets how often (seconds) a looked up <see cref="GameAddress"/> (<c>public</c> or a DNS name) is looked
    /// up again, so that a changed public IP is advertised without a restart. 0 turns it off; otherwise 30 to 86400.
    /// </summary>
    public int GameAddressRefreshSeconds { get; set; } = 300;

    /// <summary>
    /// Gets or sets the URLs the web bridge listens on.
    /// </summary>
    public string WebUrls { get; set; } = "http://0.0.0.0:8080";

    /// <summary>
    /// Gets or sets the web client root directory relative to the bridge folder.
    /// </summary>
    public string WebRoot { get; set; } = "wwwroot";

    /// <summary>
    /// Gets or sets the game data directory relative to the bridge folder.
    /// </summary>
    public string DataPath { get; set; } = "../Data";

    /// <summary>
    /// Gets or sets the vendor directory relative to the bridge folder.
    /// </summary>
    public string VendorPath { get; set; } = "vendor";

    /// <summary>
    /// Gets or sets the hosts the WebSocket-to-TCP relay may connect to.
    /// </summary>
    public string[] RelayAllowedHosts { get; set; } = ["127.0.0.1", "localhost"];

    /// <summary>
    /// Gets or sets a value indicating whether loopback relay connections are allowed.
    /// </summary>
    public bool RelayAllowLoopback { get; set; } = true;

    /// <summary>
    /// Gets or sets the relay TCP connect timeout in seconds.
    /// </summary>
    public int RelayConnectTimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// Gets or sets the idle timeout in seconds before silent GameServer and ConnectServer sockets are closed.
    /// </summary>
    public int ConnectionIdleTimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// Gets or sets the maximum simultaneous connections allowed from one non-exempt IP at the pre-auth gate.
    /// </summary>
    public int PreAuthMaxConcurrentPerIp { get; set; } = 64;

    /// <summary>
    /// Gets or sets the pre-auth connection burst limit per non-exempt IP.
    /// </summary>
    public int PreAuthBurstPerIp { get; set; } = 48;

    /// <summary>
    /// Gets or sets the pre-auth connection token refill rate per second per non-exempt IP.
    /// </summary>
    public double PreAuthReplenishPerSecond { get; set; } = 12.0;

    /// <summary>
    /// Gets or sets the per-connection malformed-packet strike limit before flagging that connection.
    /// </summary>
    public int PreAuthMalformedStrikeThreshold { get; set; } = 5;

    /// <summary>
    /// Gets or sets the per-IP malformed-packet strike limit within the strike window before temporarily banning a non-exempt IP.
    /// </summary>
    public int PreAuthMalformedIpStrikeThreshold { get; set; } = 25;

    /// <summary>
    /// Gets or sets how many seconds a non-exempt IP is temporarily banned after exceeding <see cref="PreAuthMalformedIpStrikeThreshold"/>.
    /// </summary>
    public double PreAuthBanSeconds { get; set; } = 120.0;

    /// <summary>
    /// Gets or sets the per-connection rate-tracking token burst limit.
    /// </summary>
    public int PreAuthConnectionRateBurst { get; set; } = 60;

    /// <summary>
    /// Gets or sets the per-connection rate-tracking token refill rate per second.
    /// </summary>
    public double PreAuthConnectionRateReplenishPerSecond { get; set; } = 30.0;

    /// <summary>
    /// Gets or sets a value indicating whether loopback addresses (<c>127.0.0.1</c>, <c>::1</c>) are exempt from pre-auth IP throttling.
    /// </summary>
    public bool PreAuthExemptLoopback { get; set; } = true;

    /// <summary>
    /// Gets or sets IP addresses or CIDR ranges (e.g. trusted proxies, NAT gateways, or LAN cafes) exempt from pre-auth IP throttling.
    /// </summary>
    public List<string> PreAuthExemptIps { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether the bridge starts PostgreSQL and the game server automatically.
    /// </summary>
    public bool LauncherEnabled { get; set; }

    /// <summary>
    /// Gets or sets the PostgreSQL <c>bin</c> directory relative to the bridge folder.
    /// </summary>
    public string PostgresPath { get; set; } = "../postgres/bin";

    /// <summary>
    /// Gets or sets the save directory relative to the bridge folder.
    /// </summary>
    public string SavePath { get; set; } = "../save";

    /// <summary>
    /// Gets or sets the server directory relative to the bridge folder.
    /// </summary>
    public string ServerPath { get; set; } = "../server";

    /// <summary>
    /// Gets or sets the server executable name.
    /// </summary>
    public string ServerProgram { get; set; } = "HNMO.Startup";

    /// <summary>
    /// Gets or sets the URL opened in the browser when HNMO finishes starting.
    /// </summary>
    public string OpenBrowserUrl { get; set; } = "http://localhost:8080/";

    /// <summary>
    /// Gets or sets the database host mode: <c>local</c> (default, launcher-managed PostgreSQL) or <c>external</c> (host-managed PostgreSQL).
    /// Environment-only deployments may alternatively configure <c>DB_HOST</c>, <c>DB_PORT</c>, <c>DB_NAME</c>, <c>DB_ADMIN_USER</c>,
    /// <c>DB_ADMIN_PW</c>, <c>DB_SSL_MODE</c>/<c>PGSSLMODE</c>, <c>DB_SSL_ROOT_CERT</c>/<c>PGSSLROOTCERT</c>,
    /// <c>HNMO_SHARED_DB_NAME</c>, <c>HNMO_HA_LEASE=1</c>, and <c>HNMO_DATA_PROTECTION_DB=1</c>.
    /// </summary>
    public string DatabaseMode { get; set; } = "local";

    /// <summary>
    /// Gets or sets the database host name or IP address.
    /// </summary>
    public string DatabaseHost { get; set; } = "localhost";

    /// <summary>
    /// Gets or sets the database name.
    /// </summary>
    public string DatabaseName { get; set; } = "hnmo";

    /// <summary>
    /// Gets or sets the database user name.
    /// </summary>
    public string DatabaseUser { get; set; } = "postgres";

    /// <summary>
    /// Gets or sets the database password.
    /// </summary>
    public string DatabasePassword { get; set; } = "admin";

    /// <summary>
    /// Gets or sets the PostgreSQL SSL/TLS mode (<c>Disable</c>, <c>Allow</c>, <c>Prefer</c>, <c>Require</c>, <c>VerifyCA</c>, <c>VerifyFull</c>), or empty for driver default.
    /// </summary>
    public string DatabaseSslMode { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional path to a PEM root CA certificate for verifying an external PostgreSQL server certificate.
    /// </summary>
    public string DatabaseRootCertPath { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether <see cref="DatabaseMode"/> is configured for an external PostgreSQL server.</summary>
    [JsonIgnore]
    public bool IsExternalDatabase => string.Equals(this.DatabaseMode?.Trim(), "external", StringComparison.OrdinalIgnoreCase);

    /// <summary>Resolves the effective shared host database name (<see cref="SharedHostDatabaseName"/>, else <see cref="DatabaseName"/>, else <c>hnmo</c>).</summary>
    /// <returns>The resolved database name.</returns>
    public string ResolveSharedHostDatabaseName()
    {
        if (!string.IsNullOrWhiteSpace(this.SharedHostDatabaseName))
        {
            return this.SharedHostDatabaseName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(this.DatabaseName))
        {
            return this.DatabaseName.Trim();
        }

        return "hnmo";
    }

    /// <summary>
    /// JSON property name for the standalone Classic realm switch.
    /// </summary>
    public const string ClassicEnabledKey = "ClassicEnabled";

    /// <summary>Gets or sets a value indicating whether pinned standalone Shared Host mode is enabled (<c>HNMO_HOST_MODE=shared</c> owning <see cref="AdminPort"/> and <see cref="ConnectServerPort"/> with split per-realm databases).</summary>
    public bool StandaloneSharedHostMode { get; set; }

    /// <summary>Gets or sets the shared host database name (default <c>hnmo</c>).</summary>
    public string SharedHostDatabaseName { get; set; } = "hnmo";

    /// <summary>Gets or sets an optional stable identifier for this host node in active/standby leasing.</summary>
    public string NodeId { get; set; } = string.Empty;

    /// <summary>Gets or sets this node's active/standby role (<c>active</c> default, <c>standby</c>, or <c>draining</c>).</summary>
    public string NodeRole { get; set; } = "active";

    /// <summary>Gets or sets optional failover website URLs advertised to launchers for multi-node fallback.</summary>
    public List<string> FailoverUrls { get; set; } = [];

    /// <summary>Gets the parsed <see cref="HnmoNodeRole"/> (defaults to <see cref="HnmoNodeRole.Active"/>).</summary>
    [JsonIgnore]
    public HnmoNodeRole ParsedNodeRole => HostLeaseRules.TryParseNodeRole(this.NodeRole, out var parsed) ? parsed : HnmoNodeRole.Active;

    /// <summary>Resolves a stable non-empty node identifier (configured <see cref="NodeId"/> or sanitized machine name), optionally qualified by <paramref name="roleKey"/>.</summary>
    /// <param name="roleKey">Optional scoped lease role key (<c>shared</c>, <c>realm:s6</c>, etc.) to prevent sibling-process collisions.</param>
    /// <returns>The node identifier.</returns>
    public string ResolveNodeId(string? roleKey = null)
        => HostLeaseRules.ResolveNodeId(this.NodeId, roleKey);

    /// <summary>
    /// Gets or sets a value indicating whether Season 6.3 game servers are enabled for players.
    /// When <c>false</c> (S9-only or Classic-only host), S6.3 game ports are closed and hidden.
    /// Defaults to <see langword="true"/> so existing host settings keep Season 6.3 enabled.
    /// </summary>
    public bool SeasonSixEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the launcher runs a Season 9 game server program
    /// (its own database, ports 100 higher, admin panel on the next port; accounts and coins shared).
    /// </summary>
    public bool SeasonNineEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the launcher also starts the HNMO Arena program: battles across servers
    /// and seasons (its own database, ports 200 higher, admin panel two ports up; accounts shared).
    /// Requires both <see cref="SeasonSixEnabled"/> and <see cref="SeasonNineEnabled"/>.
    /// </summary>
    public bool ArenaEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the launcher also starts the Classic 0.97d game server program
    /// (its own database, ports 300 higher, admin panel three ports up; accounts and coins shared).
    /// </summary>
    public bool ClassicEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this install already configured multiple concurrent seasons before 1.0.8
    /// and is grandfathered to continue running and re-saving without requiring an HNMO Hub link (requires valid HMAC signature).
    /// </summary>
    public bool GrandfatheredMultiSeason { get; set; }

    /// <summary>Gets or sets the grandfather migration schema version stamped at first 1.0.8+ load.</summary>
    public int GrandfatheredVersion { get; set; }

    /// <summary>Gets or sets the sealed canonical season set admitted by pre-1.0.8 grandfathering.</summary>
    public string[]? GrandfatheredSeasons { get; set; }

    /// <summary>Gets or sets the HMAC-SHA256 signature protecting <see cref="GrandfatheredVersion"/> and <see cref="GrandfatheredSeasons"/>.</summary>
    public string? GrandfatheredSignature { get; set; }

    /// <summary>
    /// Gets the verified grandfathered season set populated only after <see cref="HostSettingsStore"/> validates
    /// the HMAC signature and folder migration seal (never deserialized directly from JSON).
    /// </summary>
    [JsonIgnore]
    public IReadOnlySet<string>? VerifiedGrandfatheredSeasons { get; internal set; }

    /// <summary>
    /// Gets or sets unrecognized JSON extension properties so save/load round-trips preserve future flags.
    /// </summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>
    /// Gets a value indicating whether legacy 1.0.7 settings loaded with <c>ArenaEnabled = true</c> while
    /// Season 6.3 or Season 9 was off so the UI can show a notice until the host explicitly saves.
    /// </summary>
    [JsonIgnore]
    public bool ArenaAutoDisabledOnLoad { get; set; }

    /// <summary>
    /// Gets a value indicating whether at least one runnable playable game realm is enabled
    /// (Season 6.3, Season 9, or Classic when <see cref="HnmoSeasonInstance.SupportsClassicStandalone"/> is true).
    /// </summary>
    [JsonIgnore]
    public bool HasEnabledPlayableRealm =>
        this.SeasonSixEnabled
        || this.SeasonNineEnabled
        || (HnmoSeasonInstance.SupportsClassicStandalone && (this.ClassicEnabled || this.HasClassicExtensionEnabled()));

    /// <summary>
    /// Gets or sets the player license file path (relative to the package root or server directory).
    /// </summary>
    public string LicenseFilePath { get; set; } = "license.hnmo";

    /// <summary>
    /// The current version identifier of the host responsibility disclaimer.
    /// </summary>
    public const string CurrentHostDisclaimerVersion = "2026-12-10";

    /// <summary>
    /// Gets or sets the host timezone ID for the admin panel and daily schedules.
    /// Empty defaults to Sydney (<c>Australia/Sydney</c>).
    /// </summary>
    public string TimeZoneId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the host's quiet time (HH:mm, 24 hours, in <see cref="TimeZoneId"/>): HNMO installs a newer version by
    /// itself at this time, at most three days after it was seen (owner, 12 Dec 2026). Empty means 04:00.
    /// </summary>
    public string HostUpdateQuietTime { get; set; } = "04:00";

    /// <summary>
    /// Gets or sets the UTC timestamp when the host accepted the software developer disclaimer.
    /// </summary>
    public DateTimeOffset? HostDisclaimerAcceptedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the version of the host disclaimer that was accepted.
    /// </summary>
    public string? HostDisclaimerVersion { get; set; }

    /// <summary>
    /// Gets or sets the login name of the host admin account (K3).
    /// Empty falls back to the earliest created admin account.
    /// </summary>
    public string HostLoginName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the stable id of the host admin user (K3). Set once from <see cref="HostLoginName"/>; from then on
    /// only this user is the host, so a login deleted and created again with the same name is not.
    /// </summary>
    public string HostAdminUserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the game account logins that act as the host in the game (K3: GM chat commands that give items,
    /// zen, points or stats). A game login is never matched against an admin login.
    /// </summary>
    public List<string> HostGameAccounts { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether admin-created/gift items are bound by default (K3).
    /// </summary>
    public bool GiftBoundByDefault { get; set; } = true;

    /// <summary>
    /// Gets or sets after how many days from the gift a bound gift item becomes tradable (K3). It keeps its gift trace.
    /// 0 keeps bound items bound until the host unbinds them.
    /// </summary>
    public int GiftAutoUnbindDays { get; set; }

    /// <summary>
    /// Gets or sets how many days an event reward waits in the Season 9 Gremory Case before it expires (1-365, default 7).
    /// </summary>
    public int GremoryEventRewardDays { get; set; } = 7;

    /// <summary>
    /// Gets or sets a value indicating whether the GM item chat command is enabled (K3, off by default).
    /// </summary>
    public bool GmItemChatCommandEnabled { get; set; }

    /// <summary>
    /// Gets or sets the admins delegated by the host to give items/coins, with optional per-day limits (K3).
    /// </summary>
    public List<GiftDelegateRule> GiftDelegates { get; set; } = [];

    /// <summary>
    /// Gets or sets seeded test account login names whose passwords were changed and need host review.
    /// </summary>
    public List<string> TestAccountReviewAccounts { get; set; } = [];

    /// <summary>
    /// Gets or sets the AdminPanel Google sign-in mode (<c>""</c>/<c>"auto"</c>, <c>"hub_relay"</c>, <c>"direct"</c>, or <c>"off"</c>).
    /// Defaults to empty (<c>auto</c>, preferring the HNMO Hub OIDC relay when configured).
    /// </summary>
    public string AdminGoogleSignInMode { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the AdminPanel's own Google OAuth Web Client ID for optional direct OIDC (<c>Model B</c>).
    /// Never shared with or fallen back to the player website's Google Client ID.
    /// </summary>
    public string AdminGoogleClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the DataProtection-encrypted Google OAuth Client Secret for optional direct OIDC (<c>Model B</c>).
    /// </summary>
    public string AdminGoogleProtectedClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets optional explicit public HTTPS origin(s) allowed for AdminPanel Google OAuth callbacks behind a reverse proxy
    /// (for example <c>https://mu.example.com</c>, comma-separated).
    /// </summary>
    public string AdminGoogleAllowedOrigin { get; set; } = string.Empty;

    /// <summary>
    /// IANA ids of common host timezones and their Windows ids, for a program without ICU on Windows
    /// (InvariantGlobalization, as the launcher), where <see cref="TimeZoneInfo.TryConvertIanaIdToWindowsId(string, out string?)"/>
    /// finds nothing.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> CommonIanaToWindows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Asia/Ho_Chi_Minh"] = "SE Asia Standard Time",
        ["Asia/Saigon"] = "SE Asia Standard Time",
        ["Asia/Bangkok"] = "SE Asia Standard Time",
        ["Asia/Jakarta"] = "SE Asia Standard Time",
        ["Asia/Singapore"] = "Singapore Standard Time",
        ["Asia/Kuala_Lumpur"] = "Singapore Standard Time",
        ["Asia/Manila"] = "Singapore Standard Time",
        ["Asia/Shanghai"] = "China Standard Time",
        ["Asia/Hong_Kong"] = "China Standard Time",
        ["Asia/Taipei"] = "Taipei Standard Time",
        ["Asia/Tokyo"] = "Tokyo Standard Time",
        ["Asia/Seoul"] = "Korea Standard Time",
        ["Australia/Sydney"] = "AUS Eastern Standard Time",
        ["Australia/Melbourne"] = "AUS Eastern Standard Time",
        ["Australia/Canberra"] = "AUS Eastern Standard Time",
        ["Australia/Brisbane"] = "E. Australia Standard Time",
        ["Australia/Adelaide"] = "Cen. Australia Standard Time",
        ["Australia/Darwin"] = "AUS Central Standard Time",
        ["Australia/Perth"] = "W. Australia Standard Time",
        ["Australia/Hobart"] = "Tasmania Standard Time",
        ["Pacific/Auckland"] = "New Zealand Standard Time",
        ["Europe/London"] = "GMT Standard Time",
        ["Europe/Berlin"] = "W. Europe Standard Time",
        ["Europe/Paris"] = "Romance Standard Time",
        ["America/New_York"] = "Eastern Standard Time",
        ["America/Chicago"] = "Central Standard Time",
        ["America/Denver"] = "Mountain Standard Time",
        ["America/Los_Angeles"] = "Pacific Standard Time",
        ["America/Sao_Paulo"] = "E. South America Standard Time",
        ["Etc/UTC"] = "UTC",
        ["UTC"] = "UTC",
    };

    /// <summary>Creates a season-admission snapshot copying enabled flags and verified grandfather metadata.</summary>
    /// <returns>The copied <see cref="HostSettings"/> instance.</returns>
    public HostSettings CloneAdmissionSnapshot() => new()
    {
        SeasonSixEnabled = this.SeasonSixEnabled,
        SeasonNineEnabled = this.SeasonNineEnabled,
        ArenaEnabled = this.ArenaEnabled,
        ClassicEnabled = this.ClassicEnabled,
        GrandfatheredMultiSeason = this.GrandfatheredMultiSeason,
        GrandfatheredVersion = this.GrandfatheredVersion,
        GrandfatheredSeasons = this.GrandfatheredSeasons is { } gs ? [.. gs] : null,
        GrandfatheredSignature = this.GrandfatheredSignature,
        VerifiedGrandfatheredSeasons = this.VerifiedGrandfatheredSeasons is { } vs
            ? new HashSet<string>(vs, StringComparer.OrdinalIgnoreCase)
            : null,
    };

    /// <summary>Gets the active primary regular season key (<c>s6</c>, <c>s9</c>, or <c>classic</c>).</summary>
    /// <returns>The primary season key.</returns>
    public string GetPrimarySeason() =>
        this.SeasonSixEnabled
            ? HnmoSeasonInstance.SeasonSix
            : this.SeasonNineEnabled
                ? HnmoSeasonInstance.SeasonNine
                : HnmoSeasonInstance.SupportsClassicStandalone && (this.ClassicEnabled || this.HasClassicExtensionEnabled())
                    ? HnmoSeasonInstance.Classic
                    : HnmoSeasonInstance.SeasonSix;

    /// <summary>Checks whether a boolean JSON extension flag (such as <see cref="ClassicEnabledKey"/>) is enabled.</summary>
    /// <param name="key">The extension property key.</param>
    /// <returns><c>true</c> if present with boolean <see langword="true"/>.</returns>
    public bool IsExtensionFlagTrue(string key)
    {
        if (this.ExtensionData is null)
        {
            return false;
        }

        foreach (var entry in this.ExtensionData)
        {
            if (string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase)
                && entry.Value.ValueKind == JsonValueKind.True)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasClassicExtensionEnabled() => this.IsExtensionFlagTrue(ClassicEnabledKey);

    /// <summary>Gets the active primary AdminPanel HTTP port (pinned <see cref="AdminPort"/> in <see cref="StandaloneSharedHostMode"/>; otherwise Season 6.3, Season 9, or Classic).</summary>
    /// <returns>The primary admin port.</returns>
    public int GetPrimaryAdminPort() =>
        this.StandaloneSharedHostMode
            ? this.AdminPort
            : !this.SeasonSixEnabled && this.SeasonNineEnabled
                ? this.AdminPort + 1
                : !this.SeasonSixEnabled && !this.SeasonNineEnabled && HnmoSeasonInstance.SupportsClassicStandalone && (this.ClassicEnabled || this.HasClassicExtensionEnabled())
                    ? this.AdminPort + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic)
                    : this.AdminPort;

    /// <summary>Gets the active primary ConnectServer TCP port (pinned <see cref="ConnectServerPort"/> in <see cref="StandaloneSharedHostMode"/>; otherwise Season 6.3, Season 9, or Classic).</summary>
    /// <returns>The primary connect server port.</returns>
    public int GetPrimaryConnectServerPort() =>
        this.StandaloneSharedHostMode
            ? this.ConnectServerPort
            : !this.SeasonSixEnabled && this.SeasonNineEnabled
                ? this.ConnectServerPort + HnmoSeasonInstance.SeasonNinePortOffset
                : !this.SeasonSixEnabled && !this.SeasonNineEnabled && HnmoSeasonInstance.SupportsClassicStandalone && (this.ClassicEnabled || this.HasClassicExtensionEnabled())
                    ? this.ConnectServerPort + HnmoSeasonInstance.ClassicPortOffset
                    : this.ConnectServerPort;

    /// <summary>Gets the owner identifier of the AdminPanel host (<c>shared</c> in <see cref="StandaloneSharedHostMode"/>; otherwise <see cref="GetPrimarySeason"/>).</summary>
    /// <returns>The AdminPanel host identifier.</returns>
    public string GetAdminPanelHostSeason() =>
        this.StandaloneSharedHostMode ? "shared" : this.GetPrimarySeason();

    /// <summary>Gets the ConnectServer host mode (<see cref="HnmoHostMode.Shared"/> in <see cref="StandaloneSharedHostMode"/>; otherwise <see cref="HnmoHostMode.AllInOne"/>).</summary>
    /// <returns>The ConnectServer host mode.</returns>
    public HnmoHostMode GetConnectServerHostMode() =>
        this.StandaloneSharedHostMode ? HnmoHostMode.Shared : HnmoHostMode.AllInOne;

    /// <summary>
    /// Resolves <paramref name="timeZoneId"/>, falling back to Sydney when empty or unknown so existing servers
    /// keep Sydney schedules until the host picks another zone. An id of the other kind (IANA on Windows, Windows on
    /// Linux) is converted where the system can, else through a short list of common zones, before it falls back.
    /// </summary>
    /// <param name="timeZoneId">The configured timezone ID.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
        => HnmoTime.ResolveZone(timeZoneId);

    /// <summary>
    /// Returns whether <paramref name="timeZoneId"/> is empty (uses the Sydney default) or names a valid system timezone.
    /// </summary>
    /// <param name="timeZoneId">The candidate timezone identifier.</param>
    /// <returns><see langword="true"/> when empty or valid; otherwise <see langword="false"/>.</returns>
    public static bool IsValidTimeZoneId(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return true;
        }

        var trimmed = timeZoneId.Trim();
        if (HnmoTime.TryFindConfiguredZone(trimmed, TimeZoneInfo.FindSystemTimeZoneById) is not null)
        {
            return true;
        }

        return string.Equals(trimmed, "Australia/Sydney", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "AUS Eastern Standard Time", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a quiet time is empty (04:00) or a time of day like 04:00 or 4:30 (24 hours).</summary>
    /// <param name="value">The setting.</param>
    /// <returns><c>true</c> when valid.</returns>
    public static bool IsValidQuietTime(string? value) =>
        string.IsNullOrWhiteSpace(value)
        || TimeOnly.TryParseExact(value.Trim(), ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);

    /// <summary>
    /// Resolves the host's configured timezone from <c>save/hnmo-settings.json</c>,
    /// defaulting to Sydney when not set.
    /// </summary>
    /// <returns>The active <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo CurrentTimeZone()
    {
        var settings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        return ResolveTimeZone(settings?.TimeZoneId);
    }

    /// <summary>
    /// Converts a UTC timestamp into the host's currently configured timezone.
    /// </summary>
    /// <param name="utc">The UTC timestamp.</param>
    /// <returns>The timestamp in <see cref="CurrentTimeZone"/>.</returns>
    public static DateTime ConvertFromUtc(DateTime utc)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), CurrentTimeZone());

    /// <summary>
    /// Converts an unspecified wall-clock timestamp in <paramref name="zone"/> (or <see cref="CurrentTimeZone"/>) to UTC,
    /// advancing skipped DST gap times to the first valid minute and resolving ambiguous fall-back times to the earlier occurrence.
    /// </summary>
    /// <param name="local">The local wall-clock timestamp.</param>
    /// <param name="zone">The target timezone, or <see langword="null"/> for <see cref="CurrentTimeZone"/>.</param>
    /// <returns>The UTC instant.</returns>
    public static DateTime ConvertToUtc(DateTime local, TimeZoneInfo? zone = null)
    {
        var resolvedZone = zone ?? CurrentTimeZone();
        var wall = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        for (var minute = 0; minute < 24 * 60 && resolvedZone.IsInvalidTime(wall); minute++)
        {
            wall = wall.AddMinutes(1);
        }

        if (resolvedZone.IsAmbiguousTime(wall))
        {
            var earlierOffset = resolvedZone.GetAmbiguousTimeOffsets(wall).Max();
            return DateTime.SpecifyKind(wall - earlierOffset, DateTimeKind.Utc);
        }

        return TimeZoneInfo.ConvertTimeToUtc(wall, resolvedZone);
    }
}

/// <summary>
/// Host-delegated gift permission and optional per-day limits for a non-host admin (K3).
/// </summary>
public sealed class GiftDelegateRule
{
    /// <summary>Gets or sets the delegated admin's login name.</summary>
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the game account logins that act as this delegate in the game (GM chat commands).</summary>
    public List<string> GameAccounts { get; set; } = [];

    /// <summary>
    /// Gets or sets the maximum items per host day. <see langword="null"/> (a rule saved before the limits were
    /// required) counts as <see cref="DefaultDailyItemLimit"/>.
    /// </summary>
    public int? DailyItemLimit { get; set; }

    /// <summary>
    /// Gets or sets the maximum coins per host day. <see langword="null"/> counts as <see cref="DefaultDailyCoinLimit"/>.
    /// </summary>
    public int? DailyCoinLimit { get; set; }

    /// <summary>
    /// Gets or sets the maximum zen per host day. <see langword="null"/> counts as <see cref="DefaultDailyZenLimit"/>.
    /// </summary>
    public long? DailyZenLimit { get; set; }

    /// <summary>
    /// Gets or sets the maximum level-up, master-level-up and stat points per host day. <see langword="null"/> counts as
    /// <see cref="DefaultDailyPointLimit"/>.
    /// </summary>
    public long? DailyPointLimit { get; set; }

    /// <summary>Gets the item limit of a rule without one.</summary>
    public static int DefaultDailyItemLimit => 20;

    /// <summary>Gets the coin limit of a rule without one.</summary>
    public static int DefaultDailyCoinLimit => 10_000;

    /// <summary>Gets the zen limit of a rule without one.</summary>
    public static long DefaultDailyZenLimit => 100_000_000;

    /// <summary>Gets the point limit of a rule without one.</summary>
    public static long DefaultDailyPointLimit => 1_000;

    /// <summary>Gets or sets the host login name who granted the delegation.</summary>
    public string GrantedBy { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when the delegation was granted.</summary>
    public DateTimeOffset GrantedAtUtc { get; set; }
}
