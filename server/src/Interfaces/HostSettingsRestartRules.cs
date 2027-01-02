// <copyright file="HostSettingsRestartRules.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

/// <summary>
/// Single source of truth classifying every <see cref="HostSettings"/> property into startup-only
/// (requires a server restart) versus live-reloaded, and tracking whether the running process's
/// saved settings differ from what it started with.
/// </summary>
public static class HostSettingsRestartRules
{
    private static readonly ConditionalWeakTable<object, HostSettings> ProcessBaselines = new();

    /// <summary>
    /// Gets all <see cref="HostSettings"/> property names that are read only at process startup
    /// and therefore require a restart to take effect.
    /// </summary>
    public static IReadOnlySet<string> StartupOnlyFields { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(HostSettings.WebPort),
        nameof(HostSettings.AdminPort),
        nameof(HostSettings.ConnectServerPort),
        nameof(HostSettings.DatabasePort),
        nameof(HostSettings.PortOffset),
        nameof(HostSettings.WebUrls),
        nameof(HostSettings.GameAddress),
        nameof(HostSettings.GameAddressRefreshSeconds),
        nameof(HostSettings.LanDiscoveryEnabled),
        nameof(HostSettings.ConnectionIdleTimeoutSeconds),
        nameof(HostSettings.ManagementControlPort),
        nameof(HostSettings.PreAuthMaxConcurrentPerIp),
        nameof(HostSettings.PreAuthBurstPerIp),
        nameof(HostSettings.PreAuthReplenishPerSecond),
        nameof(HostSettings.PreAuthMalformedStrikeThreshold),
        nameof(HostSettings.PreAuthMalformedIpStrikeThreshold),
        nameof(HostSettings.PreAuthBanSeconds),
        nameof(HostSettings.PreAuthConnectionRateBurst),
        nameof(HostSettings.PreAuthConnectionRateReplenishPerSecond),
        nameof(HostSettings.PreAuthExemptLoopback),
        nameof(HostSettings.PreAuthExemptIps),
        nameof(HostSettings.DatabaseHost),
        nameof(HostSettings.DatabaseName),
        nameof(HostSettings.DatabaseUser),
        nameof(HostSettings.DatabasePassword),
        nameof(HostSettings.StandaloneSharedHostMode),
        nameof(HostSettings.SharedHostDatabaseName),
        nameof(HostSettings.PostgresPath),
        nameof(HostSettings.SavePath),
        nameof(HostSettings.ServerPath),
        nameof(HostSettings.ServerProgram),
        nameof(HostSettings.DataPath),
        nameof(HostSettings.VendorPath),
        nameof(HostSettings.WebRoot),
        nameof(HostSettings.LauncherEnabled),
        nameof(HostSettings.RelayAllowedHosts),
        nameof(HostSettings.RelayAllowLoopback),
        nameof(HostSettings.RelayConnectTimeoutSeconds),
        nameof(HostSettings.TimeZoneId),
        nameof(HostSettings.SeasonSixEnabled),
        nameof(HostSettings.SeasonNineEnabled),
        nameof(HostSettings.ArenaEnabled),
        nameof(HostSettings.ClassicEnabled),
        nameof(HostSettings.HiddenSeasons),
    };

