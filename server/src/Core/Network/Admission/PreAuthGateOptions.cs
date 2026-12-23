// <copyright file="PreAuthGateOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Globalization;

/// <summary>
/// Configuration record and environment overrides for <see cref="PreAuthIpGate"/>.
/// </summary>
public sealed record PreAuthGateOptions
{
    /// <summary>Environment variable overriding <see cref="MaxConcurrentPerIp"/>.</summary>
    public const string EnvMaxConcurrentPerIp = "HNMO_PREAUTH_MAX_CONCURRENT_PER_IP";

    /// <summary>Environment variable overriding <see cref="BurstPerIp"/>.</summary>
    public const string EnvBurstPerIp = "HNMO_PREAUTH_BURST_PER_IP";

    /// <summary>Environment variable overriding <see cref="ReplenishPerSecond"/>.</summary>
    public const string EnvReplenishPerSecond = "HNMO_PREAUTH_REPLENISH_PER_SECOND";

    /// <summary>Environment variable overriding <see cref="MalformedStrikeThreshold"/>.</summary>
    public const string EnvMalformedThreshold = "HNMO_PREAUTH_MALFORMED_THRESHOLD";

    /// <summary>Environment variable overriding <see cref="MalformedIpStrikeThreshold"/>.</summary>
    public const string EnvMalformedIpThreshold = "HNMO_PREAUTH_MALFORMED_IP_THRESHOLD";

    /// <summary>Environment variable overriding <see cref="BanDuration"/> in seconds.</summary>
    public const string EnvBanSeconds = "HNMO_PREAUTH_BAN_SECONDS";

    /// <summary>Environment variable overriding <see cref="ConnectionRateBurst"/>.</summary>
    public const string EnvConnectionBurst = "HNMO_PREAUTH_CONNECTION_BURST";

    /// <summary>Environment variable overriding <see cref="ConnectionRateReplenishPerSecond"/>.</summary>
    public const string EnvConnectionReplenishPerSecond = "HNMO_PREAUTH_CONNECTION_REPLENISH_PER_SECOND";

    /// <summary>Environment variable overriding <see cref="AuthenticatedConnectionRateBurst"/>.</summary>
    public const string EnvAuthConnectionBurst = "HNMO_PREAUTH_AUTH_CONNECTION_BURST";

    /// <summary>Environment variable overriding <see cref="AuthenticatedConnectionRateReplenishPerSecond"/>.</summary>
    public const string EnvAuthConnectionReplenishPerSecond = "HNMO_PREAUTH_AUTH_CONNECTION_REPLENISH_PER_SECOND";

    /// <summary>Environment variable overriding <see cref="ExemptLoopback"/>.</summary>
    public const string EnvExemptLoopback = "HNMO_PREAUTH_EXEMPT_LOOPBACK";

    /// <summary>Environment variable appending entries to <see cref="ExemptIps"/>.</summary>
    public const string EnvExemptIps = "HNMO_PREAUTH_EXEMPT_IPS";

    /// <summary>Gets the maximum concurrent sockets permitted per normalized IP bucket.</summary>
    public int MaxConcurrentPerIp { get; init; } = PreAuthIpGate.DefaultMaxConcurrentPerIp;

    /// <summary>Gets the pre-auth accept token burst per IP.</summary>
    public int BurstPerIp { get; init; } = PreAuthIpGate.DefaultBurstPerIp;

    /// <summary>Gets the pre-auth accept token refill rate per second per IP.</summary>
    public double ReplenishPerSecond { get; init; } = PreAuthIpGate.DefaultReplenishPerSecond;

    /// <summary>Gets the per-connection malformed strike threshold.</summary>
    public int MalformedStrikeThreshold { get; init; } = PreAuthIpGate.DefaultMalformedStrikeThreshold;

    /// <summary>Gets the per-IP malformed strike threshold.</summary>
    public int MalformedIpStrikeThreshold { get; init; } = PreAuthIpGate.DefaultMalformedIpStrikeThreshold;

