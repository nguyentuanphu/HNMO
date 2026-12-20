// <copyright file="PreAuthGateOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Globalization;

/// <summary>
/// Configurable limits and exemption policy for <see cref="PreAuthIpGate"/>.
/// </summary>
public sealed record PreAuthGateOptions
{
    /// <summary>
    /// Gets the environment variable name overriding <see cref="MaxConcurrentPerIp"/>.
    /// </summary>
    public const string EnvMaxConcurrentPerIp = "HNMO_PREAUTH_MAX_CONCURRENT_PER_IP";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="BurstPerIp"/>.
    /// </summary>
    public const string EnvBurstPerIp = "HNMO_PREAUTH_BURST_PER_IP";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="ReplenishPerSecond"/>.
    /// </summary>
    public const string EnvReplenishPerSecond = "HNMO_PREAUTH_REPLENISH_PER_SECOND";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="MalformedStrikeThreshold"/>.
    /// </summary>
    public const string EnvMalformedThreshold = "HNMO_PREAUTH_MALFORMED_THRESHOLD";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="MalformedIpStrikeThreshold"/>.
    /// </summary>
    public const string EnvMalformedIpThreshold = "HNMO_PREAUTH_MALFORMED_IP_THRESHOLD";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="BanDuration"/> (in seconds).
    /// </summary>
    public const string EnvBanSeconds = "HNMO_PREAUTH_BAN_SECONDS";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="ConnectionRateBurst"/>.
    /// </summary>
    public const string EnvConnectionBurst = "HNMO_PREAUTH_CONNECTION_BURST";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="ConnectionRateReplenishPerSecond"/>.
    /// </summary>
    public const string EnvConnectionReplenishPerSecond = "HNMO_PREAUTH_CONNECTION_REPLENISH_PER_SECOND";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="AuthenticatedConnectionRateBurst"/>.
    /// </summary>
    public const string EnvAuthenticatedConnectionBurst = "HNMO_PREAUTH_AUTH_CONNECTION_BURST";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="AuthenticatedConnectionRateReplenishPerSecond"/>.
    /// </summary>
    public const string EnvAuthenticatedConnectionReplenishPerSecond = "HNMO_PREAUTH_AUTH_CONNECTION_REPLENISH_PER_SECOND";

    /// <summary>
    /// Gets the environment variable name overriding <see cref="ExemptLoopback"/>.
    /// </summary>
    public const string EnvExemptLoopback = "HNMO_PREAUTH_EXEMPT_LOOPBACK";

    /// <summary>
    /// Gets the environment variable name adding/overriding <see cref="ExemptIps"/> (comma- or semicolon-separated IPs or CIDRs).
    /// </summary>
    public const string EnvExemptIps = "HNMO_PREAUTH_EXEMPT_IPS";

    /// <summary>
    /// Gets or sets the maximum simultaneous connections allowed from a single non-exempt IP address.
    /// </summary>
    public int MaxConcurrentPerIp { get; set; } = PreAuthIpGate.DefaultMaxConcurrentPerIp;

    /// <summary>
    /// Gets or sets the connection token-bucket burst size per non-exempt IP address.
    /// </summary>
    public int BurstPerIp { get; set; } = PreAuthIpGate.DefaultBurstPerIp;

    /// <summary>
    /// Gets or sets the connection token refill rate per second per non-exempt IP address.
    /// </summary>
    public double ReplenishPerSecond { get; set; } = PreAuthIpGate.DefaultReplenishPerSecond;

    /// <summary>
    /// Gets or sets the per-connection malformed-packet strike threshold before that connection is marked blocked.
    /// </summary>
    public int MalformedStrikeThreshold { get; set; } = PreAuthIpGate.DefaultMalformedStrikeThreshold;

    /// <summary>
    /// Gets or sets the per-IP malformed-packet strike threshold within <see cref="StrikeWindow"/> before temporarily banning a non-exempt IP.
    /// </summary>
    public int MalformedIpStrikeThreshold { get; set; } = PreAuthIpGate.DefaultMalformedIpStrikeThreshold;