    /// <summary>
    /// Gets all <see cref="HostSettings"/> property names that are read live or represent transient/metadata state
    /// and do not require a server restart.
    /// </summary>
    public static IReadOnlySet<string> LiveFields { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(HostSettings.PublicAddress),
        nameof(HostSettings.UpnpEnabled),
        nameof(HostSettings.ShowTailscaleToPlayers),
        nameof(HostSettings.HubRemoteControlUntilUtc),
        nameof(HostSettings.WindowTheme),
        nameof(HostSettings.UpnpIncludeWebPort),
        nameof(HostSettings.UpnpIncludeGamePorts),
        nameof(HostSettings.UpnpLeaseDurationSeconds),
        nameof(HostSettings.AllowSameAccountInMultipleSeasons),
        nameof(HostSettings.HubDirectoryPublicListing),
        nameof(HostSettings.OpenBrowserUrl),
        nameof(HostSettings.GrandfatheredMultiSeason),
        nameof(HostSettings.GrandfatheredVersion),
        nameof(HostSettings.GrandfatheredSeasons),
        nameof(HostSettings.GrandfatheredSignature),
        nameof(HostSettings.VerifiedGrandfatheredSeasons),
        nameof(HostSettings.OnlyOldSeason),
        nameof(HostSettings.IsSeasonNineDataMissing),
        nameof(HostSettings.ExtensionData),
        nameof(HostSettings.ArenaAutoDisabledOnLoad),
        nameof(HostSettings.IsOldCopy),
        nameof(HostSettings.IsFromMissingFile),
        nameof(HostSettings.LicenseFilePath),
        nameof(HostSettings.HostUpdateQuietTime),
        nameof(HostSettings.HostDisclaimerAcceptedAtUtc),
        nameof(HostSettings.HostDisclaimerVersion),
        nameof(HostSettings.HostLoginName),
        nameof(HostSettings.HostAdminUserId),
        nameof(HostSettings.HostGameAccounts),
        nameof(HostSettings.GiftBoundByDefault),
        nameof(HostSettings.WelcomeCoins),
        nameof(HostSettings.WelcomeCoinType),
        nameof(HostSettings.GiftAutoUnbindDays),
        nameof(HostSettings.GremoryEventRewardDays),
        nameof(HostSettings.GmItemChatCommandEnabled),
        nameof(HostSettings.GiftDelegates),
        nameof(HostSettings.TestAccountReviewAccounts),
        nameof(HostSettings.AdminGoogleSignInMode),
        nameof(HostSettings.AdminGoogleClientId),
        nameof(HostSettings.AdminGoogleProtectedClientSecret),
        nameof(HostSettings.AdminGoogleAllowedOrigin),
        nameof(HostSettings.TrustedControlProxies),
        nameof(HostSettings.ManagementAllowedPeers),
        nameof(HostSettings.PublicDomainUrl),
        nameof(HostSettings.CloudflaredMode),
        nameof(HostSettings.CloudflaredAutoStart),
        nameof(HostSettings.CloudflaredBinaryPath),
        nameof(HostSettings.CloudflaredExpectedSha256),
        nameof(HostSettings.CloudflaredExposeAdminOptIn),
        nameof(HostSettings.R2Enabled),
        nameof(HostSettings.R2AccountId),
        nameof(HostSettings.R2BucketName),
        nameof(HostSettings.R2S3Endpoint),
        nameof(HostSettings.R2AccessKeyId),
        nameof(HostSettings.R2PublicBaseUrl),
        nameof(HostSettings.Brand),
        nameof(HostSettings.HasEnabledPlayableRealm),
    };

    /// <summary>Returns whether changing <paramref name="propertyName"/> requires a server restart.</summary>
    /// <param name="propertyName">A <see cref="HostSettings"/> property name.</param>
    /// <returns><c>true</c> if the property is startup-only.</returns>
    public static bool RequiresRestart(string propertyName) => StartupOnlyFields.Contains(propertyName);

    /// <summary>
    /// Gets or captures the process-start baseline for the given settings service instance so restart-required
    /// changes remain visible across page reloads until the server actually restarts.
    /// </summary>
    /// <param name="settingsServiceKey">The singleton settings service instance.</param>
    /// <param name="loadCurrent">Loads the current settings if not yet captured for this process.</param>
    /// <returns>The captured baseline.</returns>
    public static HostSettings GetOrCaptureProcessBaseline(object settingsServiceKey, Func<HostSettings> loadCurrent) =>
        ProcessBaselines.GetValue(settingsServiceKey, _ => CloneBaseline(loadCurrent()));

