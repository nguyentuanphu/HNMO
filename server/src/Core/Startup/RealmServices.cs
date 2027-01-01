// <copyright file="RealmServices.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using HNMO.ChatServer;
using HNMO.ConnectServer;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Discord;
using HNMO.FriendServer;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Parties;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.LoginServer;
using HNMO.Network;
using HNMO.Network.Analyzer.Archive;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>Connects the servers of a realm with each other.</summary>
public static class RealmServices
{
    /// <summary>Adds everything a realm needs, except its database.</summary>
    /// <param name="services">The services. The provider of the database has to be in them, too.</param>
    /// <param name="realm">The realm.</param>
    /// <param name="args">The arguments of the program.</param>
    /// <param name="options">What the arguments say.</param>
    /// <param name="configuration">The settings of the program.</param>
    /// <param name="extensions">What HNMO adds.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddRealm(this IServiceCollection services, RealmProfile realm, string[] args, StartupOptions options, IConfiguration configuration, HostExtensions extensions)
    {
        services.AddSingleton(realm).AddSingleton(options).AddSingleton(extensions.GetServerSettings(realm));
        services.TryAddSingleton<HostRestartTracker>();
        services.TryAddSingleton<BotStoreService>();
        services.TryAddSingleton<PartyVoiceRelayService>();
        services.AddSingleton(x => IpAddressResolverFactory.CreateIpResolver(args, ReadResolver(configuration), x.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton<IIpAddressResolver>(x => x.GetRequiredService<ConfigurableIpResolver>());
        services.AddNetworkObservation(configuration);
        AddPersistence(services, realm, args, options, configuration, extensions);
        AddSmallServers(services, configuration);
        AddGameServers(services, realm, options, configuration);
        services.AddDiscordIntegration(configuration, realm.Season);
        extensions.AddServicesBeforeContainers(services, configuration, realm, options);

        // They start in this order and end in the opposite one, so that the game servers can still tell the others that players leave.
        AddContainer<ConnectServerContainer>(services);
        AddContainer<ChatServerContainer>(services);
        AddContainer<GameServerContainer>(services);
        services.AddSingleton<IConnectServerInstanceManager>(x => x.GetRequiredService<ConnectServerContainer>());
        services.AddSingleton<IGameServerInstanceManager>(x => x.GetRequiredService<GameServerContainer>());
        extensions.AddServicesAfterContainers(services, configuration, realm, options);
        return services;
    }

    /// <summary>Determines whether a candidate PostgreSQL connection string represents a separate shared database eligible for coordinated two-phase coin commits.</summary>
    /// <param name="realm">The realm profile.</param>
    /// <param name="configuration">The host configuration.</param>
    /// <param name="candidateConnectionString">The candidate shared database connection string.</param>
    /// <param name="realmConnectionString">The realm's own database connection string, if initialized.</param>
    /// <returns><c>true</c> if a coordinated PostgreSQL shared store should be used; otherwise <c>false</c>.</returns>
    public static bool ShouldUseCoordinatedSharedStore(
        RealmProfile realm,
        IConfiguration configuration,
        string? candidateConnectionString,
        string? realmConnectionString)
    {
        ArgumentNullException.ThrowIfNull(realm);
        ArgumentNullException.ThrowIfNull(configuration);

        if (configuration.GetValue<bool>("SharedAccountStore:SameDatabase"))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(candidateConnectionString))
        {
            return false;
        }

        if (realm.Kind == RealmKind.SeasonSix
            && string.IsNullOrWhiteSpace(realmConnectionString)
            && string.IsNullOrWhiteSpace(configuration["SharedAccountStore:ConnectionString"]))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(realmConnectionString)
            && PostgresSharedAccountStore.TargetsSameDatabase(candidateConnectionString, realmConnectionString))
        {
            return false;
        }

        return true;
    }

    private static void AddPersistence(IServiceCollection services, RealmProfile realm, string[] args, StartupOptions options, IConfiguration configuration, HostExtensions extensions)
    {
        services.AddSingleton<IPersistenceContextProvider>(x => x.GetRequiredService<IMigratableDatabaseContextProvider>());
        services.AddSingleton<ConfigurationChangeSwitch>();
        services.AddSingleton<ConfigurationChangeHandler>();
        services.AddSingleton<IDataSource<GameConfiguration>, GameConfigurationDataSource>();
        services.AddSingleton(x => PlugInLoader.CreateManager(x, x.GetRequiredService<IDataSource<GameConfiguration>>(), x.GetRequiredService<ILoggerFactory>(), extensions));
        services.AddSingleton<PlugInLoader>();
        services.AddSingleton<StoredConfigurationCheck>();
        services.AddSingleton<DataUpdateService>();

        // The versions are plug-ins, too. There they have the content of this realm; here each has its own, because an argument can choose another version.
        services.AddSingleton(_ => extensions.GetContent(realm.Season, configuration));
        services.AddSingleton<IReadOnlyCollection<IDataInitializationPlugIn>>(x =>
        {
            var provider = x.GetRequiredService<IPersistenceContextProvider>();
            var loggerFactory = x.GetRequiredService<ILoggerFactory>();
            var plugIns = x.GetRequiredService<PlugInManager>();
            var (type, parameter, _) = IpAddressResolverFactory.DetermineBestFittingResolver(args, ReadResolver(configuration));
            var season = realm.Kind == RealmKind.Classic ? new RealmProfile(null).Season : realm.Season;
            return
            [
                new SeasonSixDataInitialization(provider, extensions.GetContent(season, configuration), loggerFactory) { Realm = season, PlugIns = plugIns, IpResolver = type, IpResolverParameter = parameter },
                new ClassicDataInitialization(provider, extensions.GetContent("classic", configuration), loggerFactory) { PlugIns = plugIns, IpResolver = type, IpResolverParameter = parameter },
            ];
        });
        services.AddSingleton<DatabasePreparation>();
        services.TryAddSingleton<ISharedAccountStore>(_ => ResolveSharedAccountStore(configuration, options, realm)!);
    }

