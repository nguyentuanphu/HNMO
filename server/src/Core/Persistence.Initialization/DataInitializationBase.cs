// <copyright file="DataInitializationBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using System.Security.Cryptography;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.Logging;

/// <summary>Writes the first data of one version of the game into an empty database.</summary>
/// <param name="contextProvider">The provider of the contexts.</param>
/// <param name="content">The content of the game.</param>
/// <param name="loggerFactory">The logger factory.</param>
public abstract class DataInitializationBase(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory) : IDataInitializationPlugIn
{
    private const int FirstConnectServerPort = 44405;
    private const int FirstGameServerPort = 45901;
    private const int ChatServerPort = 45980;
    private const short MaximumPlayers = 1000;

    /// <inheritdoc />
    public abstract string Key { get; }

    /// <inheritdoc />
    public abstract string Caption { get; }

    /// <summary>Gets or sets how the server finds its own address. The host chooses it when the server starts.</summary>
    public IpResolverType IpResolver { get; set; }

    /// <summary>Gets or sets what belongs to <see cref="IpResolver"/>, such as a fixed address.</summary>
    public string? IpResolverParameter { get; set; }

    /// <summary>Gets the plug-ins of the server, which get settings. Without them, all plug-ins in the loaded assemblies are taken.</summary>
    public PlugInManager? PlugIns { get; init; }

    /// <summary>Gets the clients which can connect.</summary>
    protected abstract IReadOnlyList<GameClientProfile> Clients { get; }

    /// <summary>Gets a value indicating whether fights between players follow the rules of Classic 0.97d.</summary>
    protected virtual bool UseClassicPvp => false;

    /// <summary>Gets a value indicating whether the accounts for tests of guilds and friends are made, too.</summary>
    protected virtual bool HasSocialTestAccounts => false;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The data couldn't be saved.</exception>
    public async Task CreateInitialDataAsync(byte numberOfGameServers, bool createTestAccounts)
    {
        var configurationId = await this.CreateRootsAsync().ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        using var silence = context.SuspendChangeNotifications();
        var configuration = await context.GetByIdAsync<GameConfiguration>(configurationId).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The new configuration of the game wasn't found.");

        var clients = this.CreateClients(context);
        CreateChatServer(context, clients);

        GlobalSettings.Apply(configuration);
        await content.AddToAsync(context, configuration, this.UseClassicPvp).ConfigureAwait(false);
        BaseContent.AddDropGroups(context, configuration);
        BaseContent.AddArenaHerald(context, configuration);
        this.OnContentAdded(configuration);
        content.SetVersions(configuration);
        if (!content.IsFinished)
        {
            this.OnVersionsSet(configuration);
        }

        content.AddItemProfiles(context, configuration);

        CreateGameServers(context, configuration, clients, numberOfGameServers);
        CreateConnectServers(context, clients);
        await SaveAsync(context).ConfigureAwait(false);

        content.ConnectSafezones(configuration);
        if (createTestAccounts)
        {
            await content.AddTestAccountsAsync(context, configuration).ConfigureAwait(false);
            if (this.HasSocialTestAccounts)
            {
                await content.AddSocialTestAccountsAsync(context, configuration).ConfigureAwait(false);
            }
        }

        var updates = new PlugInSettings(context, configuration, loggerFactory, this.PlugIns).Create(this.ChangePlugIn);
        await NewDatabaseUpdates.InstallAsync(context, configuration, [.. updates.Where(x => string.Equals(x.DataInitializationKey, this.Key, StringComparison.OrdinalIgnoreCase))]).ConfigureAwait(false);
        content.SetPlugIns(context, configuration);
        context.CreateNew<ConfigurationUpdateState>().InitializationKey = this.Key;
        await SaveAsync(context).ConfigureAwait(false);
    }

    /// <summary>Is called when the content is there, before it's known in which version something came.</summary>
    /// <param name="configuration">The configuration.</param>
    protected virtual void OnContentAdded(GameConfiguration configuration)
    {
    }

    /// <summary>Is called when it's known in which version something came, unless the content is finished.</summary>
    /// <param name="configuration">The configuration.</param>
    protected virtual void OnVersionsSet(GameConfiguration configuration)
    {
    }

    /// <summary>Changes the settings of a plug-in for this version.</summary>
    /// <param name="settings">The settings, with the usual values.</param>
    protected virtual void ChangePlugIn(PlugInSettings.Entry settings)
    {
    }

