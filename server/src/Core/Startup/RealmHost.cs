// <copyright file="RealmHost.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;

/// <summary>Runs all servers of one realm in this process.</summary>
/// <param name="extensions">What HNMO adds to the start.</param>
public sealed class RealmHost(HostExtensions? extensions = null)
{
    private const int Failed = 1;

    private readonly HostExtensions _extensions = extensions ?? new();

    /// <summary>Gets the function which gives the variables of the environment.</summary>
    public Func<string, string?> GetVariable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>Gets the commands which somebody types; <c>null</c> if nobody can.</summary>
    public TextReader? Input { get; init; }

    /// <summary>Gets where messages go before there is a log.</summary>
    public TextWriter Error { get; init; } = Console.Error;

    /// <summary>Gets the folder with the settings of the program.</summary>
    public string SettingsFolder { get; init; } = AppContext.BaseDirectory;

    /// <summary>Gets the file with the logins of the database; <c>null</c> for the one beside the program.</summary>
    public string? ConnectionSettingsPath { get; init; }

    /// <summary>Gets a function which is called when all servers which start by themselves run.</summary>
    public Action<IServiceProvider>? Started { get; init; }

    /// <summary>Runs the realm until it's told to end.</summary>
    /// <param name="args">The arguments of the program.</param>
    /// <param name="cancellationToken">Ends the realm.</param>
    /// <returns>The exit code of the program.</returns>
    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        var season = this.GetVariable("HNMO_SEASON");
        if (RealmCheck.GetExitCode(season, this.Error) is { } exitCode)
        {
            return exitCode;
        }