    /// <summary>Creates a snapshot of all startup-only <see cref="HostSettings"/> fields.</summary>
    /// <param name="s">The source settings.</param>
    /// <returns>A cloned <see cref="HostSettings"/> containing the startup-only values.</returns>
    public static HostSettings CloneBaseline(HostSettings s) => new()
    {
        WebPort = s.WebPort,
        AdminPort = s.AdminPort,
        ConnectServerPort = s.ConnectServerPort,
        DatabasePort = s.DatabasePort,
        PortOffset = s.PortOffset,
        WebUrls = s.WebUrls,
        GameAddress = s.GameAddress,
        GameAddressRefreshSeconds = s.GameAddressRefreshSeconds,
        LanDiscoveryEnabled = s.LanDiscoveryEnabled,
        ConnectionIdleTimeoutSeconds = s.ConnectionIdleTimeoutSeconds,
        ManagementControlPort = s.ManagementControlPort,
        PreAuthMaxConcurrentPerIp = s.PreAuthMaxConcurrentPerIp,
        PreAuthBurstPerIp = s.PreAuthBurstPerIp,
        PreAuthReplenishPerSecond = s.PreAuthReplenishPerSecond,
        PreAuthMalformedStrikeThreshold = s.PreAuthMalformedStrikeThreshold,
        PreAuthMalformedIpStrikeThreshold = s.PreAuthMalformedIpStrikeThreshold,
        PreAuthBanSeconds = s.PreAuthBanSeconds,
        PreAuthConnectionRateBurst = s.PreAuthConnectionRateBurst,
        PreAuthConnectionRateReplenishPerSecond = s.PreAuthConnectionRateReplenishPerSecond,
        PreAuthExemptLoopback = s.PreAuthExemptLoopback,
        PreAuthExemptIps = [.. s.PreAuthExemptIps],
        DatabaseHost = s.DatabaseHost,
        DatabaseName = s.DatabaseName,
        DatabaseUser = s.DatabaseUser,
        DatabasePassword = s.DatabasePassword,
        StandaloneSharedHostMode = s.StandaloneSharedHostMode,
        SharedHostDatabaseName = s.SharedHostDatabaseName,
        PostgresPath = s.PostgresPath,
        SavePath = s.SavePath,
        ServerPath = s.ServerPath,
        ServerProgram = s.ServerProgram,
        DataPath = s.DataPath,
        VendorPath = s.VendorPath,
        WebRoot = s.WebRoot,
        LauncherEnabled = s.LauncherEnabled,
        RelayAllowedHosts = [.. s.RelayAllowedHosts],
        RelayAllowLoopback = s.RelayAllowLoopback,
        RelayConnectTimeoutSeconds = s.RelayConnectTimeoutSeconds,
        TimeZoneId = s.TimeZoneId,
        SeasonSixEnabled = s.SeasonSixEnabled,
        SeasonNineEnabled = s.SeasonNineEnabled,
        ArenaEnabled = s.ArenaEnabled,
        ClassicEnabled = s.ClassicEnabled,
        HiddenSeasons = [.. s.HiddenSeasons],
    };

