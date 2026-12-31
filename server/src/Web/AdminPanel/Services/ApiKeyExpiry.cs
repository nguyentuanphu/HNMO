// <copyright file="ApiKeyExpiry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.Persistence.AdminAuth;

/// <summary>The rules for the end date of an API key.</summary>
public static class ApiKeyExpiry
{
    /// <summary>How long before the end the panel warns.</summary>
    public static readonly TimeSpan WarningTime = TimeSpan.FromDays(14);

    /// <summary>Gets the end of a key.</summary>
    /// <param name="lifetime">How long the key can be used.</param>
    /// <param name="utcNow">The current time.</param>
    /// <returns>The end, or <see langword="null"/> for no end.</returns>
    public static DateTime? GetEnd(ApiKeyLifetime lifetime, DateTime utcNow) => lifetime switch
    {
        ApiKeyLifetime.Days30 => utcNow.AddDays(30),
        ApiKeyLifetime.Days90 => utcNow.AddDays(90),
        ApiKeyLifetime.Days365 => utcNow.AddDays(365),
        _ => null,
    };

    /// <summary>Determines whether a key still works but ends soon.</summary>
    /// <param name="key">The key.</param>
    /// <param name="utcNow">The current time.</param>
    /// <returns><see langword="true"/>, if the host should be warned.</returns>
    public static bool EndsSoon(ApiKey key, DateTime utcNow)
        => !key.IsDisabled && !key.IsExpired(utcNow) && key.ExpiresAt - utcNow <= WarningTime;

    /// <summary>Maps an existing key expiry timestamp to the closest <see cref="ApiKeyLifetime"/> preset.</summary>
    /// <param name="expiresAt">The current expiry timestamp, or <see langword="null"/> for no end.</param>
    /// <param name="utcNow">The current time.</param>
    /// <returns>The closest <see cref="ApiKeyLifetime"/> option.</returns>
    public static ApiKeyLifetime GetInitialLifetime(DateTime? expiresAt, DateTime utcNow)
    {
        if (expiresAt is not { } end)
        {
            return ApiKeyLifetime.NoEnd;
        }

        var remainingDays = (end - utcNow).TotalDays;
        return remainingDays switch
        {
            <= 45 => ApiKeyLifetime.Days30,
            <= 180 => ApiKeyLifetime.Days90,
            _ => ApiKeyLifetime.Days365,
        };
    }
}
