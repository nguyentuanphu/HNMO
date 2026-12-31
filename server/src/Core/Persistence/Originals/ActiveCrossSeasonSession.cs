// <copyright file="ActiveCrossSeasonSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using HNMO.Interfaces;

/// <summary>Represents an active online session registered for an account in a specific season and server node.</summary>
/// <param name="LoginName">The account login name.</param>
/// <param name="Season">The season/realm identifier holding the session.</param>
/// <param name="ServerId">The game server identifier within the season.</param>
/// <param name="UpdatedUtc">The UTC timestamp when the session was last recorded or renewed.</param>
public sealed record ActiveCrossSeasonSession(string LoginName, string Season, int ServerId, DateTime UpdatedUtc)
{
    private static readonly string ProcessToken = Guid.NewGuid().ToString("N")[..8];

    /// <summary>Gets the default lifetime of a cross-season session mark before it is considered expired after a hard stop.</summary>
    public static TimeSpan DefaultLeaseDuration { get; } = TimeSpan.FromMinutes(2);

    /// <summary>Gets the default heartbeat renewal interval for an active cross-season session.</summary>
    public static TimeSpan HeartbeatInterval { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Resolves the owner identifier for cross-season session locking.
    /// Uses <c>HNMO_REALM_ID</c> when configured; otherwise appends a unique per-process token so two processes without <c>HNMO_REALM_ID</c> never count as one.
    /// </summary>
    /// <param name="explicitRealmId">An optional explicit realm identifier.</param>
    /// <param name="getVariable">An optional environment variable lookup.</param>
    /// <param name="fallbackSeason">The fallback season key when no explicit or environment value is configured.</param>
    /// <param name="processToken">Optional per-process token override (for deterministic tests).</param>
    /// <returns>The normalized owner identifier.</returns>
    public static string ResolveOwnerSeason(
        string? explicitRealmId = null,
        Func<string, string?>? getVariable = null,
        string? fallbackSeason = null,
        string? processToken = null)
    {
        var envReader = getVariable ?? Environment.GetEnvironmentVariable;
        if (!string.IsNullOrWhiteSpace(explicitRealmId) || !string.IsNullOrWhiteSpace(envReader(SharedCoinRealm.EnvironmentVariableName)))
        {
            return SharedCoinRealm.Resolve(explicitRealmId, envReader, fallbackSeason);
        }

        var baseSeason = SharedCoinRealm.Resolve(null, static _ => null, fallbackSeason ?? HnmoSeasonInstance.Current);
        var token = string.IsNullOrWhiteSpace(processToken) ? ProcessToken : processToken.Trim().ToLowerInvariant();
        return $"{baseSeason}-{token}";
    }
}