    /// <summary>Returns whether any startup-only field differs between <paramref name="baseline"/> and <paramref name="saved"/>.</summary>
    /// <param name="baseline">The process-start baseline.</param>
    /// <param name="saved">The currently saved settings.</param>
    /// <param name="hasNewDbPassword">Whether a new database password was just entered.</param>
    /// <returns><c>true</c> if a restart is required.</returns>
    public static bool RequiresRestartChange(HostSettings? baseline, HostSettings saved, bool hasNewDbPassword = false)
    {
        if (hasNewDbPassword)
        {
            return true;
        }

        if (baseline is null)
        {
            return false;
        }

        return baseline.WebPort != saved.WebPort
            || baseline.AdminPort != saved.AdminPort
            || baseline.ConnectServerPort != saved.ConnectServerPort
            || baseline.DatabasePort != saved.DatabasePort
            || baseline.PortOffset != saved.PortOffset
            || !string.Equals(baseline.WebUrls, saved.WebUrls, StringComparison.Ordinal)
            || !string.Equals(baseline.GameAddress, saved.GameAddress, StringComparison.OrdinalIgnoreCase)
            || baseline.GameAddressRefreshSeconds != saved.GameAddressRefreshSeconds
            || baseline.LanDiscoveryEnabled != saved.LanDiscoveryEnabled
            || baseline.ConnectionIdleTimeoutSeconds != saved.ConnectionIdleTimeoutSeconds
            || baseline.ManagementControlPort != saved.ManagementControlPort
            || baseline.PreAuthMaxConcurrentPerIp != saved.PreAuthMaxConcurrentPerIp
            || baseline.PreAuthBurstPerIp != saved.PreAuthBurstPerIp
            || baseline.PreAuthReplenishPerSecond != saved.PreAuthReplenishPerSecond
            || baseline.PreAuthMalformedStrikeThreshold != saved.PreAuthMalformedStrikeThreshold
            || baseline.PreAuthMalformedIpStrikeThreshold != saved.PreAuthMalformedIpStrikeThreshold
            || baseline.PreAuthBanSeconds != saved.PreAuthBanSeconds
            || baseline.PreAuthConnectionRateBurst != saved.PreAuthConnectionRateBurst
            || baseline.PreAuthConnectionRateReplenishPerSecond != saved.PreAuthConnectionRateReplenishPerSecond
            || baseline.PreAuthExemptLoopback != saved.PreAuthExemptLoopback
            || !baseline.PreAuthExemptIps.SequenceEqual(saved.PreAuthExemptIps, StringComparer.OrdinalIgnoreCase)
            || !string.Equals(baseline.DatabaseHost, saved.DatabaseHost, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(baseline.DatabaseName, saved.DatabaseName, StringComparison.Ordinal)
            || !string.Equals(baseline.DatabaseUser, saved.DatabaseUser, StringComparison.Ordinal)
            || !string.Equals(baseline.DatabasePassword, saved.DatabasePassword, StringComparison.Ordinal)
            || baseline.StandaloneSharedHostMode != saved.StandaloneSharedHostMode
            || !string.Equals(baseline.SharedHostDatabaseName, saved.SharedHostDatabaseName, StringComparison.Ordinal)
            || !string.Equals(baseline.PostgresPath, saved.PostgresPath, StringComparison.Ordinal)
            || !string.Equals(baseline.SavePath, saved.SavePath, StringComparison.Ordinal)
            || !string.Equals(baseline.ServerPath, saved.ServerPath, StringComparison.Ordinal)
            || !string.Equals(baseline.ServerProgram, saved.ServerProgram, StringComparison.Ordinal)
            || !string.Equals(baseline.DataPath, saved.DataPath, StringComparison.Ordinal)
            || !string.Equals(baseline.VendorPath, saved.VendorPath, StringComparison.Ordinal)
            || !string.Equals(baseline.WebRoot, saved.WebRoot, StringComparison.Ordinal)
            || baseline.LauncherEnabled != saved.LauncherEnabled
            || !baseline.RelayAllowedHosts.SequenceEqual(saved.RelayAllowedHosts, StringComparer.OrdinalIgnoreCase)
            || baseline.RelayAllowLoopback != saved.RelayAllowLoopback
            || baseline.RelayConnectTimeoutSeconds != saved.RelayConnectTimeoutSeconds
            || !string.Equals(baseline.TimeZoneId, saved.TimeZoneId, StringComparison.Ordinal)
            || baseline.SeasonSixEnabled != saved.SeasonSixEnabled
            || baseline.SeasonNineEnabled != saved.SeasonNineEnabled
            || baseline.ArenaEnabled != saved.ArenaEnabled
            || baseline.ClassicEnabled != saved.ClassicEnabled
            || !baseline.HiddenSeasons.SequenceEqual(saved.HiddenSeasons, StringComparer.OrdinalIgnoreCase);
    }
}
