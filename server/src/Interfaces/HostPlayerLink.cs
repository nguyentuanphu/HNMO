// <copyright file="HostPlayerLink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// The host's way from the test tools page into the web game (i230). The admin panel makes a code, the web server takes it
/// once within a minute and marks the browser as the host's own one. The mark only tells the game server who sits at the
/// host computer; neither it nor the code gives away the launcher's secret or opens the control page.
/// </summary>
public static class HostPlayerLink
{
    /// <summary>The path of the web server which takes the code.</summary>
    public const string Path = "/api/host-player";

    /// <summary>The cookie which marks the host's own browser.</summary>
    public const string CookieName = "hnmo_host_player";

    /// <summary>How long a code can be used.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    private static readonly ConcurrentDictionary<string, DateTimeOffset> UsedCodes = new(StringComparer.Ordinal);

    /// <summary>Makes a code.</summary>
    /// <param name="secret">The launcher's secret.</param>
    /// <param name="now">The time.</param>
    /// <returns>The code.</returns>
    public static string CreateCode(string secret, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        var content = string.Create(CultureInfo.InvariantCulture, $"{(now + Lifetime).ToUnixTimeSeconds()}.{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}");
        return $"{content}.{Sign(secret, "code", content)}";
    }

    /// <summary>Uses a code; the same one doesn't work twice.</summary>
    /// <param name="code">The code.</param>
    /// <param name="secret">The launcher's secret.</param>
    /// <param name="now">The time.</param>
    /// <returns>Whether the code was good.</returns>
    public static bool TryUseCode(string? code, string secret, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(secret) || code is not { Length: > 0 and < 200 } || code.Split('.') is not [var until, var number, var signature])
        {
            return false;
        }

        if (!Matches(signature, Sign(secret, "code", $"{until}.{number}"))
            || !long.TryParse(until, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds < now.ToUnixTimeSeconds())
        {
            return false;
        }

        foreach (var old in UsedCodes.Where(used => used.Value < now).ToList())
        {
            UsedCodes.TryRemove(old);
        }

        return UsedCodes.TryAdd(number, DateTimeOffset.FromUnixTimeSeconds(seconds).AddSeconds(1));
    }

    /// <summary>Gets the value of the cookie, which is good until HNMO starts again.</summary>
    /// <param name="secret">The launcher's secret.</param>
    /// <returns>The value.</returns>
    public static string CookieValue(string secret) => Sign(secret, "browser", string.Empty);

    /// <summary>Whether a cookie marks the host's own browser.</summary>
    /// <param name="cookie">The value of the cookie.</param>
    /// <param name="secret">The launcher's secret.</param>
    /// <returns><c>true</c> when it does.</returns>
    public static bool IsHostCookie(string? cookie, string secret)
        => !string.IsNullOrEmpty(secret) && !string.IsNullOrEmpty(cookie) && Matches(cookie, CookieValue(secret));

    private static bool Matches(string given, string expected)
        => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));

    private static string Sign(string secret, string purpose, string content)
        => Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"hnmo-host-player:{purpose}:{content}")));
}
