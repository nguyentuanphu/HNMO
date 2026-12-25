// <copyright file="TestExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Tests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

/// <summary>Lets a realm start with the content of a test, and keeps its log.</summary>
/// <param name="createContent">Makes the content of a realm.</param>
internal sealed class TestExtensions(Func<string, IGameContent> createContent) : HostExtensions, ILogEventSink
{
    /// <summary>Gets the log.</summary>
    public ConcurrentQueue<LogEvent> Log { get; } = [];

    /// <summary>Gets the entries of the log which tell about a problem.</summary>
    public IEnumerable<string> Problems => this.Log.Where(x => x.Level >= LogEventLevel.Warning).Select(x => $"{x.RenderMessage()} {x.Exception}".Trim());

    /// <summary>Gets or sets a value indicating whether the game servers should run.</summary>
    public bool ShouldStartGameServers { get; set; } = true;

    /// <summary>Gets or sets how far the ports of a new database are moved. It ignores HNMO_PORT_OFFSET, but the usual ports could be used by somebody else.</summary>
    public int DatabasePortOffset { get; set; }

    /// <summary>Gets or sets the most players which the licence allows.</summary>
    public int? PlayerLimit { get; set; }

    /// <summary>Gets or sets the reason not to start.</summary>
    public string? Refusal { get; set; }

    /// <summary>Gets or sets what decides which realms may run.</summary>
    public RealmAdmission? Admission { get; set; }

    /// <summary>Gets how many messages the log had each time when the stores were connected.</summary>
    public IList<string> Connections { get; } = [];

    /// <inheritdoc />
    public override RealmAdmission? GetAdmission() => this.Admission;

    /// <inheritdoc />
    public override void ConnectRowStores(IServiceProvider services) => this.Connections.Add(string.Join('|', this.Log.Select(x => x.RenderMessage(null))));

    /// <inheritdoc />
    public override void AddLogTargets(LoggerConfiguration configuration) => configuration.WriteTo.Sink(this);

    /// <inheritdoc />
    public override IServerHostSettings GetServerSettings(RealmProfile realm)
        => this.Admission is not null ? base.GetServerSettings(realm) : this.Refusal is null ? new Settings(realm.PortOffset, this.ShouldStartGameServers, this.PlayerLimit) : throw new StartupCancelledException(this.Refusal);

    /// <inheritdoc />
    /// <remarks>Other tests have plug-ins of their own, which don't belong into a realm.</remarks>
    public override void AddPlugIns(PlugInManager plugInManager)
    {
    }

    /// <inheritdoc />
    public override IGameContent GetContent(string season, IConfiguration configuration) => createContent(season);

    /// <inheritdoc />
    public override void AddServices(IServiceCollection services)
        => services.AddSingleton<IReadOnlyCollection<IDataInitializationPlugIn>>(x =>
        {
            var provider = x.GetRequiredService<IPersistenceContextProvider>();
            var loggerFactory = x.GetRequiredService<ILoggerFactory>();
            var plugIns = x.GetRequiredService<PlugInManager>();
            var season = x.GetRequiredService<RealmProfile>().Season;
            return
            [
                new SeasonSixForTests(provider, createContent(season), loggerFactory) { Realm = season, PlugIns = plugIns },
                new ClassicForTests(provider, createContent(season), loggerFactory) { PlugIns = plugIns },
            ];
        });

    /// <inheritdoc />
    /// <remarks>Only the first start moves them, because the second one must find the same.</remarks>
    public override async Task OnDatabaseReadyAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        using var context = services.GetRequiredService<IPersistenceContextProvider>().CreateNewContext();
        var connectServers = (await context.GetAsync<ConnectServerDefinition>(cancellationToken).ConfigureAwait(false)).ToList();
        if (this.DatabasePortOffset == 0 || !connectServers.Exists(x => x.ClientListenerPort == 44406 + services.GetRequiredService<RealmProfile>().PortOffset))
        {
            return;
        }

        connectServers.ForEach(x => x.ClientListenerPort += this.DatabasePortOffset);
        foreach (var endpoint in (await context.GetAsync<GameServerDefinition>(cancellationToken).ConfigureAwait(false)).SelectMany(x => x.Endpoints))
        {
            endpoint.NetworkPort += this.DatabasePortOffset;
        }

        foreach (var endpoint in (await context.GetAsync<ChatServerDefinition>(cancellationToken).ConfigureAwait(false)).SelectMany(x => x.Endpoints))
        {
            endpoint.NetworkPort += this.DatabasePortOffset;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Emit(LogEvent logEvent) => this.Log.Enqueue(logEvent);

    private sealed record Settings(int PortOffset, bool ShouldStartGameServers, int? PlayerLimit) : IServerHostSettings;

    private sealed class SeasonSixForTests(IPersistenceContextProvider provider, IGameContent content, ILoggerFactory loggerFactory) : SeasonSixDataInitialization(provider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class ClassicForTests(IPersistenceContextProvider provider, IGameContent content, ILoggerFactory loggerFactory) : ClassicDataInitialization(provider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }
}
