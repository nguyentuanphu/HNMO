// <copyright file="ReverseProxyAuthenticationService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Security.Claims;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Http;

/// <summary>Authenticates reverse-proxy <c>GET /auth/proxy</c> requests with bounded 1-minute caching (§4.2, §8.1).</summary>
public sealed class ReverseProxyAuthenticationService(
    AdminPrincipalValidator validator,
    AdminAuditSettings auditSettings,
    Func<Task<bool>>? anyAdminUserExists = null,
    TimeProvider? time = null)
{
    /// <summary>Maximum number of cached valid checks.</summary>
    public const int MaxCacheEntries = 1_000;

    /// <summary>Cache duration for valid reverse-proxy checks (1 minute).</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, CachedAuthResult> _cache = new(StringComparer.Ordinal);

    /// <summary>Evaluates <paramref name="httpContext"/> and returns <c>204</c> with identity headers or <c>401</c>.</summary>
    /// <param name="httpContext">The HTTP context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The HTTP status code (<c>204</c> or <c>401</c>).</returns>
    public async Task<int> AuthenticateAsync(HttpContext httpContext, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var user = httpContext.User;
        if (user.Identity?.IsAuthenticated is true)
        {
            var loginName = user.Identity.Name ?? user.FindFirst(ClaimTypes.Name)?.Value ?? string.Empty;
            var stamp = user.FindFirst(AdminLoginService.SecurityStampClaimType)?.Value ?? string.Empty;
            var cacheKey = $"{loginName}:{stamp}";
            var now = this._time.GetUtcNow();

            if (!this._cache.TryGetValue(cacheKey, out var cached) || cached.ExpiresAt <= now)
            {
                var status = await validator.ValidateAsync(user, cancellationToken).ConfigureAwait(false);
                if (status == AdminPrincipalStatus.Invalid)
                {
                    this._cache.TryRemove(cacheKey, out _);
                    return StatusCodes.Status401Unauthorized;
                }

                if (this._cache.Count >= MaxCacheEntries)
                {
                    this._cache.Clear();
                }

                var role = ResolveHighestRole(user);
                cached = new CachedAuthResult(loginName, role, MapGrafanaRole(role), now + CacheDuration);
                this._cache[cacheKey] = cached;
            }

            httpContext.Response.Headers["X-HNMO-User"] = cached.User;
            httpContext.Response.Headers["X-HNMO-Role"] = cached.Role;
            httpContext.Response.Headers["X-HNMO-Grafana-Role"] = cached.GrafanaRole;
            return StatusCodes.Status204NoContent;
        }

        if (auditSettings.IsDemo && anyAdminUserExists is not null && !await anyAdminUserExists().ConfigureAwait(false))
        {
            httpContext.Response.Headers["X-HNMO-User"] = "setup";
            httpContext.Response.Headers["X-HNMO-Role"] = nameof(AdminRole.Administrator);
            httpContext.Response.Headers["X-HNMO-Grafana-Role"] = "Admin";
            return StatusCodes.Status204NoContent;
        }

        return StatusCodes.Status401Unauthorized;
    }

    private static string ResolveHighestRole(ClaimsPrincipal principal)
    {
        if (principal.IsInRole(nameof(AdminRole.Administrator)))
        {
            return nameof(AdminRole.Administrator);
        }

        if (principal.IsInRole(nameof(AdminRole.Operator)))
        {
            return nameof(AdminRole.Operator);
        }

        return nameof(AdminRole.Viewer);
    }

    private static string MapGrafanaRole(string role) => role switch
    {
        nameof(AdminRole.Administrator) => "Admin",
        nameof(AdminRole.Operator) => "Editor",
        _ => "Viewer",
    };

    private sealed record CachedAuthResult(string User, string Role, string GrafanaRole, DateTimeOffset ExpiresAt);
}