    private static ISharedAccountStore? ResolveSharedAccountStore(IConfiguration configuration, StartupOptions options, RealmProfile realm)
    {
        if (configuration.GetValue<bool>("SharedAccountStore:SameDatabase"))
        {
            return null;
        }

        var realmConnectionString = TryGetRealmConnectionString();
        var configured = configuration["SharedAccountStore:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return ShouldUseCoordinatedSharedStore(realm, configuration, configured, realmConnectionString)
                ? new PostgresSharedAccountStore(configured)
                : null;
        }

        if (options.IsDemo)
        {
            return new InMemorySharedAccountStore { IsAuthoritativeForLogin = false };
        }

        if (realm.Kind == RealmKind.SeasonSix)
        {
            return null;
        }

        if (TryGetSharedConnectionString() is { Length: > 0 } sharedConnectionString)
        {
            return ShouldUseCoordinatedSharedStore(realm, configuration, sharedConnectionString, realmConnectionString)
                ? new PostgresSharedAccountStore(sharedConnectionString)
                : null;
        }

        return new InMemorySharedAccountStore { IsAuthoritativeForLogin = false };
    }

    private static string? TryGetRealmConnectionString()
    {
        try
        {
            return ConnectionConfigurator.ResolveConnectionString(typeof(EntityDataContext));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string? TryGetSharedConnectionString()
    {
        try
        {
            return ConnectionConfigurator.SharedDatabaseConnectionString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static void AddSmallServers(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<ILoginServer>(x =>
        {
            var host = x.GetRequiredService<IServerHostSettings>();
            var allowAcrossSeasons = configuration.GetValue("SharedAccountStore:AllowSameAccountAcrossSeasons", true) && host.AllowSameAccountAcrossSeasons;
            return new LoginServer { AllowSameAccountAcrossSeasons = allowAcrossSeasons };
        });
        services.AddSingleton<IFriendNotifier, FriendNotifierToGameServer>();
        services.AddSingleton<IFriendServer, FriendServer>();
        services.AddSingleton<IGuildChangePublisher, GuildChangeToGameServerPublisher>();
        services.AddSingleton<IGuildServer, GuildServer>();
        services.AddSingleton(x => new ChatServer(x.GetRequiredService<IIpAddressResolver>(), x.GetRequiredService<ILoggerFactory>(), x.GetRequiredService<PlugInManager>()));
        services.AddSingleton<IChatServer>(x => x.GetRequiredService<ChatServer>());
        services.AddSingleton<Action<ChatServerSettings>>(x => x.GetRequiredService<ChatServer>().Initialize);
        services.AddSingleton<Func<IConnectServerSettings, IConnectServer>>(x => settings =>
        {
            var host = x.GetRequiredService<IServerHostSettings>();
            var version = new ClientVersion(settings.Client.Season, settings.Client.Episode, ClientLanguage.Invariant);
            var result = new ConnectServer(settings, version, x.GetRequiredService<ILoggerFactory>(), host.PreAuthGate);
            if (host.PlayerLimit is > 0)
            {
                result.EffectiveMaximumConnectionsProvider = () => host.PlayerLimit is > 0 and var limit ? limit : int.MaxValue;
            }

            return result;
        });
    }

    private static void AddGameServers(IServiceCollection services, RealmProfile realm, StartupOptions options, IConfiguration configuration)
    {
        services.AddSingleton<ServerList>();
        services.AddSingleton<IServerProvider>(x => x.GetRequiredService<ServerList>());
        services.AddSingleton<ConcurrentDictionary<int, IGameServer>>();
        services.AddSingleton<IDictionary<int, IGameServer>>(x => x.GetRequiredService<ConcurrentDictionary<int, IGameServer>>());
        services.AddSingleton<GameServerRegistrations>();
        services.AddSingleton<IEventPublisher, InMemoryEventPublisher>();
        services.AddSingleton<IMapHostLocator, InProcessMapHostLocator>();

        // The save folder is beside the one of the program, and all realms share it.
        services.AddSingleton<IPlayerRestrictions>(_ => new PlayerRestrictions(new TestAccountList(Path.Combine(AppContext.BaseDirectory, configuration["SaveFolder"] ?? Path.Combine("..", "save"), TestAccountList.FileName))));
        services.TryAddSingleton<IHnmoStateStore>(_ => new HnmoStateStore(realm.Season));
        services.TryAddSingleton<IPendingItemOriginOutbox>(_ =>
        {
            var outbox = new FilePendingItemOriginOutbox(HnmoSaveFolder.ResolveStatePath("pending-item-origins.json", realm.Season));
            if (!options.IsDemo && ItemTraceRegistry.Outbox is null)
            {
                ItemTraceRegistry.ConfigureOutbox(outbox);
            }

            return outbox;
        });
        services.TryAddSingleton<HnmoFeatureStateCache>();
        services.TryAddSingleton(x => new HNMO.GameLogic.MiniGames.MiniGameRefundStore(x.GetRequiredService<IHnmoStateStore>(), HnmoSaveFolder.DefaultStateFileName));
        services.TryAddSingleton(x => options.IsDemo
            ? new GmPermissionStore()
            : GmPermissionStore.CreatePersistent(HnmoSaveFolder.DefaultStateFileName, x.GetRequiredService<IHnmoStateStore>()));
        services.TryAddSingleton(x => new ArenaBattleService(x.GetRequiredService<IHnmoStateStore>()));
        services.TryAddSingleton<ILoginRules>(x =>
        {
            var host = x.GetRequiredService<IServerHostSettings>();
            var allowAcrossSeasons = configuration.GetValue("SharedAccountStore:AllowSameAccountAcrossSeasons", true) && host.AllowSameAccountAcrossSeasons;
            var rules = options.IsDemo
                ? new LoginRules()
                : LoginRules.CreatePersistent(HnmoSaveFolder.DefaultStateFileName, stateStore: x.GetRequiredService<IHnmoStateStore>());
            rules.AllowSameAccountAcrossSeasons = allowAcrossSeasons;
            return rules;
        });
        services.TryAddSingleton<IAccountBlocks>(x =>
        {
            var hostTimeZone = configuration["Moderation:TimeZone"];
            if (options.IsDemo)
            {
                return new AccountBlocks { HostTimeZoneId = string.IsNullOrWhiteSpace(hostTimeZone) ? AccountBlocks.DefaultHostTimeZoneId : hostTimeZone };
            }

            var saveRoot = HnmoSaveFolder.GetSaveRoot();
            var sharedFile = Path.Combine(saveRoot, AccountBlocks.DefaultSharedAccountBansFileName);
            var keyFile = Path.Combine(saveRoot, AccountBlocks.DefaultHmacKeyFileName);
            var blocks = AccountBlocks.CreatePersistent(
                HnmoSaveFolder.DefaultStateFileName,
                stateStore: x.GetRequiredService<IHnmoStateStore>(),
                sharedAccountBanStore: new HnmoStateStore(season: null),
                sharedAccountBanFileName: sharedFile,
                hmacKeyPath: keyFile,
                logger: x.GetService<ILoggerFactory>()?.CreateLogger<AccountBlocks>());
            if (!string.IsNullOrWhiteSpace(hostTimeZone))
            {
                blocks.HostTimeZoneId = hostTimeZone;
            }

            return blocks;
        });
        services.TryAddSingleton<GiftItemRegistry>(x =>
        {
            var registry = options.IsDemo
                ? new GiftItemRegistry()
                : GiftItemRegistry.CreatePersistent(HnmoSaveFolder.DefaultStateFileName, stateStore: x.GetRequiredService<IHnmoStateStore>());
            if (!options.IsDemo)
            {
                GiftItemRegistry.ConfigureDefault(registry);
            }

            return registry;
        });

        // The configuration belongs to the servers, which need this object themselves. So it's only looked up when something changes.
        services.AddSingleton(x => new ConfigurationChangeMediator(() => x.GetRequiredService<GameServerContainer>().GameConfiguration, x.GetRequiredService<ILogger<ConfigurationChangeMediator>>()));
        services.AddSingleton<IConfigurationChangeMediator>(x => x.GetRequiredService<ConfigurationChangeMediator>());
        services.AddSingleton<IConfigurationChangeMediatorListener>(x => x.GetRequiredService<ConfigurationChangeMediator>());
        services.AddSingleton<IGameServerFactory>(x => ActivatorUtilities.CreateInstance<GameServerFactory>(x, realm.Kind));
        services.AddSingleton<Func<CancellationToken, Task>>(x => x.GetRequiredService<PlugInLoader>().LoadAsync);
    }

    private static void AddContainer<T>(IServiceCollection services)
        where T : ServerContainerBase
    {
        services.AddSingleton<T>();
        services.AddSingleton<IHostedService>(x => x.GetRequiredService<T>());
    }

    private static (IpResolverType Type, string? Parameter)? ReadResolver(IConfiguration configuration)
    {
        var section = configuration.GetSection("IpResolver");
        return section["Type"] is { Length: > 0 } text
            ? (Enum.TryParse<IpResolverType>(text, true, out var type) && Enum.IsDefined(type) ? type : throw new StartupCancelledException($"There is no IpResolver of the type \"{text}\"."), section["CustomIp"])
            : null;
    }
}
