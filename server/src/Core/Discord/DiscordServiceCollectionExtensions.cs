// <copyright file="DiscordServiceCollectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using HNMO.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

/// <summary>DI registration for <see cref="DiscordIntegration"/> (§2.2).</summary>
public static class DiscordServiceCollectionExtensions
{
    /// <summary>Registers <see cref="DiscordIntegration"/> as <see cref="IManageableServer"/> and <see cref="IGameEventListener"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="season">Optional realm key.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddDiscordIntegration(
        this IServiceCollection services,
        IConfiguration configuration,
        string? season = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(sp => new DiscordIntegration(
            configuration,
            season,
            sp.GetService<ILoggerFactory>()));
        services.AddSingleton<IManageableServer>(sp => sp.GetRequiredService<DiscordIntegration>());
        services.AddSingleton<IGameEventListener>(sp => sp.GetRequiredService<DiscordIntegration>());
        return services;
    }
}