    /// <summary>
    /// Gets or sets the time window in which malformed-packet strikes accumulate.
    /// </summary>
    public TimeSpan StrikeWindow { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets how long a non-exempt IP is temporarily banned after reaching <see cref="MalformedIpStrikeThreshold"/>.
    /// </summary>
    public TimeSpan BanDuration { get; set; } = PreAuthIpGate.DefaultBanDuration;

    /// <summary>
    /// Gets or sets the per-connection event token-bucket burst limit.
    /// </summary>
    public int ConnectionRateBurst { get; set; } = PreAuthIpGate.DefaultConnectionRateBurst;

    /// <summary>
    /// Gets or sets the per-connection event token-bucket refill rate per second.
    /// </summary>
    public double ConnectionRateReplenishPerSecond { get; set; } = PreAuthIpGate.DefaultConnectionRateReplenishPerSecond;

    /// <summary>
    /// Gets or sets the generous post-login authenticated per-connection packet token-bucket burst limit.
    /// </summary>
    public int AuthenticatedConnectionRateBurst { get; set; } = PreAuthIpGate.DefaultAuthenticatedConnectionRateBurst;

    /// <summary>
    /// Gets or sets the generous post-login authenticated per-connection packet token-bucket refill rate per second.
    /// </summary>
    public double AuthenticatedConnectionRateReplenishPerSecond { get; set; } = PreAuthIpGate.DefaultAuthenticatedConnectionRateReplenishPerSecond;

    /// <summary>
    /// Gets or sets a value indicating whether loopback addresses (<c>127.0.0.1</c>, <c>::1</c>) are exempt from pre-auth IP caps.
    /// </summary>
    public bool ExemptLoopback { get; set; } = true;

    /// <summary>
    /// Gets or sets explicit IP addresses or CIDR prefixes exempt from pre-auth IP limits (e.g., trusted proxies, NAT gateways, LAN cafes).
    /// </summary>
    public IReadOnlyList<string> ExemptIps { get; set; } = [];

    /// <summary>
    /// Gets or sets the maximum number of tracked IP entries before idle/oldest eviction runs.
    /// </summary>
    public int MaxTrackedEntries { get; set; } = PreAuthIpGate.DefaultMaxTrackedEntries;

    /// <summary>
    /// Gets or sets how long an inactive IP entry is kept before pruning.
    /// </summary>
    public TimeSpan IdleEntryExpiry { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Builds default <see cref="PreAuthGateOptions"/> with any <c>HNMO_PREAUTH_*</c> environment overrides applied.
    /// </summary>
    /// <returns>The resolved options.</returns>
    public static PreAuthGateOptions FromEnvironment() => ApplyEnvironmentOverrides(new PreAuthGateOptions());

    /// <summary>
    /// Returns a copy of <paramref name="baseOptions"/> with any configured <c>HNMO_PREAUTH_*</c> environment overrides applied.
    /// </summary>
    /// <param name="baseOptions">The base options (for example loaded from <c>HostSettings</c>).</param>
    /// <returns>The resolved options.</returns>
    public static PreAuthGateOptions ApplyEnvironmentOverrides(PreAuthGateOptions baseOptions)
    {
        ArgumentNullException.ThrowIfNull(baseOptions);

        var maxConcurrent = ReadPositiveInt(EnvMaxConcurrentPerIp, baseOptions.MaxConcurrentPerIp);
        var burst = ReadPositiveInt(EnvBurstPerIp, baseOptions.BurstPerIp);
        var replenish = ReadPositiveDouble(EnvReplenishPerSecond, baseOptions.ReplenishPerSecond);
        var malformed = ReadPositiveInt(EnvMalformedThreshold, baseOptions.MalformedStrikeThreshold);
        var malformedIp = ReadPositiveInt(EnvMalformedIpThreshold, baseOptions.MalformedIpStrikeThreshold);
        var banSeconds = ReadPositiveDouble(EnvBanSeconds, baseOptions.BanDuration.TotalSeconds);
        var connBurst = ReadPositiveInt(EnvConnectionBurst, baseOptions.ConnectionRateBurst);
        var connReplenish = ReadPositiveDouble(EnvConnectionReplenishPerSecond, baseOptions.ConnectionRateReplenishPerSecond);
        var authConnBurst = ReadPositiveInt(EnvAuthenticatedConnectionBurst, baseOptions.AuthenticatedConnectionRateBurst);
        var authConnReplenish = ReadPositiveDouble(EnvAuthenticatedConnectionReplenishPerSecond, baseOptions.AuthenticatedConnectionRateReplenishPerSecond);
        var exemptLoopback = ReadBool(EnvExemptLoopback, baseOptions.ExemptLoopback);

        var exemptList = new List<string>(baseOptions.ExemptIps ?? []);
        var envExempt = Environment.GetEnvironmentVariable(EnvExemptIps);
        if (!string.IsNullOrWhiteSpace(envExempt))
        {
            foreach (var token in envExempt.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                exemptList.Add(token);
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
            AuthenticatedConnectionRateBurst = authConnBurst,
            AuthenticatedConnectionRateReplenishPerSecond = authConnReplenish,
            ExemptLoopback = exemptLoopback,
            ExemptIps = exemptList,
        };
    }

    private static int ReadPositiveInt(string variableName, int fallback)
    {
        var raw = Environment.GetEnvironmentVariable(variableName);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 1
            ? parsed
            : fallback;
    }

    private static double ReadPositiveDouble(string variableName, double fallback)
    {
        var raw = Environment.GetEnvironmentVariable(variableName);
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed > 0.0
            ? parsed
            : fallback;
    }

    private static bool ReadBool(string variableName, bool fallback)
    {
        var raw = Environment.GetEnvironmentVariable(variableName)?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return fallback;
        }

        if (raw is "1" or "true" or "TRUE" or "yes" or "on")
        {
            return true;
        }

        if (raw is "0" or "false" or "FALSE" or "no" or "off")
        {
            return false;
        }

        return bool.TryParse(raw, out var parsed) ? parsed : fallback;
    }
}
