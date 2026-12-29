// <copyright file="AdminPrincipalValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Security.Claims;
using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Revalidates admin principals against stored user state and security stamps (§4.2).</summary>
public sealed class AdminPrincipalValidator(
    Func<Guid, CancellationToken, Task<AdminUser?>> userLookup,
    TimeSpan? cacheDuration = null,
    TimeProvider? time = null)
{
    /// <summary>Maximum number of cached validation entries.</summary>
    public const int MaxCacheEntries = 1_000;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _cacheDuration = cacheDuration ?? TimeSpan.Zero;
    private readonly ConcurrentDictionary<Guid, CachedStatus> _cache = new();

    /// <summary>Validates <paramref name="principal"/> and returns its current status.</summary>
    /// <param name="principal">The claims principal.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The validation status.</returns>
    public async Task<AdminPrincipalStatus> ValidateAsync(ClaimsPrincipal? principal, CancellationToken cancellationToken = default)
    {
        if (principal?.Identity?.IsAuthenticated is not true)
        {
            return AdminPrincipalStatus.Invalid;
        }

        var idStr = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var stamp = principal.FindFirst(AdminLoginService.SecurityStampClaimType)?.Value;
        if (!Guid.TryParse(idStr, out var userId) || string.IsNullOrWhiteSpace(stamp))
        {
            return AdminPrincipalStatus.Invalid;
        }

        var now = this._time.GetUtcNow();
        if (this._cacheDuration > TimeSpan.Zero
            && this._cache.TryGetValue(userId, out var cached)
            && cached.ExpiresAt > now)
        {
            return string.Equals(cached.SecurityStamp, stamp, StringComparison.Ordinal)
                && !cached.IsDisabled
                && RolesMatch(principal, cached.Role)
                ? AdminPrincipalStatus.Valid
                : AdminPrincipalStatus.Invalid;
        }

        var user = await userLookup(userId, cancellationToken).ConfigureAwait(false);
        if (user is null
            || user.IsDisabled
            || !string.Equals(user.SecurityStamp, stamp, StringComparison.Ordinal)
            || !RolesMatch(principal, user.Role))
        {
            this._cache.TryRemove(userId, out _);
            return AdminPrincipalStatus.Invalid;
        }

        if (this._cacheDuration > TimeSpan.Zero)
        {
            if (this._cache.Count >= MaxCacheEntries)
            {
                this._cache.Clear();
            }

            this._cache[userId] = new CachedStatus(user.SecurityStamp, user.IsDisabled, user.Role, now + this._cacheDuration);
        }

        return AdminPrincipalStatus.Valid;
    }

    private static bool RolesMatch(ClaimsPrincipal principal, string storedRole)
    {
        var expected = AdminRoles.GetEffectiveRoles(storedRole).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actual = principal.FindAll(ClaimTypes.Role)
            .SelectMany(c => AdminRoles.GetEffectiveRoles(c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return expected.SetEquals(actual);
    }

    private sealed record CachedStatus(string SecurityStamp, bool IsDisabled, string Role, DateTimeOffset ExpiresAt);
}