    /// <summary>Gets the sliding window length for malformed strikes.</summary>
    public TimeSpan StrikeWindow { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets the temporary ban duration applied after reaching the per-IP strike threshold.</summary>
    public TimeSpan BanDuration { get; init; } = PreAuthIpGate.DefaultBanDuration;

    /// <summary>Gets the unauthenticated packet/connection rate burst.</summary>
    public int ConnectionRateBurst { get; init; } = PreAuthIpGate.DefaultConnectionRateBurst;

    /// <summary>Gets the unauthenticated refill rate per second.</summary>
    public double ConnectionRateReplenishPerSecond { get; init; } = PreAuthIpGate.DefaultConnectionRateReplenishPerSecond;

    /// <summary>Gets the authenticated packet/connection rate burst.</summary>
    public int AuthenticatedConnectionRateBurst { get; init; } = PreAuthIpGate.DefaultAuthenticatedConnectionRateBurst;

    /// <summary>Gets the authenticated refill rate per second.</summary>
    public double AuthenticatedConnectionRateReplenishPerSecond { get; init; } = PreAuthIpGate.DefaultAuthenticatedConnectionRateReplenishPerSecond;

    /// <summary>Gets a value indicating whether loopback addresses bypass admission and strike gates.</summary>
    public bool ExemptLoopback { get; init; } = true;

    /// <summary>Gets explicit exempt IP addresses or CIDR ranges.</summary>
    public IReadOnlyList<string> ExemptIps { get; init; } = Array.Empty<string>();

    /// <summary>Gets the maximum number of tracked entries in IP and endpoint maps.</summary>
    public int MaxTrackedEntries { get; init; } = PreAuthIpGate.DefaultMaxTrackedEntries;

    /// <summary>Gets how long inactive unbanned entries must sit idle before opportunistic eviction.</summary>
    public TimeSpan IdleEntryExpiry { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Constructs options from defaults overlaid with environment variables.</summary>
    /// <returns>Effective options.</returns>
    public static PreAuthGateOptions FromEnvironment() => ApplyEnvironmentOverrides(new PreAuthGateOptions());

    /// <summary>Applies all recognized <c>HNMO_PREAUTH_*</c> environment variables onto <paramref name="baseOptions"/>.</summary>
    /// <param name="baseOptions">Starting options instance.</param>
    /// <returns>Updated options instance.</returns>
    public static PreAuthGateOptions ApplyEnvironmentOverrides(PreAuthGateOptions baseOptions)
    {
        ArgumentNullException.ThrowIfNull(baseOptions);

        var maxConcurrent = ReadIntMin1(EnvMaxConcurrentPerIp, baseOptions.MaxConcurrentPerIp);
        var burst = ReadIntMin1(EnvBurstPerIp, baseOptions.BurstPerIp);
        var replenish = ReadPositiveDouble(EnvReplenishPerSecond, baseOptions.ReplenishPerSecond);
        var malformed = ReadIntMin1(EnvMalformedThreshold, baseOptions.MalformedStrikeThreshold);
        var malformedIp = ReadIntMin1(EnvMalformedIpThreshold, baseOptions.MalformedIpStrikeThreshold);
        var banSeconds = ReadPositiveDouble(EnvBanSeconds, baseOptions.BanDuration.TotalSeconds);
        var connBurst = ReadIntMin1(EnvConnectionBurst, baseOptions.ConnectionRateBurst);
        var connReplenish = ReadPositiveDouble(EnvConnectionReplenishPerSecond, baseOptions.ConnectionRateReplenishPerSecond);
        var authBurst = ReadIntMin1(EnvAuthConnectionBurst, baseOptions.AuthenticatedConnectionRateBurst);
        var authReplenish = ReadPositiveDouble(EnvAuthConnectionReplenishPerSecond, baseOptions.AuthenticatedConnectionRateReplenishPerSecond);
        var exemptLoopback = ReadBool(EnvExemptLoopback, baseOptions.ExemptLoopback);

        var exemptList = new List<string>(baseOptions.ExemptIps ?? Array.Empty<string>());
        var envExempt = Environment.GetEnvironmentVariable(EnvExemptIps);
        if (!string.IsNullOrWhiteSpace(envExempt))
        {
            var separators = new[] { ',', ';', ' ', '\t', '\r', '\n' };
            foreach (var entry in envExempt.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                exemptList.Add(entry);
            }
        }

        return baseOptions with
        {
            MaxConcurrentPerIp = maxConcurrent,
            BurstPerIp = burst,
            ReplenishPerSecond = replenish,
            MalformedStrikeThreshold = malformed,
            MalformedIpStrikeThreshold = malformedIp,
            BanDuration = TimeSpan.FromSeconds(banSeconds),
            ConnectionRateBurst = connBurst,
            ConnectionRateReplenishPerSecond = connReplenish,
            AuthenticatedConnectionRateBurst = authBurst,
            AuthenticatedConnectionRateReplenishPerSecond = authReplenish,
            ExemptLoopback = exemptLoopback,
            ExemptIps = exemptList,
        };
    }

    private static int ReadIntMin1(string variable, int fallback)
    {
        var raw = Environment.GetEnvironmentVariable(variable);
        return int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 1
            ? parsed
            : fallback;
    }

    private static double ReadPositiveDouble(string variable, double fallback)
    {
        var raw = Environment.GetEnvironmentVariable(variable);
        return double.TryParse(raw?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed)
            && parsed > 0.0
            ? parsed
            : fallback;
    }

    private static bool ReadBool(string variable, bool fallback)
    {
        var raw = Environment.GetEnvironmentVariable(variable)?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return fallback;
        }

        return raw.ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "on" => true,
            "0" or "false" or "no" or "off" => false,
            _ => bool.TryParse(raw, out var parsed) ? parsed : fallback,
        };
    }
}
