// <copyright file="HostResilienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.ChatServer;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Tests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Verifies host builder hooks, service lifecycle order, container resilience, and startup shared-coin recovery.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class HostResilienceTests
{
    private string _folder = null!;

    [SetUp]
    public void SetUp() => this._folder = Directory.CreateTempSubdirectory("hnmo-resilience").FullName;

    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = null;
        if (Directory.Exists(this._folder))
        {
            Directory.Delete(this._folder, true);
        }
    }

    /// <summary>Custom builder, non-generic reflection build, loaded configuration merging, and <see cref="HostExtensions.ConfigureHost"/> share one host and keep panel running when game servers fail.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CustomBuilderPanelStaysReachableWhenGameServerFailsAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(this._folder, "appsettings.json"), """{ "PanelTest": { "Title": "HNMO Panel" } }""").ConfigureAwait(false);

        var lifecycle = new List<string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var extensions = new PanelHostExtensions(lifecycle, wrapNonGenericBuilder: true)
        {
            OnDbReady = (services, ct) =>
            {
                // Corrupt stored item prices so GameServer.IsConfigurationUsable() fails on start after DB/config load.
                var configSource = services.GetRequiredService<IDataSource<GameConfiguration>>();
                return BreakPricesAsync(configSource, ct);
            },
        };

        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
            Started = services =>
            {
                var panel = services.GetRequiredService<PanelState>();
                Assert.That(panel.Started, Is.True);
                Assert.That(panel.ConfiguredBeforeStart, Is.True);
                Assert.That(panel.Title, Is.EqualTo("HNMO Panel"));
                Assert.That(panel.ServerProvider, Is.SameAs(services.GetRequiredService<IServerProvider>()));
                Assert.That(panel.ServerProvider!.Servers.OfType<IGameServer>().Select(s => s.ServerState), Is.All.EqualTo(ServerState.Stopped));
                started.TrySetResult();
            },
        };

        var run = host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token);
        await started.Task.WaitAsync(cts.Token).ConfigureAwait(false);

        Assert.That(extensions.Panel!.Started, Is.True);
        Assert.That(extensions.Panel.Stopped, Is.False);

        await cts.CancelAsync().ConfigureAwait(false);
        Assert.That(await run.ConfigureAwait(false), Is.Zero);
        Assert.That(extensions.Panel.Stopped, Is.True);
        Assert.That(lifecycle, Does.Contain("configure-host"));
    }

    /// <summary>Services before and after containers receive configuration/realm/options and start/stop in exact order.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BeforeAndAfterContainerServicesReceiveContextAndRespectOrderAsync()
    {
        var order = new List<string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var extensions = new LifecycleOrderExtensions(order)
        {
            ShouldStartServers = false,
        };

        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            GetVariable = x => x == "HNMO_SEASON" ? "s9" : null,
            Started = _ => cts.Cancel(),
        };

        Assert.That(await host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token).ConfigureAwait(false), Is.Zero);

        Assert.Multiple(() =>
        {
            Assert.That((extensions.BeforeRealm?.Season, extensions.BeforeOptions?.IsDemo, extensions.BeforeHasConfig), Is.EqualTo(("s9", true, true)));
            Assert.That((extensions.AfterRealm?.Season, extensions.AfterOptions?.IsDemo, extensions.AfterHasConfig), Is.EqualTo(("s9", true, true)));

            var startBefore = order.IndexOf("start:before");
            var startLegacy = order.IndexOf("start:after");
            var stopAfter = order.IndexOf("stop:after");
            var stopBefore = order.IndexOf("stop:before");
            Assert.That(startBefore, Is.GreaterThanOrEqualTo(0), $"Order: [{string.Join(", ", order)}]");
            Assert.That(startBefore, Is.LessThan(startLegacy), $"Order: [{string.Join(", ", order)}]");
            Assert.That(stopAfter, Is.GreaterThanOrEqualTo(0), $"Order: [{string.Join(", ", order)}]");
            Assert.That(stopAfter, Is.LessThan(stopBefore), $"Order: [{string.Join(", ", order)}]");
        });
    }

    /// <summary>Direct before/after container ordering puts before-services first on start and last on stop relative to all three containers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostedServiceOrderSpansContainersOnStartAndStopAsync()
    {
        var order = new List<string>();
        var configuration = new ConfigurationManager();
        var extensions = new DirectLifecycleExtensions(order);
        var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, Configuration = configuration });
        builder.Services.AddSingleton<IMigratableDatabaseContextProvider>(new InMemoryPersistenceContextProvider());
        builder.Services.AddRealm(new RealmProfile("s6"), [], new StartupOptions([], _ => null), configuration, extensions);
        builder.Services.AddSingleton<Func<IConnectServerSettings, IConnectServer>>(_ => _ =>
        {
            var cs = FakeServer<IConnectServer>.Make(1, []);
            cs.Start = () =>
            {
                order.Add("container:connect:start");
                cs.State = () => ServerState.Started;
                return Task.CompletedTask;
            };
            cs.Shutdown = () =>
            {
                order.Add("container:connect:stop");
                cs.State = () => ServerState.Stopped;
                return Task.CompletedTask;
            };
            return cs.Server;
        });
        builder.Services.AddSingleton<IChatServer>(new RecordingChatServer(order));
        builder.Services.AddSingleton<IGameServerFactory>(new FakeFactory(order));

        using var app = builder.Build();
        var db = app.Services.GetRequiredService<IPersistenceContextProvider>();
        using (var ctx = db.CreateNewConfigurationContext())
        {
            var gameConfig = ctx.CreateNew<GameConfiguration>();
            var client = ctx.CreateNew<GameClientDefinition>();
            var cs = ctx.CreateNew<ConnectServerDefinition>();
            cs.Description = "CS0";
            cs.Client = client;
            var chat = ctx.CreateNew<ChatServerDefinition>();
            chat.Description = "Chat";
            var gs = ctx.CreateNew<GameServerDefinition>();
            gs.Description = "GS0";
            gs.GameConfiguration = gameConfig;
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        await app.StartAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await app.StopAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        Assert.That(
            order,
            Is.EqualTo(new[]
            {
                "start:before",
                "container:connect:start",
                "container:game:create",
                "start:after",
                "stop:after",
                "container:game:stop",
                "container:chat:stop",
                "container:connect:stop",
                "stop:before",
            }));
    }

    /// <summary>Container failures on connect, chat, and game servers log errors with server names, keep running servers alive, keep host up, and propagate cancellation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContainerFailuresStayIsolatedWhileCancellationPropagatesAsync()
    {
        var list = new ServerList();
        var provider = new FaultyConfigProvider();
        var loggerFactory = new CapturingStartupLoggerFactory();
        var hostSettings = new FakeHostSettings { ShouldStartGameServers = true };

        // 1. ConnectServerContainer: server 1 fails to start (port/plugin error) and becomes Stopped; server 2 keeps Started.
        var cs1 = FakeServer<IConnectServer>.Make(1, []);
        cs1.Start = () => throw new InvalidOperationException("Port 44406 taken");
        var cs2 = FakeServer<IConnectServer>.Make(2, []);
        var csDef1 = new ConnectServerDefinition { Id = Guid.NewGuid(), ServerId = 1, Description = "CS-Bad", Client = new GameClientDefinition() };
        var csDef2 = new ConnectServerDefinition { Id = Guid.NewGuid(), ServerId = 2, Description = "CS-Good", Client = new GameClientDefinition() };
        provider.ConnectDefs = [csDef1, csDef2];

        using var csContainer = new ConnectServerContainer(
            list,
            provider,
            new GameServerRegistrations(NullLoggerFactory.Instance),
            hostSettings,
            s => s.Description == "CS-Bad" ? cs1.Server : cs2.Server,
            loggerFactory.CreateLogger<ConnectServerContainer>());
        await csContainer.StartAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(cs1.Server.ServerState, Is.EqualTo(ServerState.Stopped));
            Assert.That(cs2.Server.ServerState, Is.EqualTo(ServerState.Started));
            Assert.That(loggerFactory.Errors.Any(e => e.Contains("CS-Bad", StringComparison.Ordinal)), Is.True);
        });

        // 2. ChatServerContainer: StartServersAsync throwing logs server name without crashing host, and StartInnerAsync config failure logs without crashing host.
        var chatFake = FakeServer<IChatServer>.Make(3, []);
        chatFake.Start = () => throw new InvalidOperationException("Chat plugin threw");
        using var chatContainer = new ChatServerContainer(
            list,
            chatFake.Server,
            _ => { },
            provider,
            hostSettings,
            loggerFactory.CreateLogger<ChatServerContainer>());
        using var chatCfgCtx = provider.CreateNewConfigurationContext();
        var chatDef = chatCfgCtx.CreateNew<ChatServerDefinition>();
        chatDef.Description = "Chat-Bad";
        provider.ChatDefs = [chatDef];
        await chatContainer.StartAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.DoesNotThrowAsync(() => chatContainer.StartServersAsync(CancellationToken.None));
        Assert.That(loggerFactory.Errors.Any(e => e.Contains("Server 3", StringComparison.Ordinal)), Is.True);

        using var chatBadInit = new ChatServerContainer(
            list,
            FakeServer<IChatServer>.Make(4, []).Server,
            _ => throw new InvalidOperationException("Invalid chat config"),
            provider,
            hostSettings,
            loggerFactory.CreateLogger<ChatServerContainer>());
        await chatBadInit.StartAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(loggerFactory.Errors.Any(e => e.Contains("Chat-Bad", StringComparison.Ordinal)), Is.True);
        Assert.That(list.Servers.Any(s => s.Id == 4 && s.ServerState == ServerState.Stopped), Is.True);

        // ChatServerContainer config conversion failure logs definition description and keeps host running.
        using var chatConfigFail = new ChatServerContainer(
            list,
            FakeServer<IChatServer>.Make(5, []).Server,
            _ => { },
            provider,
            hostSettings,
            loggerFactory.CreateLogger<ChatServerContainer>());
        provider.ChatDefs = [new ChatServerDefinition { Description = "Chat-ConfigBad" }];
        await chatConfigFail.StartAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(loggerFactory.Errors.Any(e => e.Contains("Chat-ConfigBad", StringComparison.Ordinal)), Is.True);

        // 3. GameServerContainer: StartInnerAsync load failure is swallowed; CancellationToken propagates cleanly.
        provider.ThrowOnGameGet = true;
        using var gsLoadFail = new GameServerContainer(
            list,
            new ConcurrentDictionary<int, IGameServer>(),
            provider,
            new ThrowingFactory(),
            hostSettings,
            loggerFactory.CreateLogger<GameServerContainer>());
        Assert.DoesNotThrowAsync(() => gsLoadFail.StartAsync(CancellationToken.None));

        using var canceledCts = new CancellationTokenSource();
        await canceledCts.CancelAsync().ConfigureAwait(false);
        Assert.ThrowsAsync<OperationCanceledException>(() => gsLoadFail.StartAsync(canceledCts.Token));
        Assert.ThrowsAsync<OperationCanceledException>(() => csContainer.StartAsync(canceledCts.Token));
        Assert.ThrowsAsync<OperationCanceledException>(() => chatContainer.StartAsync(canceledCts.Token));
    }

    /// <summary>Errors before host startup (stored configuration refusal) end with exit code 1 before panel starts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoredCheckFailureStopsBeforePanelStartsAsync()
    {
        var lifecycle = new List<string>();
        var extensions = new PanelHostExtensions(lifecycle, wrapNonGenericBuilder: false)
        {
            OnDbReady = (_, _) => throw new StartupCancelledException("Stored check aborted before panel."),
        };

        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
        };

        Assert.That(await host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"]).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(extensions.Panel, Is.Null);
        Assert.That(lifecycle, Is.Empty);
    }

    /// <summary>Background mode (<see cref="IServerHostSettings.ShouldStartGameServers"/> false) keeps game and chat servers stopped while panel runs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BackgroundModeStartsHostAndPanelWithoutStartingGameServersAsync()
    {
        var lifecycle = new List<string>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var extensions = new PanelHostExtensions(lifecycle, wrapNonGenericBuilder: false)
        {
            ServerSettingsOverride = new RealmServerSettings(0, ShouldStartGameServers: false),
        };

        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
            Started = services =>
            {
                var servers = services.GetRequiredService<IServerProvider>().Servers;
                Assert.That(servers.OfType<IGameServer>().Select(x => x.ServerState), Is.All.EqualTo(ServerState.Stopped));
                Assert.That(extensions.Panel!.Started, Is.True);
                _ = cts.CancelAsync();
            },
        };

        Assert.That(await host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token).ConfigureAwait(false), Is.Zero);
    }

    /// <summary><see cref="RealmHost"/> runs shared-coin recovery once before servers start and survives recovery failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RealmHostRecoversSharedCoinsAtStartupAndToleratesFailureAsync()
    {
        var lifecycle = new List<string>();
        var events = new List<string>();
        var opId = GuidV7.NewGuid();
        var gid = SharedCoinGid.Create(opId, "s9");
        var store = new StartupFakeStore(events, gid);
        SharedAccountStore.Current = store;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var extensions = new PanelHostExtensions(lifecycle, wrapNonGenericBuilder: false)
        {
            OnDbReady = (services, ct) => SeedReceiptAsync(services, opId, ct),
        };

        var host = new RealmHost(extensions)
        {
            SettingsFolder = this._folder,
            GetVariable = x => x == "HNMO_SEASON" ? "s9" : null,
            Started = _ =>
            {
                events.Add("started");
                cts.Cancel();
            },
        };

        Assert.That(await host.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts.Token).ConfigureAwait(false), Is.Zero);
        Assert.That(events, Is.EqualTo(new[] { $"commit:{gid}", "started" }));

        // Verify DI-registered ISharedAccountStore is wired to SharedAccountStore.Current automatically.
        SharedAccountStore.Current = null;
        var diStore = new StartupFakeStore([], gid);
        using var ctsDi = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var diExtensions = new PanelHostExtensions([], wrapNonGenericBuilder: false)
        {
            ExtraServices = services => services.AddSingleton<ISharedAccountStore>(diStore),
        };
        var hostDi = new RealmHost(diExtensions)
        {
            SettingsFolder = this._folder,
            GetVariable = x => x == "HNMO_SEASON" ? "s9" : null,
            Started = _ => ctsDi.Cancel(),
        };
        Assert.That(await hostDi.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], ctsDi.Token).ConfigureAwait(false), Is.Zero);
        Assert.That(SharedAccountStore.Current, Is.SameAs(diStore));
        SharedAccountStore.Current = store;

        // Failure of startup recovery must be logged and not prevent startup.
        store.ThrowOnRecoveryLock = true;
        events.Clear();
        using var cts2 = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var host2 = new RealmHost(new PanelHostExtensions([], wrapNonGenericBuilder: false))
        {
            SettingsFolder = this._folder,
            GetVariable = x => x == "HNMO_SEASON" ? "s9" : null,
            Started = _ =>
            {
                events.Add("started-despite-recovery-error");
                cts2.Cancel();
            },
        };

        Assert.That(await host2.RunAsync(["-demo", "-autostart", "-resolveIP:loopback"], cts2.Token).ConfigureAwait(false), Is.Zero);
        Assert.That(events, Is.EqualTo(new[] { "started-despite-recovery-error" }));
    }

    private static async Task BreakPricesAsync(IDataSource<GameConfiguration> configSource, CancellationToken ct)
    {
        var config = await configSource.GetOwnerAsync(cancellationToken: ct).ConfigureAwait(false);
        config.ItemPriceDefinitions.Clear();
    }

    private static async Task RemoveGameConfigurationAsync(IServiceProvider services, CancellationToken ct)
    {
        using var ctx = services.GetRequiredService<IPersistenceContextProvider>().CreateNewConfigurationContext();
        foreach (var cfg in (await ctx.GetAsync<GameConfiguration>(ct).ConfigureAwait(false)).ToList())
        {
            await ctx.DeleteAsync(cfg).ConfigureAwait(false);
        }

        await ctx.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private static async Task SeedReceiptAsync(IServiceProvider services, Guid opId, CancellationToken ct)
    {
        var provider = services.GetRequiredService<IPersistenceContextProvider>();
        var configSource = services.GetRequiredService<IDataSource<GameConfiguration>>();
        var config = await configSource.GetOwnerAsync(cancellationToken: ct).ConfigureAwait(false);
        using var ctx = provider.CreateNewPlayerContext(config);
        var account = ctx.CreateNew<Account>();
        account.LoginName = "recoveruser";
        await ctx.SaveChangesWithAssetOperationAsync(
            new AssetOperationRequest
            {
                OperationId = opId,
                AccountId = account.GetId(),
                Kind = "SharedCoins",
                PayloadHash = "HASH",
                Source = "s9",
            },
            ct).ConfigureAwait(false);
    }

    private sealed class PanelState
    {
        public bool ConfiguredBeforeStart { get; set; }

        public bool Started { get; set; }

        public bool Stopped { get; set; }

        public string? Title { get; set; }

        public IServerProvider? ServerProvider { get; set; }
    }

    private sealed class PanelHostedService(PanelState state, IConfiguration configuration, IServerProvider serverProvider) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            state.Title = configuration["PanelTest:Title"];
            state.ServerProvider = serverProvider;
            state.Started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            state.Stopped = true;
            return Task.CompletedTask;
        }
    }

    private sealed class CustomNonGenericBuilder : IHostApplicationBuilder
    {
        private readonly HostApplicationBuilder _inner = new(new HostApplicationBuilderSettings { DisableDefaults = true });

        public IDictionary<object, object> Properties => ((IHostApplicationBuilder)this._inner).Properties;

        public IConfigurationManager Configuration => this._inner.Configuration;

        public IHostEnvironment Environment => this._inner.Environment;

        public ILoggingBuilder Logging => this._inner.Logging;

        public IMetricsBuilder Metrics => this._inner.Metrics;

        public IServiceCollection Services => this._inner.Services;

        public void ConfigureContainer<TContainerBuilder>(IServiceProviderFactory<TContainerBuilder> factory, Action<TContainerBuilder>? configure = null)
            where TContainerBuilder : notnull
            => this._inner.ConfigureContainer(factory, configure);

        public IHost Build() => this._inner.Build();
    }

    private class PanelHostExtensions(List<string> lifecycle, bool wrapNonGenericBuilder) : HostExtensions
    {
        public Func<IServiceProvider, CancellationToken, Task>? OnDbReady { get; init; }

        public Action<IServiceCollection>? ExtraServices { get; init; }

        public IServerHostSettings? ServerSettingsOverride { get; init; }

        public PanelState? Panel { get; private set; }

        public override IHostApplicationBuilder? CreateBuilder(string[] args)
            => wrapNonGenericBuilder
                ? new CustomNonGenericBuilder()
                : new HostApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });

        public override void ConfigureHost(IHost host)
        {
            this.Panel = host.Services.GetRequiredService<PanelState>();
            this.Panel.ConfiguredBeforeStart = !this.Panel.Started;
            lifecycle.Add("configure-host");
        }

        public override IServerHostSettings GetServerSettings(RealmProfile realm)
            => this.ServerSettingsOverride ?? new RealmServerSettings(0, true);

        public override IGameContent GetContent(string season, IConfiguration configuration)
            => new PlayableContent();

        public override void AddPlugIns(PlugInManager plugInManager)
        {
        }

        public override void AddServicesBeforeContainers(
            IServiceCollection services,
            IConfiguration configuration,
            RealmProfile realm,
            StartupOptions options)
        {
            AddTestInitializers(services);
            this.ExtraServices?.Invoke(services);
        }

        public override void AddServicesAfterContainers(
            IServiceCollection services,
            IConfiguration configuration,
            RealmProfile realm,
            StartupOptions options)
        {
            var state = new PanelState();
            services.AddSingleton(state);
            services.AddHostedService(sp => new PanelHostedService(state, sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IServerProvider>()));
        }

        public override async Task OnDatabaseReadyAsync(IServiceProvider services, CancellationToken cancellationToken)
        {
            await AssignFreePortsAsync(services, cancellationToken).ConfigureAwait(false);
            if (this.OnDbReady is not null)
            {
                await this.OnDbReady(services, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task AssignFreePortsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        using var ctx = services.GetRequiredService<IPersistenceContextProvider>().CreateNewConfigurationContext();
        foreach (var cs in await ctx.GetAsync<ConnectServerDefinition>(cancellationToken).ConfigureAwait(false))
        {
            cs.ClientListenerPort = AllocateFreePort();
        }

        foreach (var chat in await ctx.GetAsync<ChatServerDefinition>(cancellationToken).ConfigureAwait(false))
        {
            foreach (var ep in chat.Endpoints)
            {
                ep.NetworkPort = AllocateFreePort();
            }
        }

        foreach (var gs in await ctx.GetAsync<GameServerDefinition>(cancellationToken).ConfigureAwait(false))
        {
            foreach (var ep in gs.Endpoints)
            {
                ep.NetworkPort = AllocateFreePort();
            }
        }

        await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static int AllocateFreePort()
    {
        using var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class LifecycleOrderExtensions(List<string> order) : HostExtensions
    {
        public RealmProfile? BeforeRealm { get; private set; }

        public StartupOptions? BeforeOptions { get; private set; }

        public bool BeforeHasConfig { get; private set; }

        public RealmProfile? AfterRealm { get; private set; }

        public StartupOptions? AfterOptions { get; private set; }

        public bool AfterHasConfig { get; private set; }

        public bool ShouldStartServers { get; init; } = true;

        public override IGameContent GetContent(string season, IConfiguration configuration) => new PlayableContent();

        public override void AddPlugIns(PlugInManager plugInManager)
        {
        }

        public override IServerHostSettings GetServerSettings(RealmProfile realm)
            => new RealmServerSettings(0, this.ShouldStartServers);

        public override Task OnDatabaseReadyAsync(IServiceProvider services, CancellationToken cancellationToken)
            => AssignFreePortsAsync(services, cancellationToken);

        public override void AddServicesBeforeContainers(IServiceCollection services, IConfiguration configuration, RealmProfile realm, StartupOptions options)
        {
            (this.BeforeRealm, this.BeforeOptions, this.BeforeHasConfig) = (realm, options, configuration is not null);
            AddTestInitializers(services);
            services.AddHostedService(_ => new BeforeHostedService(order));
        }

        public override void AddServicesAfterContainers(IServiceCollection services, IConfiguration configuration, RealmProfile realm, StartupOptions options)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            (this.AfterRealm, this.AfterOptions, this.AfterHasConfig) = (realm, options, true);
            base.AddServicesAfterContainers(services, configuration, realm, options);
        }

        public override void AddServices(IServiceCollection services)
            => services.AddHostedService(_ => new AfterHostedService(order));
    }

    private sealed class DirectLifecycleExtensions(List<string> order) : HostExtensions
    {
        public override void AddPlugIns(PlugInManager plugInManager)
        {
        }

        public override void AddServicesBeforeContainers(IServiceCollection services, IConfiguration configuration, RealmProfile realm, StartupOptions options)
            => services.AddHostedService(_ => new BeforeHostedService(order));

        public override void AddServicesAfterContainers(IServiceCollection services, IConfiguration configuration, RealmProfile realm, StartupOptions options)
            => services.AddHostedService(_ => new AfterHostedService(order));
    }

    private static void AddTestInitializers(IServiceCollection services)
    {
        services.AddSingleton<IReadOnlyCollection<IDataInitializationPlugIn>>(x =>
        {
            var provider = x.GetRequiredService<IPersistenceContextProvider>();
            var content = x.GetRequiredService<IGameContent>();
            var loggerFactory = x.GetRequiredService<ILoggerFactory>();
            var plugIns = x.GetRequiredService<PlugInManager>();
            var season = x.GetRequiredService<RealmProfile>().Season;
            return
            [
                new ResilienceSeasonSixInitialization(provider, content, loggerFactory) { Realm = season, PlugIns = plugIns },
                new ResilienceClassicInitialization(provider, content, loggerFactory) { PlugIns = plugIns },
            ];
        });
    }

    private sealed class ResilienceSeasonSixInitialization(IPersistenceContextProvider provider, IGameContent content, ILoggerFactory loggerFactory)
        : SeasonSixDataInitialization(provider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class ResilienceClassicInitialization(IPersistenceContextProvider provider, IGameContent content, ILoggerFactory loggerFactory)
        : ClassicDataInitialization(provider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private abstract class RecordingHostedServiceBase(string name, List<string> order) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            order.Add($"start:{name}");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            order.Add($"stop:{name}");
            return Task.CompletedTask;
        }
    }

    private sealed class BeforeHostedService(List<string> order) : RecordingHostedServiceBase("before", order);

    private sealed class AfterHostedService(List<string> order) : RecordingHostedServiceBase("after", order);

    private sealed class RecordingChatServer(List<string> order) : IChatServer
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public int Id => 999;

        public Guid ConfigurationId => Guid.Empty;

        public string Description => "Chat";

        public ServerType Type => ServerType.ChatServer;

        public ServerState ServerState => ServerState.Stopped;

        public int MaximumConnections => 0;

        public int CurrentConnections => 0;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        ValueTask IManageableServer.StartAsync() => default;

        ValueTask IManageableServer.ShutdownAsync()
        {
            order.Add("container:chat:stop");
            return default;
        }

        public ValueTask<ushort> CreateChatRoomAsync() => new(0);

        public ValueTask<ChatServerAuthenticationInfo?> RegisterClientAsync(ushort roomId, string clientName)
            => new((ChatServerAuthenticationInfo?)null);
    }

    private sealed class FakeFactory(List<string> order) : IGameServerFactory
    {
        public IGameServer Create(GameServerDefinition definition)
        {
            order.Add("container:game:create");
            var fake = FakeServer<IGameServer>.Make(definition.ServerID, []);
            fake.Shutdown = () =>
            {
                order.Add("container:game:stop");
                fake.State = () => ServerState.Stopped;
                return Task.CompletedTask;
            };
            return fake.Server;
        }
    }

    private sealed class ThrowingFactory : IGameServerFactory
    {
        public IGameServer Create(GameServerDefinition definition) => throw new InvalidOperationException("Plugin error");
    }

    private sealed class FaultyConfigProvider : IPersistenceContextProvider
    {
        public IReadOnlyList<ConnectServerDefinition> ConnectDefs { get; set; } = [];

        public IReadOnlyList<ChatServerDefinition> ChatDefs { get; set; } = [];

        public bool ThrowOnGameGet { get; set; }

        public IRepositoryProvider RepositoryProvider => new InMemoryRepositoryProvider();

        public IContext CreateNewContext() => new InMemoryContext(new());

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => new InMemoryContext(new());

        public IConfigurationContext CreateNewConfigurationContext() => new FaultyConfigContext(this);

        public IContext CreateNewTradeContext() => new InMemoryContext(new());

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => new PlayerInMemoryContext(new());

        public IFriendServerContext CreateNewFriendServerContext() => new FriendServerInMemoryContext(new());

        public IGuildServerContext CreateNewGuildContext() => new GuildServerInMemoryContext(new());

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null) => new InMemoryContext(new());

        private sealed class FaultyConfigContext(FaultyConfigProvider owner) : IConfigurationContext
        {
            private readonly ConfigurationInMemoryContext _inner = new(new());

            public bool HasChanges => this._inner.HasChanges;

            public ValueTask<Guid?> GetDefaultGameConfigurationIdAsync(CancellationToken cancellationToken = default)
                => this._inner.GetDefaultGameConfigurationIdAsync(cancellationToken);

            public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default)
                => this._inner.SaveChangesAsync(cancellationToken);

            public IDisposable SuspendChangeNotifications() => this._inner.SuspendChangeNotifications();

            public bool Detach(object item) => this._inner.Detach(item);

            public void Attach(object item) => this._inner.Attach(item);

            public T CreateNew<T>(params object?[] args)
                where T : class
                => this._inner.CreateNew<T>(args);

            public object CreateNew(Type type, params object?[] args) => this._inner.CreateNew(type, args);

            public ValueTask<bool> DeleteAsync<T>(T obj)
                where T : class
                => this._inner.DeleteAsync(obj);

            public ValueTask<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
                where T : class
                => this._inner.GetByIdAsync<T>(id, cancellationToken);

            public ValueTask<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default)
                => this._inner.GetByIdAsync(id, type, cancellationToken);

            public async ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (typeof(T) == typeof(ConnectServerDefinition))
                {
                    return (IEnumerable<T>)(object)owner.ConnectDefs;
                }

                if (typeof(T) == typeof(ChatServerDefinition))
                {
                    return (IEnumerable<T>)(object)owner.ChatDefs;
                }

                if (typeof(T) == typeof(GameServerDefinition) && owner.ThrowOnGameGet)
                {
                    throw new InvalidOperationException("Database config read failed");
                }

                return await this._inner.GetAsync<T>(cancellationToken).ConfigureAwait(false);
            }

            public ValueTask<System.Collections.IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default)
                => this._inner.GetAsync(type, cancellationToken);

            public bool IsSupporting(Type type) => this._inner.IsSupporting(type);

            public void Dispose() => this._inner.Dispose();
        }
    }

    private sealed class CapturingStartupLoggerFactory : ILoggerFactory
    {
        public ConcurrentQueue<string> Errors { get; } = [];

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this.Errors);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> errors) : ILogger
        {
            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Error)
                {
                    errors.Enqueue(formatter(state, exception));
                }
            }

            private sealed class NullScope : IDisposable
            {
                public static NullScope Instance { get; } = new();

                public void Dispose()
                {
                }
            }
        }
    }

    private sealed class StartupFakeStore(List<string> events, string preparedGid) : ICoordinatedSharedCoinStore
    {
        public bool ThrowOnRecoveryLock { get; set; }

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
            => new((PreparedCoinTransaction?)null);

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            events.Add($"commit:{gid}");
            return default;
        }

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            events.Add($"rollback:{gid}");
            return default;
        }

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => new([preparedGid]);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => this.ThrowOnRecoveryLock ? throw new InvalidOperationException("Recovery store offline") : new ValueTask<IAsyncDisposable?>(new DummyLock());

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => new ValueTask<IAsyncDisposable?>(new DummyLock());

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => new((SharedAccount?)null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => new((CoinBalances?)null);

        private sealed class DummyLock : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => default;
        }
    }
}
