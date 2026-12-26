// <copyright file="SharedCoinRealm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Text;
using HNMO.Interfaces;

/// <summary>Resolves and sanitizes the canonical realm identifier used in cross-realm shared-coin keys.</summary>
public static class SharedCoinRealm
{
    /// <summary>The environment variable overriding the shared-coin realm identifier.</summary>
    public const string EnvironmentVariableName = "HNMO_REALM_ID";

    private const int MaximumLength = 48;

    /// <summary>Resolves and sanitizes the realm identifier using explicit override, environment variable, or current realm.</summary>
    /// <param name="realmId">An optional explicit realm identifier.</param>
    /// <returns>The sanitized realm identifier (lowercase <c>[a-z0-9_-]</c>, max 48 characters).</returns>
    public static string Resolve(string? realmId = null)
        => Resolve(realmId, Environment.GetEnvironmentVariable, HnmoSeasonInstance.Current);

    /// <summary>Resolves and sanitizes the realm identifier using the supplied variable reader and fallback season.</summary>
    /// <param name="realmId">An optional explicit realm identifier.</param>
    /// <param name="getVariable">An optional environment variable lookup.</param>
    /// <param name="fallbackSeason">The fallback season key when no explicit or environment realm identifier applies.</param>
    /// <returns>The sanitized realm identifier (lowercase <c>[a-z0-9_-]</c>, max 48 characters).</returns>
    public static string Resolve(string? realmId, Func<string, string?>? getVariable, string? fallbackSeason)
    {
        var fallback = NormalizeFallback(fallbackSeason);
        var candidate = !string.IsNullOrWhiteSpace(realmId)
            ? realmId.Trim()
            : getVariable?.Invoke(EnvironmentVariableName)?.Trim();

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return fallback;
        }

        var sanitized = Sanitize(candidate);
        return sanitized.Length > 0 ? sanitized : fallback;
    }

    private static string NormalizeFallback(string? fallbackSeason)
    {
        if (string.IsNullOrWhiteSpace(fallbackSeason))
        {
            return HnmoSeasonInstance.Current;
        }

        var sanitized = Sanitize(fallbackSeason.Trim());
        return sanitized.Length > 0 ? sanitized : HnmoSeasonInstance.Current;
    }

    private static string Sanitize(string input)
    {
        var lower = input.ToLowerInvariant();
        var builder = new StringBuilder(lower.Length);
        foreach (var ch in lower)
        {
            builder.Append(ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-' ? ch : '-');
        }

        var trimmed = builder.ToString().Trim('-');
        return trimmed.Length > MaximumLength ? trimmed[..MaximumLength] : trimmed;
    }
}
