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
    /// Gets or sets the optional port offset applied to web, admin, connect, game, chat, and database ports
    /// when running a second HNMO copy on the same computer (<c>0</c> keeps the default ports).
    /// Overridden by the <c>HNMO_PORT_OFFSET</c> environment variable when set.
    /// </summary>
    public int PortOffset { get; set; }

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
    /// Gets or sets a value indicating whether automatic router port forwarding (UPnP IGD / NAT-PMP / PCP) is enabled.
    /// Defaults to <see langword="false"/> so no router requests occur until the host explicitly enables it.
    /// </summary>
    public bool UpnpEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the launcher of the players shows the Tailscale address of this computer with its
    /// QR code. Off, no player is told the address.
    /// </summary>
    public bool ShowTailscaleToPlayers { get; set; }

    /// <summary>
    /// Gets or sets until when the linked hub account may control this server; <see langword="null"/> (the default): not at all.
    /// See <see cref="HubRemoteControlConsent"/>.
    /// </summary>
    public DateTimeOffset? HubRemoteControlUntilUtc { get; set; }

    /// <summary>
    /// Gets or sets the theme of the server launcher: green, blue, gold, red or violet. The colours of <see cref="Brand"/> go before it.
    /// </summary>
    public string WindowTheme { get; set; } = "green";

    /// <summary>
    /// Gets or sets a value indicating whether the web game port is included in automatic router port forwarding.
    /// </summary>
    public bool UpnpIncludeWebPort { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether enabled realm game ports are included in automatic router port forwarding.
    /// </summary>
    public bool UpnpIncludeGamePorts { get; set; } = true;

    /// <summary>
    /// Gets or sets the requested router port-mapping lease duration in seconds (300 to 86400, default 3600).
    /// </summary>
    public int UpnpLeaseDurationSeconds { get; set; } = 3600;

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
    /// Gets or sets a value indicating whether one account may be signed in to more than one season at the same time.
    /// Defaults to <see langword="true"/> (allowed, matching 1.0.8 behaviour).
    /// </summary>
    public bool AllowSameAccountInMultipleSeasons { get; set; } = true;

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
    /// Gets or sets a value indicating whether LAN UDP 44409 auto-discovery responder (<c>LanDiscovery:Enabled</c>) is enabled (default ON).
    /// </summary>
    public bool LanDiscoveryEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether this host opts into the Hub Public Server Directory (<c>HubDirectory:PublicListing</c>, default OFF).
    /// </summary>
    public bool HubDirectoryPublicListing { get; set; }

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
    /// JSON property name for the standalone Classic realm switch.
    /// </summary>
    public const string ClassicEnabledKey = "ClassicEnabled";

    /// <summary>Gets or sets a value indicating whether pinned standalone Shared Host mode is enabled (<c>HNMO_HOST_MODE=shared</c> owning <see cref="AdminPort"/> and <see cref="ConnectServerPort"/> with split per-realm databases).</summary>
    public bool StandaloneSharedHostMode { get; set; }

    /// <summary>Gets or sets the shared host database name (default <c>hnmo</c>).</summary>
    public string SharedHostDatabaseName { get; set; } = "hnmo";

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
    /// Requires at least one other season enabled: <see cref="SeasonSixEnabled"/>, <see cref="SeasonNineEnabled"/>, or <see cref="ClassicEnabled"/>.
    /// </summary>
    public bool ArenaEnabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the launcher also starts the Classic 0.97d independent realm (its own
    /// database <c>_classic</c>, ports 300 higher, admin panel three ports up; accounts and shared coins use the shared database, while VIP and characters remain per-realm).
    /// Defaults to <c>false</c>.
    /// </summary>
    public bool ClassicEnabled { get; set; }

    /// <summary>
    /// Gets or sets canonical season keys (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) hidden from player-facing
    /// listings (<c>/api/website/launcher-info</c>) and marked <c>visible: false</c> in HVR status without locking host controls.
    /// </summary>
    public string[] HiddenSeasons { get; set; } = [];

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
    /// Gets the one season which had characters before 1.0.8, when it was the only one. It gives no further season; it
    /// is the one that runs when more seasons are on than the host may run.
    /// </summary>
    [JsonIgnore]
    public string? OnlyOldSeason { get; internal set; }

    /// <summary>Gets a value indicating whether the Season 9 data pack is missing, so that Season 9 can't run although it is on.</summary>
    [JsonIgnore]
    public bool IsSeasonNineDataMissing { get; internal set; }

    /// <summary>Gets a check whether the folder has a verified Hub link; <see langword="null"/> counts as not linked.</summary>
    [JsonIgnore]
    internal Func<bool>? HubLinkCheck { get; set; }

    /// <summary>
    /// Gets or sets how a server program asks for the primary season the launcher has written down
    /// (<see cref="PrimarySeasonFile"/>); not set in the launcher itself.
    /// </summary>
    [JsonIgnore]
    internal Func<string?>? LaunchedPrimaryCheck { get; set; }

    /// <summary>
    /// Gets or sets unrecognized JSON extension properties so save/load round-trips preserve future flags.
    /// </summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>
    /// Gets a value indicating whether legacy 1.0.7 settings loaded with <c>ArenaEnabled = true</c> while
    /// no other season (Season 6.3, Season 9, or Classic) was enabled so the UI can show a notice until the host explicitly saves.
    /// </summary>
    [JsonIgnore]
    public bool ArenaAutoDisabledOnLoad { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether these settings were not read from the file, because it couldn't be read:
    /// they are a copy from memory, or defaults in its place. They may be shown and used, but never saved.
    /// </summary>
    [JsonIgnore]
    public bool IsOldCopy { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether these settings come from memory, because the file was taken away while HNMO
    /// runs. They may be saved while the file is missing, but not over one which was put back.
    /// </summary>
    [JsonIgnore]
    public bool IsFromMissingFile { get; set; }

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
    /// The current version of the agreement a host accepts (<see cref="HostAgreement"/> has its text).
    /// </summary>
    public const string CurrentHostDisclaimerVersion = "2026-12-24";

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
    /// Gets or sets when the host accepted the agreement with the first account (UTC). For the reader of the settings
    /// only: whether the current agreement is accepted, <see cref="HostAgreementLog"/> says.
    /// </summary>
    public DateTimeOffset? HostDisclaimerAcceptedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the version of the agreement accepted with the first account.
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
    /// Gets or sets the coins a new player account gets once when it is made; 0 gives nothing.
    /// </summary>
    public int WelcomeCoins { get; set; } = 1000;

    /// <summary>
    /// Gets or sets the coin type of <see cref="WelcomeCoins"/>: <c>WCoinC</c>, <c>WCoinP</c> or <c>GoblinPoints</c>.
    /// </summary>
    public string WelcomeCoinType { get; set; } = "WCoinC";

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
    /// Gets or sets optional explicit private-network CIDR/IP entries (for example <c>100.64.0.10/32</c>)
    /// trusted to forward authenticated control API requests from a private-link management proxy.
    /// Public catch-all ranges (such as <c>0.0.0.0/0</c> or <c>::/0</c>) are always rejected.
    /// </summary>
    public List<string> TrustedControlProxies { get; set; } = [];

    /// <summary>
    /// Gets or sets optional explicit owner/management IP addresses or CIDR ranges allowed to reach
    /// <c>/api/control/pairing/redeem</c> and <c>/api/control/v2/*</c> directly over a private network.
    /// When configured (non-empty), blanket Tailscale (<c>100.64.0.0/10</c>) access is disabled so players
    /// on a shared game network cannot reach management endpoints.
    /// </summary>
    public List<string> ManagementAllowedPeers { get; set; } = [];

    /// <summary>
    /// Gets or sets an optional dedicated HTTP listener port for management control routes
    /// (<c>/api/control/pairing/*</c>, <c>/api/control/devices/*</c>, and <c>/api/control/v2/*</c>).
    /// <c>0</c> disables the separate listener (default). Can be overridden via <c>HNMO_MANAGEMENT_PORT</c>.
    /// </summary>
    public int ManagementControlPort { get; set; }

    /// <summary>
    /// Gets or sets the configured public HTTPS domain URL served through Cloudflare Tunnel
    /// (for example <c>https://mu.example.com</c>; empty when not configured).
    /// </summary>
    public string PublicDomainUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Cloudflare Tunnel mode (<c>"named"</c> or <c>"quick"</c>; defaults to <c>"named"</c>).
    /// </summary>
    public string CloudflaredMode { get; set; } = "named";

    /// <summary>
    /// Gets or sets a value indicating whether <c>cloudflared</c> starts automatically on bridge boot
    /// when a tunnel token is saved in <see cref="CloudflaredTokenStore"/>.
    /// </summary>
    public bool CloudflaredAutoStart { get; set; }

    /// <summary>
    /// Gets or sets an optional explicit path to the <c>cloudflared</c> binary.
    /// Empty auto-discovers next to HNMO or on <c>PATH</c>.
    /// </summary>
    public string CloudflaredBinaryPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional operator-pinned 64-character SHA-256 hex digest for <c>cloudflared</c>.
    /// Empty verifies against the built-in official Cloudflare release SHA-256 table.
    /// </summary>
    public string CloudflaredExpectedSha256 { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether AdminPanel (<c>/{adminPath}/*</c>) may be reached through
    /// a Cloudflare Tunnel. Defaults to <see langword="false"/> (fail-closed <c>403</c>).
    /// </summary>
    public bool CloudflaredExposeAdminOptIn { get; set; }

    /// <summary>Gets or sets a value indicating whether web game bulk assets load from Host's own Cloudflare R2 bucket.</summary>
    public bool R2Enabled { get; set; }

    /// <summary>Gets or sets Host's Cloudflare Account ID for R2 object storage.</summary>
    public string R2AccountId { get; set; } = string.Empty;

    /// <summary>Gets or sets Host's Cloudflare R2 bucket name for web game bulk assets.</summary>
    public string R2BucketName { get; set; } = string.Empty;

    /// <summary>Gets or sets Host's Cloudflare R2 S3-compatible endpoint (<c>https://&lt;accountId&gt;.r2.cloudflarestorage.com</c>).</summary>
    public string R2S3Endpoint { get; set; } = string.Empty;

    /// <summary>Gets or sets Host's Cloudflare R2 Access Key ID (the Secret Access Key lives exclusively in <see cref="CloudflareR2SecretStore"/>).</summary>
    public string R2AccessKeyId { get; set; } = string.Empty;

    /// <summary>Gets or sets Host's public HTTPS base URL for Cloudflare R2 bulk web assets (for example <c>https://assets.example.com</c>).</summary>
    public string R2PublicBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the unified host brand shared across Season 6.3, Season 9, Arena, Classic 0.97d, AdminPanel, Website, Web Game, Launcher, and Host Window.
    /// </summary>
    public HostBrandSettings Brand { get; set; } = new();

    /// <summary>
    /// Automatically migrates legacy Season 6.3 brand settings once when the shared brand is still unset.
    /// </summary>
    /// <param name="s6Name">The legacy Season 6.3 server name.</param>
    /// <param name="shortDescription">Optional legacy description.</param>
    /// <param name="accentColor">Optional legacy accent hex color.</param>
    /// <param name="backgroundColor">Optional legacy background hex color.</param>
    /// <param name="panelColor">Optional legacy panel hex color.</param>
    /// <param name="textColor">Optional legacy text hex color.</param>
    /// <param name="websiteLink">Optional legacy HTTPS website URL.</param>
    /// <param name="discordLink">Optional legacy HTTPS Discord invite.</param>
    /// <param name="zaloLink">Optional legacy HTTPS Zalo link.</param>
    /// <param name="facebookLink">Optional legacy HTTPS Facebook link.</param>
    /// <returns><c>true</c> if migration updated the shared brand; otherwise <c>false</c>.</returns>
    public bool ApplySeasonSixBrandMigration(
        string? s6Name,
        string? shortDescription = null,
        string? accentColor = null,
        string? backgroundColor = null,
        string? panelColor = null,
        string? textColor = null,
        string? websiteLink = null,
        string? discordLink = null,
        string? zaloLink = null,
        string? facebookLink = null)
    {
        this.Brand ??= new HostBrandSettings();
        return this.Brand.ApplySeasonSixMigration(
            s6Name,
            shortDescription,
            accentColor,
            backgroundColor,
            panelColor,
            textColor,
            websiteLink,
            discordLink,
            zaloLink,
            facebookLink);
    }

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

    /// <summary>Error key returned when an action would leave zero enabled seasons visible to players.</summary>
    public const string LastVisibleSeasonErrorKey = "last_visible_season";

    /// <summary>English error message shown when an action would leave zero enabled seasons visible to players.</summary>
    public const string LastVisibleSeasonMessageEn = "At least one season must stay visible to players.";

    /// <summary>Vietnamese error message shown when an action would leave zero enabled seasons visible to players.</summary>
    public const string LastVisibleSeasonMessageVi = "Phải để ít nhất một season hiện với người chơi.";

    /// <summary>Gets whether the given season is visible to players and shown in HVR (all four default to <see langword="true"/>).</summary>
    /// <param name="season">Raw or canonical season key.</param>
    /// <returns><see langword="false"/> only when explicitly hidden.</returns>
    public bool IsSeasonVisible(string? season)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var key) || this.HiddenSeasons is not { Length: > 0 } hidden)
        {
            return true;
        }

        foreach (var entry in hidden)
        {
            if (HnmoSeasonInstance.TryParse(entry, out var hiddenKey)
                && string.Equals(hiddenKey, key, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Gets whether at least one enabled season is visible to players.</summary>
    /// <returns><see langword="true"/> when at least one enabled season is not hidden.</returns>
    public bool HasAnyVisibleEnabledSeason()
        => HnmoSeasonInstance.AllSeasons.Any(s => HnmoSeasonInstance.IsEnabled(this, s.Key) && this.IsSeasonVisible(s.Key));

    /// <summary>Updates whether the given season is shown or hidden in <see cref="HiddenSeasons"/>.</summary>
    /// <param name="season">Raw or canonical season key.</param>
    /// <param name="visible"><see langword="true"/> to show; <see langword="false"/> to hide.</param>
    public void SetSeasonVisible(string? season, bool visible)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var key))
        {
            return;
        }

        var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (this.HiddenSeasons is { Length: > 0 } current)
        {
            foreach (var entry in current)
            {
                if (HnmoSeasonInstance.TryParse(entry, out var normalized))
                {
                    next.Add(normalized);
                }
            }
        }

        if (visible)
        {
            next.Remove(key);
        }
        else
        {
            next.Add(key);
        }

        this.HiddenSeasons = HnmoSeasonInstance.AllSeasons
            .Select(s => s.Key)
            .Where(next.Contains)
            .ToArray();
    }

    /// <summary>Creates a season-admission snapshot copying enabled flags and verified grandfather metadata.</summary>
    /// <returns>The copied <see cref="HostSettings"/> instance.</returns>
    public HostSettings CloneAdmissionSnapshot() => new()
    {
        SeasonSixEnabled = this.SeasonSixEnabled,
        SeasonNineEnabled = this.SeasonNineEnabled,
        ArenaEnabled = this.ArenaEnabled,
        ClassicEnabled = this.ClassicEnabled,
        HiddenSeasons = this.HiddenSeasons is { Length: > 0 } hs ? [.. hs] : [],
        GrandfatheredMultiSeason = this.GrandfatheredMultiSeason,
        GrandfatheredVersion = this.GrandfatheredVersion,
        GrandfatheredSeasons = this.GrandfatheredSeasons is { } gs ? [.. gs] : null,
        GrandfatheredSignature = this.GrandfatheredSignature,
        VerifiedGrandfatheredSeasons = this.VerifiedGrandfatheredSeasons is { } vs
            ? new HashSet<string>(vs, StringComparer.OrdinalIgnoreCase)
            : null,
        OnlyOldSeason = this.OnlyOldSeason,
        IsSeasonNineDataMissing = this.IsSeasonNineDataMissing,
        HubLinkCheck = this.HubLinkCheck,
        LaunchedPrimaryCheck = this.LaunchedPrimaryCheck,
    };

    /// <summary>
    /// Gets the primary season (<c>s6</c>, <c>s9</c>, or <c>classic</c>): the one whose program has the admin panel and
    /// the game port HNMO shows. It is the first one which is on and may run; a season which is on but must stay off
    /// (see <see cref="HnmoSeasonInstance.SeasonsWithoutHubLink"/>) is never the primary one while another one runs.
    /// </summary>
    /// <returns>The primary season key.</returns>
    public string GetPrimarySeason()
    {
        var first = this.GetFirstSeasonWhichIsOn();
        if (HnmoSeasonInstance.EnabledPlayableSeasons(this).Count <= SeasonAdmissionRules.UnlinkedMaxSeasons)
        {
            return first;
        }

        var withoutLink = HnmoSeasonInstance.SeasonsWithoutHubLink(this);
        if (withoutLink.Contains(first) || withoutLink.FirstOrDefault(s => s != HnmoSeasonInstance.Arena) is not { } running)
        {
            return first;
        }

        // Linked: every season which is on runs, but one the start had left off only once the host starts it.
        return this.HubLinkCheck?.Invoke() is true && this.LaunchedPrimaryCheck?.Invoke() != running ? first : running;
    }

    private string GetFirstSeasonWhichIsOn() =>
        this.SeasonSixEnabled
            ? HnmoSeasonInstance.SeasonSix
            : this.SeasonNineEnabled && !this.IsSeasonNineDataMissing
                ? HnmoSeasonInstance.SeasonNine
                : HnmoSeasonInstance.SupportsClassicStandalone && (this.ClassicEnabled || this.HasClassicExtensionEnabled())
                    ? HnmoSeasonInstance.Classic
                    : HnmoSeasonInstance.SeasonSix;

    /// <summary>Checks whether a boolean JSON extension flag is enabled.</summary>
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

    /// <summary>Gets the active primary AdminPanel HTTP port (pinned <see cref="AdminPort"/> in <see cref="StandaloneSharedHostMode"/>; otherwise the one of the primary season, <see cref="GetPrimarySeason"/>).</summary>
    /// <returns>The primary admin port.</returns>
    public int GetPrimaryAdminPort() =>
        this.StandaloneSharedHostMode
            ? this.AdminPort
            : this.AdminPort + HnmoSeasonInstance.AdminPortOffsetFor(this.GetPrimarySeason());

    /// <summary>Gets the active primary ConnectServer TCP port (pinned <see cref="ConnectServerPort"/> in <see cref="StandaloneSharedHostMode"/>; otherwise the one of the primary season, <see cref="GetPrimarySeason"/>).</summary>
    /// <returns>The primary connect server port.</returns>
    public int GetPrimaryConnectServerPort() =>
        this.StandaloneSharedHostMode
            ? this.ConnectServerPort
            : this.ConnectServerPort + HnmoSeasonInstance.PortOffsetFor(this.GetPrimarySeason());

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
    /// Normalizes a candidate Cloudflare public domain or HTTPS URL into an origin without path, query, or userinfo
    /// (for example <c>https://mu.example.com</c>), or returns <see cref="string.Empty"/> when invalid.
    /// </summary>
    /// <param name="value">Raw domain or HTTPS URL.</param>
    /// <returns>Normalized <c>https://host[:port]</c> origin or empty string.</returns>
    public static string NormalizePublicDomainUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > 260
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || HostBrandSettings.IsDisallowedHiddenUnicode(c) || c is '<' or '>' or '"' or '\'' or '\\'))
        {
            return string.Empty;
        }

        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || (uri.AbsolutePath != "/" && uri.AbsolutePath.Length > 0)
            || string.IsNullOrWhiteSpace(uri.Host)
            || Uri.CheckHostName(uri.Host) == UriHostNameType.Unknown)
        {
            return string.Empty;
        }

        return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
    }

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

/// <summary>
/// Unified host branding shared across every surface (AdminPanel, Website, Web Game, Desktop Launcher, Host Window)
/// and every realm (Season 6.3, Season 9, Arena, Classic 0.97d), stored once in <c>hnmo-settings.json</c>.
/// </summary>
public sealed class HostBrandSettings
{
    /// <summary>Fallback host name shown before a host configures its own name.</summary>
    public const string DefaultName = "HenryN Mu Online";

    /// <summary>Minimum allowed custom server name length.</summary>
    public const int MinCustomNameLength = 3;

    /// <summary>Maximum allowed custom server name length for new server names.</summary>
    public const int MaxCustomNameLength = 40;

    /// <summary>Maximum allowed host brand name length (including legacy saved names).</summary>
    public const int MaxNameLength = 60;

    /// <summary>Normalizes whitespace in a candidate server name.</summary>
    /// <param name="rawName">The raw server name input.</param>
    /// <returns>The normalized server name with collapsed whitespace.</returns>
    public static string NormalizeServerName(string? rawName) =>
        string.Join(' ', (rawName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Returns <c>true</c> when <paramref name="rawName"/> is blank or matches one of the built-in
    /// default server names (<c>"HenryN Mu Online"</c> or <c>"HNMO"</c>).
    /// </summary>
    /// <param name="rawName">The candidate server name.</param>
    /// <returns><c>true</c> if the name is blank or a default placeholder.</returns>
    public static bool IsDefaultServerName(string? rawName)
    {
        var normalized = NormalizeServerName(rawName);
        return normalized.Length == 0
            || string.Equals(normalized, DefaultName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "HNMO", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Maximum allowed short description length.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>Maximum allowed social/website link length.</summary>
    public const int MaxLinkLength = 200;

    /// <summary>Permanent unhideable software credit (English).</summary>
    public const string DefaultCreditEn = "Powered by HNMO, developed by HenryN";

    /// <summary>Permanent unhideable software credit (Vietnamese).</summary>
    public const string DefaultCreditVi = "Vận hành bởi HNMO, phát triển bởi HenryN";

    /// <summary>Permanent unhideable software developer disclaimer (English).</summary>
    public const string DisclaimerEn = "HNMO Developments only develops the software; this server is run by its host.";

    /// <summary>Permanent unhideable software developer disclaimer (Vietnamese).</summary>
    public const string DisclaimerVi = "HNMO Developments chỉ phát triển phần mềm; server này do chủ server vận hành.";

    /// <summary>Gets or sets the public server name shared across all surfaces and realms.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets a short plain-text description of the server.</summary>
    public string ShortDescription { get; set; } = string.Empty;

    /// <summary>Gets or sets the sanitized uploaded logo file name stored under the brand directory (e.g. <c>host-logo.png</c>).</summary>
    public string LogoFileName { get; set; } = string.Empty;

    /// <summary>Gets or sets a cache-busting revision token for the uploaded logo.</summary>
    public string LogoVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the sanitized uploaded icon file name stored under the brand directory (e.g. <c>host-icon.png</c>).</summary>
    public string IconFileName { get; set; } = string.Empty;

    /// <summary>Gets or sets a cache-busting revision token for the uploaded icon.</summary>
    public string IconVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the sanitized uploaded background file name stored under the brand directory (e.g. <c>host-background.png</c>).</summary>
    public string BackgroundFileName { get; set; } = string.Empty;

    /// <summary>Gets or sets a cache-busting revision token for the uploaded background.</summary>
    public string BackgroundVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional brand accent hex color (<c>#RRGGBB</c>).</summary>
    public string AccentColor { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional brand background hex color (<c>#RRGGBB</c>).</summary>
    public string BackgroundColor { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional brand panel hex color (<c>#RRGGBB</c>).</summary>
    public string PanelColor { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional brand text hex color (<c>#RRGGBB</c>).</summary>
    public string TextColor { get; set; } = string.Empty;

    /// <summary>Gets or sets the host's HTTPS website URL.</summary>
    public string WebsiteLink { get; set; } = string.Empty;

    /// <summary>Gets or sets the host's HTTPS Discord invite URL.</summary>
    public string DiscordLink { get; set; } = string.Empty;

    /// <summary>Gets or sets the host's HTTPS Zalo group URL.</summary>
    public string ZaloLink { get; set; } = string.Empty;

    /// <summary>Gets or sets the host's HTTPS Facebook page URL.</summary>
    public string FacebookLink { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether one-time migration from Season 6.3 has already run.</summary>
    public bool MigratedFromSeasonSix { get; set; }

    /// <summary>Gets the effective public host name (sanitized against HTML/control/bidi/zero-width chars), falling back to <see cref="DefaultName"/> when unset.</summary>
    [JsonIgnore]
    public string EffectiveName
    {
        get
        {
            var sanitized = SanitizeName(this.Name);
            return sanitized.Length == 0 ? DefaultName : sanitized;
        }
    }

    /// <summary>Gets the effective sanitized plain-text short description (control/bidi/zero-width and angle brackets stripped).</summary>
    [JsonIgnore]
    public string EffectiveShortDescription => SanitizeDescription(this.ShortDescription);

    /// <summary>Gets the monogram initial for badges when no logo image is configured.</summary>
    [JsonIgnore]
    public string Monogram
    {
        get
        {
            foreach (var ch in this.EffectiveName)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    return char.ToUpperInvariant(ch).ToString();
                }
            }

            return "H";
        }
    }

    /// <summary>Gets the effective public website logo URL for bridge/web consumers, or empty when no uploaded logo is stored.</summary>
    [JsonIgnore]
    public string EffectiveWebsiteLogoUrl =>
        !string.IsNullOrWhiteSpace(this.LogoFileName)
            ? (string.IsNullOrWhiteSpace(this.LogoVersion) ? "/website/brand-logo" : $"/website/brand-logo?v={Uri.EscapeDataString(this.LogoVersion.Trim())}")
            : string.Empty;

    /// <summary>Gets the effective public website icon URL for bridge/web consumers, or empty when no uploaded icon is stored.</summary>
    [JsonIgnore]
    public string EffectiveWebsiteIconUrl =>
        !string.IsNullOrWhiteSpace(this.IconFileName)
            ? (string.IsNullOrWhiteSpace(this.IconVersion) ? "/website/brand-icon" : $"/website/brand-icon?v={Uri.EscapeDataString(this.IconVersion.Trim())}")
            : string.Empty;

    /// <summary>Gets the effective public website background URL for bridge/web consumers, or empty when no uploaded background is stored.</summary>
    [JsonIgnore]
    public string EffectiveWebsiteBackgroundUrl =>
        !string.IsNullOrWhiteSpace(this.BackgroundFileName)
            ? (string.IsNullOrWhiteSpace(this.BackgroundVersion) ? "/website/brand-background" : $"/website/brand-background?v={Uri.EscapeDataString(this.BackgroundVersion.Trim())}")
            : string.Empty;

    /// <summary>Gets the effective AdminPanel logo URL, or empty when no uploaded logo is stored.</summary>
    [JsonIgnore]
    public string EffectiveAdminLogoUrl =>
        !string.IsNullOrWhiteSpace(this.LogoFileName)
            ? (string.IsNullOrWhiteSpace(this.LogoVersion) ? "/api/website/brand-logo" : $"/api/website/brand-logo?v={Uri.EscapeDataString(this.LogoVersion.Trim())}")
            : string.Empty;

    /// <summary>
    /// Returns whether <paramref name="ch"/> is a Unicode bidi control, zero-width char, or BOM
    /// (<c>U+200B–200F</c>, <c>U+202A–202E</c>, <c>U+2066–2069</c>, <c>U+FEFF</c>) not caught by <see cref="char.IsControl(char)"/>.
    /// </summary>
    /// <param name="ch">The character to test.</param>
    /// <returns><c>true</c> if disallowed.</returns>
    public static bool IsDisallowedHiddenUnicode(char ch) =>
        ch is (>= '\u200B' and <= '\u200F')
            or (>= '\u202A' and <= '\u202E')
            or (>= '\u2066' and <= '\u2069')
            or '\uFEFF';

    /// <summary>Sanitizes a candidate host name by stripping control/bidi/zero-width chars, angle brackets, and backslashes.</summary>
    /// <param name="value">Raw candidate name.</param>
    /// <returns>Sanitized name bounded to <see cref="MaxNameLength"/>, or empty if no letters/digits remain.</returns>
    public static string SanitizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var cleaned = new string(value
            .Where(c => !char.IsControl(c) && !IsDisallowedHiddenUnicode(c) && c != '<' && c != '>' && c != '\\')
            .ToArray()).Trim();
        if (cleaned.Length > MaxNameLength)
        {
            cleaned = cleaned[..MaxNameLength].Trim();
        }

        return cleaned.Any(char.IsLetterOrDigit) ? cleaned : string.Empty;
    }

    /// <summary>Sanitizes a short description by stripping control/bidi/zero-width chars and HTML angle brackets.</summary>
    /// <param name="value">Raw description.</param>
    /// <returns>Sanitized description bounded to <see cref="MaxDescriptionLength"/>.</returns>
    public static string SanitizeDescription(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var cleaned = new string(value
            .Where(c => !char.IsControl(c) && !IsDisallowedHiddenUnicode(c) && c != '<' && c != '>')
            .ToArray()).Trim();
        return cleaned.Length > MaxDescriptionLength ? cleaned[..MaxDescriptionLength].Trim() : cleaned;
    }

    /// <summary>Returns a trimmed 6-digit hex color (<c>#RRGGBB</c>) or empty string.</summary>
    /// <param name="value">Raw color string.</param>
    /// <returns>Valid <c>#RRGGBB</c> color or empty string.</returns>
    public static string SanitizeHexColor(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        return trimmed.Length == 7 && trimmed[0] == '#' && trimmed.Skip(1).All(Uri.IsHexDigit) ? trimmed : string.Empty;
    }

    /// <summary>Returns a safe normalized HTTPS link or empty string when invalid or non-HTTPS.</summary>
    /// <param name="value">Raw link.</param>
    /// <returns>Valid HTTPS link or empty string.</returns>
    public static string SanitizeHttpsLink(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0
            || trimmed.Length > MaxLinkLength
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || IsDisallowedHiddenUnicode(c) || c == '\\' || c == '<' || c == '>' || c == '"' || c == '\'')
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return string.Empty;
        }

        return uri.AbsoluteUri;
    }

    /// <summary>Gets the standardized credit line in the given language.</summary>
    /// <param name="vi">Whether Vietnamese is active.</param>
    /// <returns>The standardized credit text.</returns>
    public static string CreditText(bool vi) => vi ? DefaultCreditVi : DefaultCreditEn;

    /// <summary>Gets the standardized software developer disclaimer in the given language.</summary>
    /// <param name="vi">Whether Vietnamese is active.</param>
    /// <returns>The developer disclaimer text.</returns>
    public static string DisclaimerText(bool vi) => vi ? DisclaimerVi : DisclaimerEn;

    /// <summary>Creates a deep copy of this brand configuration.</summary>
    /// <returns>A cloned instance.</returns>
    public HostBrandSettings Clone() => new()
    {
        Name = this.Name,
        ShortDescription = this.ShortDescription,
        LogoFileName = this.LogoFileName,
        LogoVersion = this.LogoVersion,
        IconFileName = this.IconFileName,
        IconVersion = this.IconVersion,
        BackgroundFileName = this.BackgroundFileName,
        BackgroundVersion = this.BackgroundVersion,
        AccentColor = this.AccentColor,
        BackgroundColor = this.BackgroundColor,
        PanelColor = this.PanelColor,
        TextColor = this.TextColor,
        WebsiteLink = this.WebsiteLink,
        DiscordLink = this.DiscordLink,
        ZaloLink = this.ZaloLink,
        FacebookLink = this.FacebookLink,
        MigratedFromSeasonSix = this.MigratedFromSeasonSix,
    };

    /// <summary>
    /// Applies and sanitizes legacy Season 6.3 brand fields once when shared brand has not been configured or migrated yet.
    /// </summary>
    /// <returns><c>true</c> if migration applied changes; <c>false</c> when already migrated or explicitly set.</returns>
    internal bool ApplySeasonSixMigration(
        string? s6Name,
        string? shortDescription,
        string? accentColor,
        string? backgroundColor,
        string? panelColor,
        string? textColor,
        string? websiteLink,
        string? discordLink,
        string? zaloLink,
        string? facebookLink)
    {
        if (this.MigratedFromSeasonSix || !string.IsNullOrWhiteSpace(this.Name))
        {
            return false;
        }

        this.MigratedFromSeasonSix = true;
        var cleanName = SanitizeName(s6Name);
        if (cleanName.Length > 0)
        {
            this.Name = cleanName;
        }

        if (string.IsNullOrWhiteSpace(this.ShortDescription))
        {
            this.ShortDescription = SanitizeDescription(shortDescription);
        }

        if (string.IsNullOrWhiteSpace(this.AccentColor))
        {
            this.AccentColor = SanitizeHexColor(accentColor);
        }

        if (string.IsNullOrWhiteSpace(this.BackgroundColor))
        {
            this.BackgroundColor = SanitizeHexColor(backgroundColor);
        }

        if (string.IsNullOrWhiteSpace(this.PanelColor))
        {
            this.PanelColor = SanitizeHexColor(panelColor);
        }

        if (string.IsNullOrWhiteSpace(this.TextColor))
        {
            this.TextColor = SanitizeHexColor(textColor);
        }

        if (string.IsNullOrWhiteSpace(this.WebsiteLink))
        {
            this.WebsiteLink = SanitizeHttpsLink(websiteLink);
        }

        if (string.IsNullOrWhiteSpace(this.DiscordLink))
        {
            this.DiscordLink = SanitizeHttpsLink(discordLink);
        }

        if (string.IsNullOrWhiteSpace(this.ZaloLink))
        {
            this.ZaloLink = SanitizeHttpsLink(zaloLink);
        }

        if (string.IsNullOrWhiteSpace(this.FacebookLink))
        {
            this.FacebookLink = SanitizeHttpsLink(facebookLink);
        }

        return true;
    }
}
