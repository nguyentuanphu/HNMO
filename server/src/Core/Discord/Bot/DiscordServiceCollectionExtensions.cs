// <copyright file="DiscordServiceCollectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Dependency injection registration helpers for the packaged host (OQ-14: no Dapr).
/// </summary>
public static class DiscordServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="DiscordIntegration"/> and <see cref="DiscordConfigurationService"/> on the host container.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="section">The <c>Discord</c> configuration section.</param>
    /// <param name="getServerTimeZone">Optional host server timezone callback.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddDiscordIntegration(
        this IServiceCollection services,
        IConfigurationSection section,
        Func<TimeZoneInfo>? getServerTimeZone = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(section);

        _ = getServerTimeZone;
        services.AddSingleton(sp =>
        {
            var persistence = sp.GetService<IPersistenceContextProvider>();
            var serverProvider = sp.GetService<IServerProvider>();
            var guildServer = sp.GetService<IGuildServer>();
            var eventPublisher = sp.GetService<IEventPublisher>();
            var loggerFactory = sp.GetService<ILoggerFactory>();

            Func<IPlayerContext>? createPlayerContext = persistence is null
                ? null
                : () => persistence.CreateNewPlayerContext(null!);
            Func<IGuildServerContext>? createGuildContext = persistence is null
                ? null
                : () => persistence.CreateNewGuildContext();
            Func<IReadOnlyList<IGameServer>>? getRawServers = serverProvider is null
                ? null
                : () => serverProvider.Servers.OfType<IGameServer>().OrderBy(static s => s.Id).ToList();
            Func<IReadOnlyList<GameServerSnapshot>>? getSnapshots = serverProvider is null
                ? null
                : () => serverProvider.Servers.OfType<IGameServer>()
                    .OrderBy(static s => s.Id)
                    .Select(static s => new GameServerSnapshot(
                        (byte)s.Id,
                        s.Description,
                        s.ServerState == ServerState.Started,
                        s.CurrentConnections,
                        s.MaximumConnections))
                    .ToList();
            Func<byte, string?>? getServerName = serverProvider is null
                ? null
                : id => serverProvider.Servers.OfType<IGameServer>().FirstOrDefault(s => s.Id == id)?.Description;
            Func<Guid, System.Threading.CancellationToken, ValueTask<string?>>? getGuildName = guildServer is null
                ? null
                : (guildId, _) => guildServer.GetPersistentGuildNameAsync(guildId);

            return new DiscordIntegration(
                section,
                createContext: createPlayerContext,
                getGameServers: getSnapshots,
                getRawGameServers: getRawServers,
                guildServer: guildServer,
                createGuildContext: createGuildContext,
                eventPublisher: eventPublisher,
                getServerName: getServerName,
                getGuildNameAsync: getGuildName,
                loggerFactory: loggerFactory);
        });

        services.AddSingleton<IGameEventListener>(sp => sp.GetRequiredService<DiscordIntegration>());
        services.AddSingleton<DiscordConfigurationService>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var path = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "appsettings.json");
            return new DiscordConfigurationService(path, configuration);
        });

        return services;
    }
}
