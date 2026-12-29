// <copyright file="AdminLoginFailureTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;

/// <summary>Tracks consecutive failed login attempts per normalized login name across requests and circuits.</summary>
public sealed class AdminLoginFailureTracker
{
    private const int MaxEntries = 10_000;

    private readonly ConcurrentDictionary<string, int> _failures = new(StringComparer.Ordinal);

    /// <summary>Gets the current failed attempt count for <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The failure count.</returns>
    public int GetFailures(string loginName)
    {
        var key = Normalize(loginName);
        return key.Length == 0 ? 0 : this._failures.GetValueOrDefault(key);
    }

    /// <summary>Stores the updated failed attempt count for <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="count">The updated count.</param>
    public void SetFailures(string loginName, int count)
    {
        var key = Normalize(loginName);
        if (key.Length == 0)
        {
            return;
        }

        if (count <= 0)
        {
            this._failures.TryRemove(key, out _);
            return;
        }

        if (this._failures.Count >= MaxEntries && !this._failures.ContainsKey(key))
        {
            this._failures.Clear();
        }

        this._failures[key] = count;
    }

    private static string Normalize(string? loginName)
        => string.IsNullOrWhiteSpace(loginName) ? string.Empty : loginName.Trim().ToUpperInvariant();
}
