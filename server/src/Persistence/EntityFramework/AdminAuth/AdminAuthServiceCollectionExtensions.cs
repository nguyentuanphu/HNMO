// <copyright file="AdminAuthServiceCollectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using HNMO.Persistence.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Extensions to register the persistence of the admin panel users.
/// </summary>
public static class AdminAuthServiceCollectionExtensions
{
    /// <summary>
    /// Adds the database backed <see cref="IAdminUserRepository"/> and <see cref="IApiKeyRepository"/>
    /// to the service collection.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same instance, to allow chaining of further calls.</returns>
    public static IServiceCollection AddAdminUserRepository(this IServiceCollection services)
    {
        services.TryAddSingleton<IAdminUserRepository, AdminUserRepository>();
        services.TryAddSingleton<IAdminUserExternalLoginRepository, AdminUserExternalLoginRepository>();
        services.TryAddSingleton<IApiKeyRepository, ApiKeyRepository>();
        services.TryAddSingleton<IAdminRbacService, AdminRbacService>();
        services.AddSingleton<IAdminAuditRepository, AdminAuditRepository>();
        return services;
    }
}