        Serilog.Core.Logger? log = null;
        LoggerProviderCollection? collectors = null;
        IHost? host = null;
        try
        {
            this._extensions.CheckProgram();
            var realm = new RealmProfile(season);
            var configuration = this.ReadConfiguration();
            args = StartupDevPreset.NormalizeArgs(args, this.GetVariable);
            RealmLog.MovePaths(configuration, realm);

            // The log is made before the host, but only the host knows where a collector gets it from.
            collectors = configuration.IsOtlpExportConfigured() ? new LoggerProviderCollection() : null;
            log = RealmLog.Create(configuration, this._extensions, collectors);
            host = this.CreateHost(realm, args, configuration, log, collectors);
            await this.RunHostAsync(host, realm, cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
#pragma warning disable CA1031 // The program ends here, and its log must have the reason.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // Who runs the server can do something about a cancelled start; they don't need to see the code.
            var details = exception is StartupCancelledException ? null : exception;
            if (log is null)
            {
                await this.Error.WriteLineAsync(details?.ToString() ?? exception.Message).ConfigureAwait(false);
            }
            else
            {
                log.Fatal(details, "The realm has to end: {Reason}", exception.Message);
            }

            return Failed;
        }
        finally
        {
            // The log goes to a collector through the host. So the host must live until the last message is there.
            host?.Services.FlushLogs();
            host?.Dispose();
            collectors?.Dispose();
            if (log is not null)
            {
                await log.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Sends numbers, traces and the log to a collector. All realms have the same name there.</summary>
    private static void AddTelemetry(HostApplicationBuilder builder)
    {
        var meters = new MetricsRegistry();
        meters.AddNetworkMeters();
        meters.AddMeters(GameLogic.Metrics.Meters);
        builder.AddOpenTelemetry("hnmo").AddOpenTelemetryMetrics(meters);
    }

    /// <summary>Uses the stored way to find the own address, if the settings of the program have none. An argument wins over both.</summary>
    private static async Task ApplyStoredResolverAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var section = services.GetRequiredService<IConfiguration>().GetSection("IpResolver")["Type"];
        if (section is { Length: > 0 } && !string.Equals(section, nameof(IpResolverType.Auto), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using var context = services.GetRequiredService<IPersistenceContextProvider>().CreateNewConfigurationContext();
        if ((await context.GetAsync<SystemConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault() is { } stored)
        {
            services.GetRequiredService<ConfigurableIpResolver>().Configure(stored.IpResolver, stored.IpResolverParameter);
        }
    }

    private static async Task StartServersAsync(IServiceProvider services, Microsoft.Extensions.Logging.ILogger logger, CancellationToken cancellationToken)
    {
        if (!services.GetRequiredService<StartupOptions>().AutoStart)
        {
            return;
        }

        await services.GetRequiredService<ChatServerContainer>().StartServersAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await services.GetRequiredService<GameServerContainer>().StartServersAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GameServerRestartException exception)
        {
            // The rest goes on, so that the host can change the settings and start the game servers again.
            logger.LogError(exception, "The game servers don't run.");
        }
    }

    private ConfigurationManager ReadConfiguration()
    {
        var environment = this.GetVariable("ASPNETCORE_ENVIRONMENT") is { Length: > 0 } name ? name : "Production";
        var result = new ConfigurationManager();
        result.SetBasePath(this.SettingsFolder)
            .AddJsonFile("appsettings.json", true, false)
            .AddJsonFile($"appsettings.{environment}.json", true, false)
            .AddEnvironmentVariables();
        return result;
    }

    private IHost CreateHost(RealmProfile realm, string[] args, ConfigurationManager configuration, Serilog.ILogger log, LoggerProviderCollection? collectors)
    {
        if (!ProtocolKeyStore.IsConfigured)
        {
            throw new StartupCancelledException("The keys of the protocol are missing, so no client could connect.");
        }

        var options = new StartupOptions(args, this.GetVariable);
        var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, Configuration = configuration });
        if (collectors is not null)
        {
            AddTelemetry(builder);
        }

        builder.Services.AddSerilog(log, providers: collectors);
        if (options.IsDemo)
        {
            builder.Services.AddSingleton<IMigratableDatabaseContextProvider>(x => new InMemoryPersistenceContextProvider(x.GetRequiredService<ConfigurationChangeSwitch>()));
        }
        else
        {
            builder.Services.AddSingleton<IMigratableDatabaseContextProvider>(x =>
            {
                var provider = new PersistenceContextProvider(x.GetRequiredService<ILoggerFactory>(), x.GetRequiredService<ConfigurationChangeSwitch>()) { ConnectRowStores = () => this._extensions.ConnectRowStores(x) };
                provider.EnableHnmoRowPersistence();
                return provider;
            });
        }

        builder.Services.AddRealm(realm, args, options, configuration, this._extensions);
        return builder.Build();
    }

    private async Task RunHostAsync(IHost host, RealmProfile realm, CancellationToken cancellationToken)
    {
        var services = host.Services;
        var logger = services.GetRequiredService<ILogger<RealmHost>>();
        logger.LogInformation("The realm {Realm} starts.", realm.Season);
        if (!services.GetRequiredService<StartupOptions>().IsDemo)
        {
            var connections = new ConfigFileDatabaseConnectionStringProvider(this._extensions.GetDatabaseSettings, realm.Season, this.ConnectionSettingsPath);
            await connections.InitializeAsync(cancellationToken).ConfigureAwait(false);
            ConnectionConfigurator.Initialize(connections);
        }

        await services.GetRequiredService<DatabasePreparation>().PrepareAsync(cancellationToken).ConfigureAwait(false);
        await ApplyStoredResolverAsync(services, cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<PlugInLoader>().LoadAsync(cancellationToken).ConfigureAwait(false);
        await services.GetRequiredService<StoredConfigurationCheck>().RunAsync(cancellationToken).ConfigureAwait(false);
        await this._extensions.OnDatabaseReadyAsync(services, cancellationToken).ConfigureAwait(false);

        var changes = services.GetRequiredService<ConfigurationChangeSwitch>();
        try
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
            changes.Connect(services.GetRequiredService<ConfigurationChangeHandler>());
            await StartServersAsync(services, logger, cancellationToken).ConfigureAwait(false);
            this.Started?.Invoke(services);
            await this.WaitForEndAsync(services.GetRequiredService<IHostApplicationLifetime>(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            changes.Disconnect();
            logger.LogInformation("The realm {Realm} ends.", realm.Season);
            await host.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task WaitForEndAsync(IHostApplicationLifetime lifetime, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping, cancellationToken);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = end.Token.Register(() => ended.TrySetResult());
        if (this.Input is { } input)
        {
            // The window of a server blocks the thread which reads from it, also after the server ended. So nobody waits for it.
            _ = Task.Run(() => HostConsole.RunAsync(input, lifetime.StopApplication, end.Token), CancellationToken.None);
        }

        await ended.Task.ConfigureAwait(false);
    }
}