    private static T Create<T>(IContext context, short number, short second = 0)
        where T : class
        => (T)context.CreateNewWithId(typeof(T), SeedIds.Create<T>(number, second));

    private static async ValueTask SaveAsync(IContext context)
    {
        if (!await context.SaveChangesAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("The first data couldn't be saved.");
        }
    }

    private static void CreateChatServer(IContext context, IReadOnlyList<GameClientDefinition> clients)
    {
        var server = Create<ChatServerDefinition>(context, 0);
        server.ServerId = 0;
        server.Description = "Chat Server";

        var endpoint = Create<ChatServerEndpoint>(context, 0);
        endpoint.NetworkPort = ChatServerPort;
        endpoint.Client = clients.FirstOrDefault(x => x is { Season: 6, Episode: 3 })
            ?? clients.FirstOrDefault(x => x is { Season: 106, Episode: 3 })
            ?? clients.FirstOrDefault(x => x.Season >= 6)
            ?? clients[0];
        server.Endpoints.Add(endpoint);
    }

    private static void CreateGameServers(IContext context, GameConfiguration configuration, IReadOnlyList<GameClientDefinition> clients, byte count)
    {
        var serverConfiguration = Create<GameServerConfiguration>(context, 0);
        serverConfiguration.MaximumPlayers = MaximumPlayers;
        foreach (var map in configuration.Maps)
        {
            serverConfiguration.Maps.Add(map);
        }

        var port = FirstGameServerPort;
        for (byte i = 0; i < count; i++)
        {
            var server = Create<GameServerDefinition>(context, i);
            server.ServerID = i;
            server.Description = $"Server {i}";
            server.ExperienceRate = 1;
            server.GameConfiguration = configuration;
            server.ServerConfiguration = serverConfiguration;
            for (short number = 0; number < clients.Count; number++)
            {
                var endpoint = Create<GameServerEndpoint>(context, i, number);
                endpoint.Client = clients[number];
                endpoint.NetworkPort = port++;
                server.Endpoints.Add(endpoint);
            }
        }
    }

    private static void CreateConnectServers(IContext context, IReadOnlyList<GameClientDefinition> clients)
    {
        for (byte i = 0; i < clients.Count; i++)
        {
            var client = clients[i];
            var server = Create<ConnectServerDefinition>(context, client.Season, client.Episode);
            server.InitializeDefaults();
            server.ServerId = i;
            server.Client = client;
            server.ClientListenerPort = FirstConnectServerPort + i;
            server.Description = i == 0 ? "Classic Windows client (port 44405)" : $"Web game (port {server.ClientListenerPort})";
        }
    }

    /// <summary>Saves the configuration of the game and of the system alone, so that everything else can refer to them.</summary>
    private async ValueTask<Guid> CreateRootsAsync()
    {
        using var context = contextProvider.CreateNewContext();
        using var silence = context.SuspendChangeNotifications();
        var configuration = Create<GameConfiguration>(context, 1);
        if (!(await context.GetAsync<SystemConfiguration>().ConfigureAwait(false)).Any())
        {
            var system = Create<SystemConfiguration>(context, 0);
            system.AutoStart = true;
            system.AutoUpdateSchema = true;
            system.ReadConsoleInput = false;
            system.IpResolver = this.IpResolver;
            system.IpResolverParameter = this.IpResolverParameter;
        }

        await SaveAsync(context).ConfigureAwait(false);
        return configuration.GetId();
    }

    /// <summary>Creates the clients.</summary>
    /// <returns>The clients from the oldest season to the newest. So each client gets the same ports each time.</returns>
    private List<GameClientDefinition> CreateClients(IContext context)
    {
        var result = new List<GameClientDefinition>();
        foreach (var profile in this.Clients.OrderBy(x => x.Season).ThenBy(x => x.Episode))
        {
            var serial = content.GetClientSerial(profile.SerialHash);
            if (Convert.ToHexStringLower(SHA256.HashData(serial)) != profile.SerialHash)
            {
                throw new InvalidOperationException($"The serial of the client \"{profile.Description}\" is wrong.");
            }

            var client = Create<GameClientDefinition>(context, profile.Number);
            client.Season = profile.Season;
            client.Episode = profile.Episode;
            client.Language = profile.Language;
            client.Version = Encoding.ASCII.GetBytes(profile.Version);
            client.Serial = serial;
            client.Description = profile.Description;
            result.Add(client);
        }

        return result;
    }
}
