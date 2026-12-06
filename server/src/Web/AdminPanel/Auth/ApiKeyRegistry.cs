// <copyright file="ApiKeyRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>
/// Resolves a presented API key to the client which uses it.
/// </summary>
/// <remarks>
/// The keys are managed in the admin panel and stored as hashes. There is no way to configure a
/// key outside of the panel: the public API is only needed by a few installations, so setting the
/// keys up in the panel once the server runs is good enough, and it keeps a credential out of the
/// configuration and the environment.
/// </remarks>
public class ApiKeyRegistry
{
    private readonly IApiKeyRepository _repository;
    private readonly IAdminRbacService? _rbacService;

    /// <summary>
    /// Initializes a new instance of the <see cref="ApiKeyRegistry"/> class.
    /// </summary>
    /// <param name="repository">The repository of the keys which are managed in the admin panel.</param>
    /// <param name="rbacService">Optional RBAC service resolving DB-backed key permissions.</param>
    public ApiKeyRegistry(IApiKeyRepository repository, IAdminRbacService? rbacService = null)
    {
        this._repository = repository;
        this._rbacService = rbacService;
    }

    /// <summary>
    /// Finds the client which presented the specified key.
    /// </summary>
    /// <param name="presentedKey">The key of the request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The client; <c>null</c>, if no stored key matches.</returns>
    /// <remarks>
    /// The stored keys are looked up by the hash of the presented key, which is an indexed lookup
    /// and doesn't compare the key itself - so its duration doesn't tell an attacker how much of a
    /// guessed key was right.
    /// </remarks>
    public async ValueTask<ApiKeyClient?> FindAsync(string presentedKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(presentedKey))
        {
            return null;
        }

        var storedKey = await this._repository
            .GetEnabledByHashAsync(ApiKeyGenerator.Hash(presentedKey), cancellationToken)
            .ConfigureAwait(false);
        if (storedKey is null)
        {
            return null;
        }

        if (this._rbacService is not null)
        {
            var state = await this._rbacService.GetKeyEffectiveStateAsync(storedKey.Id, storedKey.Roles, cancellationToken).ConfigureAwait(false);
            return new ApiKeyClient(storedKey.Id, storedKey.Name, state.Roles)
            {
                AllowedToolGroups = storedKey.AllowedToolGroups,
                Permissions = state.Permissions,
            };
        }

        return new ApiKeyClient(storedKey.Id, storedKey.Name, GetEffectiveRoles(storedKey.Roles))
        {
            AllowedToolGroups = storedKey.AllowedToolGroups,
        };
    }

    private static IReadOnlyList<string> GetEffectiveRoles(string? assignedRoles)
    {
        var roles = (assignedRoles ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return roles
            .SelectMany(AdminRoles.GetEffectiveRoles)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
