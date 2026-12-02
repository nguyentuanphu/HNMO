// <copyright file="AdminPrincipalValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Security.Claims;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Checks if the user of an authenticated admin panel principal still exists, isn't disabled
/// and wasn't changed in a security relevant way since the principal was issued.
/// </summary>
/// <remarks>
/// A cookie stays valid until it expires, so this check is what ends a session early,
/// e.g. after a user got disabled or changed its password.
/// </remarks>
public class AdminPrincipalValidator
{
    private const int MaximumCachedUsers = 1000;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AdminPrincipalValidator> _logger;
    private readonly ConcurrentDictionary<Guid, (AdminUser? User, DateTime ValidUntil)> _cache = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminPrincipalValidator"/> class.
    /// </summary>
    /// <param name="scopeFactory">The service scope factory.</param>
    /// <param name="logger">The logger.</param>
    public AdminPrincipalValidator(IServiceScopeFactory scopeFactory, ILogger<AdminPrincipalValidator> logger)
    {
        this._scopeFactory = scopeFactory;
        this._logger = logger;
    }

    /// <summary>
    /// Gets or sets how long the stored user is reused. Defaults to <see cref="TimeSpan.Zero"/> so role revocations
    /// and disabled users take effect immediately across hot cookie caches, open circuits, and multiple processes.
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.Zero;

    /// <summary>
    /// Determines whether the principal is authenticated, its user is still valid and its roles are
    /// still the ones the user has now.
    /// </summary>
    /// <param name="principal">The principal.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if the principal is still valid; otherwise, <c>false</c>.</returns>
    public async ValueTask<bool> IsValidAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var (status, _) = await this.ValidateAsync(principal, cancellationToken).ConfigureAwait(false);
        return status == AdminPrincipalStatus.Valid;
    }

    /// <summary>
    /// Checks the principal against the current state of its user.
    /// </summary>
    /// <param name="principal">The principal.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The status, and the current user when the roles changed, so that the caller can issue new claims.
    /// </returns>
    public async ValueTask<(AdminPrincipalStatus Status, AdminUser? User)> ValidateAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        var (status, user, _) = await this.ValidateWithStateAsync(principal, cancellationToken).ConfigureAwait(false);
        return (status, user);
    }

    /// <summary>
    /// Checks the principal against the current state of its user and RBAC grants in the database.
    /// </summary>
    /// <param name="principal">The principal.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The status, user, and resolved DB RBAC state.</returns>
    public async ValueTask<(AdminPrincipalStatus Status, AdminUser? User, EffectiveRbacState? RbacState)> ValidateWithStateAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        if (principal.Identity?.IsAuthenticated is not true)
        {
            return (AdminPrincipalStatus.Invalid, null, null);
        }

        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var securityStamp = principal.FindFirstValue(AdminAuthenticationDefaults.SecurityStampClaimType);
        if (!Guid.TryParse(userId, out var id) || securityStamp is null)
        {
            return (AdminPrincipalStatus.Invalid, null, null);
        }

        try
        {
            var (user, rbacState) = await this.GetUserAndRbacAsync(id, cancellationToken).ConfigureAwait(false);
            if (user is not { IsDisabled: false }
                || !string.Equals(user.SecurityStamp, securityStamp, StringComparison.Ordinal))
            {
                return (AdminPrincipalStatus.Invalid, null, null);
            }

            return HasSameClaims(principal, user, rbacState)
                ? (AdminPrincipalStatus.Valid, user, rbacState)
                : (AdminPrincipalStatus.RolesChanged, user, rbacState);
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "The authentication state of an admin panel user couldn't be revalidated.");

            // Fail closed: never keep old cookie claims (which may have revoked roles) when the database cannot be reached.
            return (AdminPrincipalStatus.Invalid, null, null);
        }
    }

    private static bool HasSameClaims(ClaimsPrincipal principal, AdminUser user, EffectiveRbacState? rbacState)
    {
        var expected = AdminLoginService.CreateClaims(user, false, rbacState);
        var currentRoles = expected
            .Where(claim => claim.Type == ClaimTypes.Role)
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var issuedRoles = principal.FindAll(ClaimTypes.Role)
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!currentRoles.SetEquals(issuedRoles))
        {
            return false;
        }

        var currentPerms = expected
            .Where(claim => claim.Type == AdminPermissionRegistry.PermissionClaimType || claim.Type == AdminPermissionRegistry.PermissionClaimType + ":empty")
            .Select(claim => $"{claim.Type}={claim.Value}")
            .ToHashSet(StringComparer.Ordinal);
        var issuedPerms = principal.Claims
            .Where(claim => claim.Type == AdminPermissionRegistry.PermissionClaimType || claim.Type == AdminPermissionRegistry.PermissionClaimType + ":empty")
            .Select(claim => $"{claim.Type}={claim.Value}")
            .ToHashSet(StringComparer.Ordinal);
        return currentPerms.SetEquals(issuedPerms);
    }

    private async ValueTask<(AdminUser? User, EffectiveRbacState? RbacState)> GetUserAndRbacAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await this.GetUserAsync(id, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return (null, null);
        }

        await using var scope = this._scopeFactory.CreateAsyncScope();
        var rbacService = scope.ServiceProvider.GetService<IAdminRbacService>();
        if (rbacService is null || BootstrapAdminUserProvider.IsBootstrapUser(user))
        {
            return (user, null);
        }

        var state = await rbacService.GetUserEffectiveStateAsync(user.Id, user.Roles, cancellationToken).ConfigureAwait(false);
        return (user, state);
    }

    private async ValueTask<AdminUser?> GetUserAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if (this.CacheDuration > TimeSpan.Zero
            && this._cache.TryGetValue(id, out var cached)
            && now < cached.ValidUntil)
        {
            return cached.User;
        }

        await using var scope = this._scopeFactory.CreateAsyncScope();
        var bootstrapUserProvider = scope.ServiceProvider.GetRequiredService<BootstrapAdminUserProvider>();
        AdminUser? user;
        if (bootstrapUserProvider.User is { } bootstrapUser && bootstrapUser.Id == id)
        {
            user = bootstrapUser;
        }
        else
        {
            var repository = scope.ServiceProvider.GetRequiredService<IAdminUserRepository>();
            user = await repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        if (this.CacheDuration > TimeSpan.Zero)
        {
            if (this._cache.Count >= MaximumCachedUsers)
            {
                this._cache.Clear();
            }

            // A copy, because a repository may hand out the tracked entity, which changes later.
            this._cache[id] = (user is null ? null : CreateSnapshot(user), now.Add(this.CacheDuration));
        }

        return user;
    }

    private static AdminUser CreateSnapshot(AdminUser user)
    {
        return new AdminUser
        {
            Id = user.Id,
            LoginName = user.LoginName,
            NormalizedLoginName = user.NormalizedLoginName,
            SecurityStamp = user.SecurityStamp,
            Roles = user.Roles,
            IsDisabled = user.IsDisabled,
        };
    }
}

/// <summary>
/// The result of checking an authenticated principal against its user.
/// </summary>
public enum AdminPrincipalStatus
{
    /// <summary>
    /// The user doesn't exist anymore, is disabled or changed its credentials.
    /// </summary>
    Invalid,

    /// <summary>
    /// The principal is still valid.
    /// </summary>
    Valid,

    /// <summary>
    /// The user is valid, but its roles are not the ones of the principal.
    /// </summary>
    RolesChanged,
}
