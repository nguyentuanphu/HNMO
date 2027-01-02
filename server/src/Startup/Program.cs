// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System;
using System.ComponentModel.Design;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.ChatServer;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.Discord;
using HNMO.FriendServer;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.TestActors;
using HNMO.GameServer;
using HNMO.GuildServer;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.LoginServer;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.EntityFramework.LoginNames;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Version075;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.LoginNames;
using HNMO.PlugIns;
using HNMO.Startup.TestActors;
using HNMO.Telemetry;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Mcp;
using HNMO.Web.Map;
using HNMO.Web.Map.Map;
using HNMO.Web.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx.Synchronous;
using Serilog;
using Serilog.Debugging;
using Serilog.Extensions.Logging;

/// <summary>Decision returned by <see cref="Program.EvaluateRealmStartGate"/>.</summary>
internal enum RealmStartGateAction
{
    /// <summary>Proceed with normal startup against an already-seeded database.</summary>
    Proceed,

    /// <summary>Initialize or re-initialize the world database schema and seed data.</summary>
    Initialize,

    /// <summary>Skip world database initialization/migrations completely (standalone shared host mode).</summary>
    SkipWorld,

    /// <summary>Refuse startup fail-closed (standalone realm with missing/empty world and no explicit init flag).</summary>
    Refuse,
}

/// <summary>
/// The startup class for an all-in-one game server.
/// </summary>
internal sealed class Program : IDisposable, IAsyncDisposable
{
    private static bool _confirmExit;
    private static SystemConfiguration? _systemConfiguration;

    /// <summary>Gets or sets the resolved standalone host mode for this process.</summary>
    internal static HnmoHostMode HostMode { get; set; } = HnmoHostMode.AllInOne;

    /// <summary>Gets a value indicating whether demo/in-memory ports were already shifted in-memory.</summary>
    internal static bool RuntimePortsShiftedInMemory { get; private set; }

    /// <summary>The connect server's port of a new save (Season 6.3).</summary>
    private const int DefaultConnectServerPort = 44406;

    /// <summary>The chat server's port of a new save (Season 6.3).</summary>
    internal const int DefaultChatServerPort = 45980;

    private readonly IDictionary<int, IGameServer> _gameServers = new Dictionary<int, IGameServer>();
    private readonly IList<IManageableServer> _servers = new List<IManageableServer>();
    private readonly Serilog.ILogger _logger;
    private readonly LoggerProviderCollection _loggerProviders = new();
    private readonly IConfiguration _configuration;

    private IHost? _serverHost;
    private CancellationTokenSource? _exitCts;
    private WebApplication? _startingAdminHost;
    private ChatLogBatchSink? _chatLogBatchSink;
    private bool _testAccountsAreNew;
    private SharedCoinUpkeep? _sharedCoinUpkeep;

    /// <summary>
    /// Initializes a new instance of the <see cref="Program"/> class.
    /// </summary>
    public Program()
    {
        AppDomain.CurrentDomain.UnhandledException += this.OnUnhandledException;
        TaskScheduler.UnobservedTaskException += this.OnUnobservedTaskException;
        SelfLog.Enable(Console.Error);
        var builder = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", false, true)
            .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"}.json", true, true)
            .AddEnvironmentVariables();
        if (HnmoSeasonInstance.IsSecondary || HnmoSeasonInstance.UsesSeparateSharedDatabase())
        {
            builder.AddInMemoryCollection([
                new KeyValuePair<string, string?>("Serilog:WriteTo:1:Args:path", $"logs/log-{HnmoSeasonInstance.Current}.txt"),
            ]);
        }

        var configuration = builder.Build();

        this._configuration = configuration;
        this._logger = new LoggerConfiguration()
            .ReadFrom.Configuration(configuration)
            .WriteTo.Providers(this._loggerProviders)
            .WriteTo.Sink(new ErrorCountingSink())
            .CreateLogger();
        HNMO.GameLogic.PlugIns.HnmoStateStore.WarningLog = message => this._logger.Warning("{Message}", message);
    }

    /// <summary>
    /// Gets the resolved server time zone unified on <see cref="HostSettings.TimeZoneId"/>
    /// (default Sydney), used to interpret periodic event schedules, invasions, and Castle Siege.
    /// </summary>
    internal static TimeZoneInfo ServerTimeZone { get; private set; } = HNMO.Interfaces.HostSettings.ResolveTimeZone(null);

    /// <summary>
    /// Resolves the unified server time zone from <see cref="HostSettings"/>, defaulting to Sydney.
    /// </summary>
    /// <param name="settingsPath">Optional explicit path to <c>hnmo-settings.json</c>.</param>
    /// <returns>The resolved host time zone.</returns>
    internal static TimeZoneInfo ResolveUnifiedServerTimeZone(string? settingsPath = null)
    {
        var path = settingsPath ?? HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var hostSettings = HNMO.Interfaces.HostSettingsStore.TryLoad(path);
        return HNMO.Interfaces.HostSettings.ResolveTimeZone(hostSettings?.TimeZoneId);
    }

    /// <summary>
    /// Returns whether the current <see cref="HnmoSeasonInstance"/> should start game &amp; chat servers and register
    /// game listeners. False in <see cref="HnmoHostMode.Shared"/> mode and when S6.3 runs in background mode.
    /// </summary>
    /// <param name="settings">Optional host settings override; defaults to live <c>save/hnmo-settings.json</c>.</param>
    /// <param name="season">Optional canonical season key override; defaults to <see cref="HnmoSeasonInstance.Current"/>.</param>
    /// <param name="isHubLinked">Optional Hub link override.</param>
    /// <param name="hostMode">Optional host mode override; defaults to <see cref="HostMode"/>.</param>
    /// <param name="isDemo">When <see langword="true"/>, skips consulting <see cref="GrandfatherSealStore"/> and only reads folder-local Hub link state if <c>developer-hub.json</c> already exists.</param>
    /// <returns><c>true</c> if game servers should bind and register; <c>false</c> in shared host or S6 background mode.</returns>
    public static bool ShouldStartGameServersForCurrentSeason(
        HNMO.Interfaces.HostSettings? settings = null,
        string? season = null,
        bool? isHubLinked = null,
        HnmoHostMode? hostMode = null,
        bool isDemo = false)
    {
        if ((hostMode ?? HostMode) == HnmoHostMode.Shared)
        {
            return false;
        }

        var settingsPath = HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var live = settings ?? HNMO.Interfaces.HostSettingsStore.TryLoad(settingsPath, skipGrandfatherCheck: isDemo);
        var saveDir = Path.GetDirectoryName(Path.GetFullPath(settingsPath)) ?? ".";
        bool linked;
        if (isHubLinked.HasValue)
        {
            linked = isHubLinked.Value;
        }
        else if (settings is null)
        {
            linked = !isDemo || File.Exists(Path.Combine(saveDir, "developer-hub.json"))
                ? new HNMO.Integrity.SeasonAdmissionService(saveDir).GetLinkStatus().IsLinked
                : false;
        }
        else
        {
            linked = false;
        }

        if (isDemo && !File.Exists(Path.Combine(saveDir, "developer-hub.json")))
        {
            return HNMO.Interfaces.HnmoSeasonInstance.IsPlayableSeason(live, season, linked);
        }

        return HNMO.Integrity.SavedHostRules.IsPlayableSeason(saveDir, live, linked, season);
    }

    /// <summary>
    /// Evaluates whether startup should proceed, initialize the world database, skip world initialization,
    /// or fail closed based on host mode, database seed status, and explicit init flags (<c>-reinit</c> / <c>--init-world</c>).
    /// </summary>
    /// <param name="status">Detected world database seed status.</param>
    /// <param name="explicitInitRequested">Whether <c>-reinit</c> or <c>--init-world</c> was passed.</param>
    /// <param name="mode">The active <see cref="HnmoHostMode"/>.</param>
    /// <returns>The required <see cref="RealmStartGateAction"/>.</returns>
    internal static RealmStartGateAction EvaluateRealmStartGate(
        WorldDatabaseSeedStatus status,
        bool explicitInitRequested,
        HnmoHostMode mode)
    {
        if (mode == HnmoHostMode.Shared)
        {
            return RealmStartGateAction.SkipWorld;
        }

        if (explicitInitRequested)
        {
            return RealmStartGateAction.Initialize;
        }

        if (status == WorldDatabaseSeedStatus.Seeded)
        {
            return RealmStartGateAction.Proceed;
        }

        return mode == HnmoHostMode.Realm
            ? RealmStartGateAction.Refuse
            : RealmStartGateAction.Initialize;
    }

    /// <summary>
    /// Validates <c>HNMO_SEASON</c> before touching <see cref="HnmoSeasonInstance.Current"/> so an invalid typo exits
    /// with a clear localized error message instead of throwing <see cref="TypeInitializationException"/>.
    /// </summary>
    /// <param name="rawSeason">Raw <c>HNMO_SEASON</c> value.</param>
    /// <param name="errorMessage">Clear human-readable failure message when invalid.</param>
    /// <returns><see langword="true"/> when empty or canonical; otherwise <see langword="false"/>.</returns>
    internal static bool TryValidateRequestedSeason(string? rawSeason, out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(rawSeason) || HNMO.Interfaces.HnmoSeasonInstance.TryParse(rawSeason, out _))
        {
            errorMessage = string.Empty;
            return true;
        }

        var trimmed = rawSeason.Trim();
        errorMessage = $"Invalid {HNMO.Interfaces.HnmoSeasonInstance.EnvironmentVariableName}='{trimmed}'. Supported values: 's6', 's9', 'arena', or 'classic'. / "
            + $"Giá trị {HNMO.Interfaces.HnmoSeasonInstance.EnvironmentVariableName}='{trimmed}' không hợp lệ. Chỉ hỗ trợ: 's6', 's9', 'arena', hoặc 'classic'.";
        return false;
    }

    /// <summary>
    /// The main method.
    /// </summary>
    /// <param name="args">The command line args.</param>
    public static async Task Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
        catch (IOException)
        {
            // Keep default encoding if the host does not permit changing console output encoding.
        }

        if (!TryValidateRequestedSeason(
                Environment.GetEnvironmentVariable(HNMO.Interfaces.HnmoSeasonInstance.EnvironmentVariableName),
                out var invalidSeasonError))
        {
            await Console.Error.WriteLineAsync(invalidSeasonError).ConfigureAwait(false);
            Environment.ExitCode = 1;
            return;
        }

        HNMO.Interfaces.HostSettingsStore.HubLinkReader = saveDir => new HNMO.Integrity.SeasonAdmissionService(saveDir).GetLinkStatus().IsLinked;
        HNMO.Interfaces.HostSettingsStore.FollowsLauncher = true;

        // The build this process runs (the folder's version.json now), kept apart from what is installed later.
        _ = PackageBuildInfo.CaptureRunning(PackageBuildInfo.DefaultFolder());
        using var exitCts = new CancellationTokenSource();
        var exitToken = exitCts.Token;

        void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
        {
            HandleCancelKeyPress(ref _confirmExit, e, exitCts, Console.Out, () => Console.CancelKeyPress -= OnCancelKeyPress);
        }

        Console.CancelKeyPress += OnCancelKeyPress;

        AppDomain.CurrentDomain.ProcessExit += (sender, eventArgs) =>
        {
            if (!exitToken.IsCancellationRequested)
            {
#pragma warning disable VSTHRD103 // Call async methods when in an async method
                exitCts.Cancel();
#pragma warning restore VSTHRD103 // Call async methods when in an async method
                Debug.WriteLine("KILL");
            }
        };

        try
        {
            args = StartupDevPreset.NormalizeArgs(args);
            HostMode = HnmoHostModeParser.Resolve(args);
            HNMO.Persistence.SharedCoinRealm.DefaultRealmOverride =
                HostMode == HnmoHostMode.Shared ? HNMO.Persistence.SharedCoinRealm.SharedHostRealmId : null;
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            Environment.ExitCode = 1;
            await exitCts.CancelAsync().ConfigureAwait(false);
            return;
        }

        if (LoginRenameCommand.IsAskedFor(args))
        {
            Environment.ExitCode = await LoginRenameCommand.RunAsync(args, exitToken).ConfigureAwait(false);
            await exitCts.CancelAsync().ConfigureAwait(false);
            return;
        }

        if (WorldDataMoveCommand.Find(args) is { } isWayBack)
        {
            Environment.ExitCode = await WorldDataMoveCommand.RunAsync(isWayBack, Console.Out, exitToken).ConfigureAwait(false);
            await exitCts.CancelAsync().ConfigureAwait(false);
            return;
        }

        await using var program = new Program();
        try
        {
            await program.InitializeAsync(args, exitCts).ConfigureAwait(false);
        }
        catch (Exception ex) when (FindStartupCancellation(ex) is { } cancellation)
        {
            Console.WriteLine(cancellation.Message);
            Environment.ExitCode = cancellation.ExitCode;

            // The exit handler above cancels the source unless it's cancelled already, but it's disposed when we return.
            await exitCts.CancelAsync().ConfigureAwait(false);
            return;
        }

        if (args.Contains(SeasonDatabaseLogins.PrepareDatabaseArgument, StringComparer.OrdinalIgnoreCase))
        {
            await exitCts.CancelAsync().ConfigureAwait(false);
            return;
        }

        while (!exitToken.IsCancellationRequested)
        {
            await Task.Delay(100).ConfigureAwait(false);

            if (_systemConfiguration?.ReadConsoleInput is true)
            {
                await HandleConsoleInputAsync(exitCts, exitToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Program"/> class.
    /// </summary>
    /// <param name="args">The command line args.</param>
    /// <param name="exitCts">Optional cancellation source for process exit.</param>
    public async Task InitializeAsync(string[] args, CancellationTokenSource? exitCts = null)
    {
        ThrowIfHostSettingsUnreadable();
        args = StartupDevPreset.NormalizeArgs(args);
        HostMode = HnmoHostModeParser.Resolve(args);
        HNMO.Persistence.SharedCoinRealm.DefaultRealmOverride =
            HostMode == HnmoHostMode.Shared ? HNMO.Persistence.SharedCoinRealm.SharedHostRealmId : null;
        try
        {
            ValidateRealmSharedHostConfiguration(
                HostMode,
                Environment.GetEnvironmentVariable(GameServerContainer.SharedHostUrlEnvVar),
                Environment.GetEnvironmentVariable(GameServerContainer.HostSetupTokenEnvVar));
        }
        catch (InvalidOperationException ex)
        {
            this._logger.Error(ex, "{Message}", ex.Message);
            throw new StartupCancelledException(ex.Message);
        }
        this._exitCts = exitCts;
        JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());

        var isDemo = IsDemoMode(args);
        this.VerifyBuildIntegrity();
        if (isDemo)
        {
            GrandfatherSealStore.DisableForDemo = true;
        }
        else
        {
            this.MoveOldStateFiles();
            if (HostMode == HnmoHostMode.Shared && HNMO.GameLogic.PlugIns.BankTopUpPendingStore.TakeOverFromSeasons() is > 0 and var takenOver)
            {
                this._logger.Information("Took over {Count} bank top-ups which the seasons kept themselves before.", takenOver);
            }

            if (HostMode == HnmoHostMode.AllInOne
                && HnmoSeasonInstance.Current != HnmoSeasonInstance.SeasonSix
                && HNMO.GameLogic.PlugIns.BankTopUpPendingStore.ForgetTakenOver(HnmoSeasonInstance.Current) is > 0 and var kept)
            {
                this._logger.Information("{Count} bank top-ups of this season stay in the list of Season 6.3, which took them over.", kept);
            }
        }

        this.ApplyPlayerLicense(isDemo);

        if (args.Contains(SeasonDatabaseLogins.PrepareDatabaseArgument, StringComparer.OrdinalIgnoreCase))
        {
            await this.PrepareDatabaseOnlyAsync(args).ConfigureAwait(false);
            return;
        }

        await this.StartStartingAdminHostAsync(args).ConfigureAwait(false);

        this._logger.Information("Creating host...");
        this._serverHost = await this.CreateHostAsync(args).ConfigureAwait(false);

        var autoStart = _systemConfiguration?.AutoStart is true
                        || args.Contains("-autostart")
                        || !this.IsAdminPanelEnabled(args);

        if (HnmoSeasonInstance.IsSecondary && !ShouldStartGameServersForCurrentSeason(isDemo: isDemo))
        {
            throw new StartupCancelledException(
                $"Season '{HnmoSeasonInstance.Current}' is not admitted to run under the current host settings and HNMO Hub link status.");
        }

        if (autoStart)
        {
            // At the same time: a connect server which waits for a taken port doesn't hold up the others.
            var starts = this._servers.OfType<IConnectServer>().Select(c => c.StartAsync().AsTask());
            if (ShouldStartGameServersForCurrentSeason(isDemo: isDemo))
            {
                starts = starts.Concat(this._gameServers.Values.Select(g => g.StartAsync().AsTask()));
            }

            await Task.WhenAll(starts.ToList()).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles Ctrl+C confirmation and graceful cancellation without immediately terminating the process mid-save.
    /// </summary>
    internal static void HandleCancelKeyPress(
        ref bool confirmExit,
        ConsoleCancelEventArgs e,
        CancellationTokenSource exitCts,
        TextWriter output,
        Action? unsubscribe = null)
    {
        e.Cancel = true;
        if (confirmExit)
        {
#pragma warning disable VSTHRD103 // Synchronous Console.CancelKeyPress handler
            exitCts.Cancel();
#pragma warning restore VSTHRD103
            unsubscribe?.Invoke();
            output.WriteLine("\nBye! Press enter to finish");
        }
        else
        {
            confirmExit = true;
            output.Write("\nConfirm shutdown? (y/N) ");
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await this.StopStartingAdminHostAsync().ConfigureAwait(false);
        var stoppedCompletely = false;
        if (this._serverHost is { } serverHost)
        {
            this._serverHost = null;
            using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await serverHost.StopAsync(stopCts.Token).ConfigureAwait(false);
                stoppedCompletely = true;
            }
            catch (OperationCanceledException)
            {
                // Bounded shutdown timeout expired.
            }

            serverHost.Dispose();
        }

        if (Interlocked.Exchange(ref this._chatLogBatchSink, null) is { } chatLogBatchSink)
        {
            await chatLogBatchSink.DisposeAsync().ConfigureAwait(false);
        }

        if (Interlocked.Exchange(ref this._sharedCoinUpkeep, null) is { } sharedCoinUpkeep)
        {
            await sharedCoinUpkeep.DisposeAsync().ConfigureAwait(false);
        }

        if (stoppedCompletely)
        {
            this.LeaveFolderSeat();
        }
    }

    /// <summary>The last step of a complete stop: another HNMO folder may have the seat now, unless this one is back at once.</summary>
    private void LeaveFolderSeat()
    {
        try
        {
            if (Environment.ExitCode == HostSettingsStore.RestartExitCode)
            {
                FolderSeat.KeepForRestart();
            }

            FolderSeat.Leave();
        }
        catch (Exception ex)
        {
            this._logger.Warning(ex, "HNMO licence: the folder seat couldn't be given back; it ends by itself after two minutes.");
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private async Task StartStartingAdminHostAsync(string[] args)
    {
        if (!this.IsAdminPanelEnabled(args))
        {
            return;
        }

        var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        if (string.IsNullOrWhiteSpace(urls))
        {
            return;
        }

        try
        {
            var startedUtc = DateTimeOffset.UtcNow;
            string realmName;
            string realmNameVi;
            if (HostMode == HnmoHostMode.Shared)
            {
                realmName = "Shared Host";
                realmNameVi = "Server dùng chung";
            }
            else
            {
                var realm = HnmoSeasonInstance.Describe(HnmoSeasonInstance.Current);
                realmName = realm.DisplayName;
                realmNameVi = HnmoSeasonInstance.IsArena ? "Đấu trường (Arena)" : realm.DisplayNameVi;
            }

            var builder = WebApplication.CreateSlimBuilder();
            Microsoft.AspNetCore.Hosting.HostingAbstractionsWebHostBuilderExtensions.UseUrls(
                builder.WebHost,
                urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            builder.Logging.ClearProviders();
            var app = builder.Build();
            app.Map("/{**catchAll}", async (Microsoft.AspNetCore.Http.HttpContext context) =>
            {
                var elapsed = Math.Max(0, (int)(DateTimeOffset.UtcNow - startedUtc).TotalSeconds);
                context.Response.StatusCode = Microsoft.AspNetCore.Http.StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.RetryAfter = "5";
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers[RealmStartingPage.HeaderName] = "1";
                context.Response.ContentType = "text/html; charset=utf-8";
                var html = RealmStartingPage.Render(realmName, realmNameVi, elapsed);
                await Microsoft.AspNetCore.Http.HttpResponseWritingExtensions.WriteAsync(context.Response, html, context.RequestAborted).ConfigureAwait(false);
            });
            await app.StartAsync().ConfigureAwait(false);
            this._startingAdminHost = app;
        }
        catch (Exception ex)
        {
            this._logger.Warning(ex, "Could not bind temporary starting page on {Urls}; continuing startup.", urls);
        }
    }

    private async Task StopStartingAdminHostAsync()
    {
        if (this._startingAdminHost is not { } app)
        {
            return;
        }

        this._startingAdminHost = null;
        try
        {
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
        }
    }

    /// <summary>
    /// Takes the state files older versions wrote into the server folder (<c>server/hnmo-state.json</c>,
    /// <c>server/save/…</c>, the worlds list, exported database logs) into the package's <c>save</c> folder, once,
    /// before any plug-in opens them. The originals stay for an older version (rollback).
    /// </summary>
    private void MoveOldStateFiles()
    {
        if (HostMode != HnmoHostMode.Shared
            && HnmoSeasonInstance.Current == HnmoSeasonInstance.SeasonSix
            && HnmoSeasonInstance.IsSplitSeasonSixEnabled())
        {
            // Next to a Shared Host these files are the Shared Host's: only one program takes them.
            return;
        }

        var saveFolder = HnmoSaveFolder.Default;
        foreach (var line in saveFolder.MoveOldStateFiles(HnmoSeasonInstance.Current, DateTime.UtcNow))
        {
            this._logger.Information("HNMO save folder: {Line}", line);
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when the server was launched with <c>-demo</c>.
    /// </summary>
    /// <param name="args">The command line args.</param>
    /// <returns><see langword="true"/> if <c>-demo</c> is present.</returns>
    internal static bool IsDemoMode(string[] args) => args.Contains("-demo");

    /// <summary>
    /// Registers the pre-1.0.8 PostgreSQL realm probe and evaluates the first-start grandfather seal unless running in
    /// <c>-demo</c> mode or without a configured database connection string.
    /// </summary>
    /// <param name="isDemo">Whether the server is running in <c>-demo</c> mode.</param>
    /// <param name="connectionString">The configured database connection string, if any.</param>
    /// <param name="baseDirectory">The server base directory used to locate <c>save/</c>.</param>
    /// <returns><see langword="true"/> when the probe was registered; otherwise <see langword="false"/>.</returns>
    internal static bool TryRegisterPre108GrandfatherProbe(bool isDemo, string? connectionString, string baseDirectory)
    {
        if (isDemo || string.IsNullOrEmpty(connectionString))
        {
            return false;
        }

        Pre108RealmDatabaseProbe.Register(connectionString);
        var pre108SaveDir = Path.GetDirectoryName(Path.GetFullPath(HostSettingsStore.ResolveDefaultPath(baseDirectory))) ?? baseDirectory;
        _ = GrandfatherSealStore.EvaluateOrRecordFirstStart(pre108SaveDir);
        return true;
    }

    /// <summary>
    /// Sets the players allowed at once from the folder's license (signed with the owner's key, FolderLicence):
    /// 10 without one. The license may name an expiry date and a computer (its id is logged here).
    /// </summary>
    /// <param name="isDemo">When <see langword="true"/>, keeps licence checks in memory without writing seat or hub state files.</param>
    internal void ApplyPlayerLicense(bool isDemo = false)
    {
        var serverDir = AppContext.BaseDirectory;
        var hostSettings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(serverDir), skipGrandfatherCheck: isDemo);
        DeveloperHub.StateFile = isDemo
            ? null
            : Path.Combine(Path.GetDirectoryName(HostSettingsStore.ResolveDefaultPath(serverDir)) ?? serverDir, "developer-hub.json");
        var oldFiles = FolderLicence.OldFiles(serverDir, hostSettings?.LicenseFilePath);
        var fileBytes = FolderLicence.Read(oldFiles, out var isUnreadable);
        var held = isUnreadable ? DeveloperHub.HeldLicence(DateTime.UtcNow) : null;
        if (isUnreadable)
        {
            this._logger.Warning(
                "HNMO license: the licence file is there but another program holds it; it is tried again every 30 seconds. {Result}",
                held is { } copy ? $"The plan stays on until {copy.UntilUtc:yyyy-MM-dd HH:mm} UTC." : "Until then the Community plan's limit applies.");
        }

        var checkedBytes = held is { } inUse ? System.Text.Encoding.UTF8.GetBytes(inUse.Licence) : fileBytes;
        var licenseText = checkedBytes is null ? null : System.Text.Encoding.UTF8.GetString(checkedBytes);
        DeveloperHub.MachineId = PlayerLicense.MachineId;
        DeveloperHub.LegacyMachineId = PlayerLicense.LegacyMachineId;
        DeveloperHub.LicenceFile = licenseText;
        var legacyRetired = DeveloperHub.IsLegacyRetired(DeveloperHub.LicenceIdOf(licenseText));
        var license = PlayerLicense.CheckWithEmbeddedKeys(
            checkedBytes,
            PlayerLicense.MachineId,
            DeveloperHub.LicenceDay(licenseText, DateTime.UtcNow),
            PlayerLicense.LegacyMachineId,
            season: null,
            legacyRetired: legacyRetired);
        if (license.IsValid && DeveloperHub.IsWithdrawn(DeveloperHub.LicenceFile))
        {
            license = PlayerLicense.Default("The HNMO developer withdrew this licence: up to 10 players at once.");
        }

        LicensedPlayerLimit.ConfigureLicenceReader(
            () => FolderLicence.Read(oldFiles, out var isHeld, TimeSpan.Zero) ?? (isHeld ? throw new IOException("Another program holds the plan's file.") : null),
            isUnreadable);
        if (!isDemo)
        {
            DeveloperHub.BeginHubContact(DateTime.UtcNow);
            this.StartFolderSeat();
            if (Path.GetDirectoryName(DeveloperHub.StateFile) is { Length: > 0 } saveDir)
            {
                HostRulesStart.Apply(saveDir, DateTimeOffset.UtcNow);
                var realmKey = HnmoSeasonInstance.Current;
                if (!string.Equals(realmKey, "shared", StringComparison.OrdinalIgnoreCase))
                {
                    HNMO.GameLogic.CustomModules.CustomModulesPackStore.SharedDefault.LoadSavedForSeason(saveDir, realmKey, realmKey);
                    _ = Task.Run(() => HNMO.GameLogic.CustomModules.CustomModulesPackStore.SharedDefault.InitializeForSeasonAsync(saveDir, realmKey, realmKey));
                }
            }
        }

        var enforced = LicensedPlayerLimit.ApplyLicence(fileBytes, DateTime.UtcNow);
        if (enforced != LicensedPlayerLimit.DefaultMaximum || !license.IsValid)
        {
            var securityBackend = IntegrityVerifier.IsNativeSecurityLoaded ? "native" : "managed";
            this._logger.Information("HNMO license: {Message} (this computer's id: {MachineId}, security core: {Backend})", LicenceMessageAtStart(license, enforced), PlayerLicense.MachineId, securityBackend);
        }
    }

    /// <summary>What the log says about the licence at the start; one that is kept after a reinstall isn't reported as refused.</summary>
    /// <param name="license">The result of the check for this computer.</param>
    /// <param name="effectiveMaximum">Optional effective player limit already resolved by <see cref="LicensedPlayerLimit"/>.</param>
    /// <returns>The message.</returns>
    internal static string LicenceMessageAtStart(PlayerLicense license, int? effectiveMaximum = null)
    {
        if (!license.IsValid && LicensedPlayerLimit.HasVerifiedEntitlement)
        {
            return $"The license is for another computer id (a reinstalled system has a new one). It stays in use here: up to {LicensedPlayerLimit.Maximum} players at once. The admin panel's Server plan page says whether this computer has to be confirmed.";
        }

        var limit = effectiveMaximum ?? LicensedPlayerLimit.Maximum;
        if (!license.IsValid && limit != PlayerLicense.DefaultMaximumPlayers)
        {
            var defaultText = $"up to {PlayerLicense.DefaultMaximumPlayers} players at once";
            if (license.Message.Contains(defaultText, StringComparison.Ordinal))
            {
                return license.Message.Replace(defaultText, $"up to {limit} players at once", StringComparison.Ordinal);
            }
        }

        return license.Message;
    }

    /// <summary>
    /// Returns <see langword="true"/> only in <c>DEBUG</c> builds when <c>HNMO_DEV_SKIP_FOLDER_SEAT</c> is set to
    /// <c>1</c>, <c>true</c>, or <c>yes</c> (case-insensitive). Always returns <see langword="false"/> in Release builds.
    /// </summary>
    /// <param name="envValue">The <c>HNMO_DEV_SKIP_FOLDER_SEAT</c> environment variable value.</param>
    /// <returns><see langword="true"/> when <see cref="StartFolderSeat"/> should be skipped for local DEBUG development.</returns>
    internal static bool ShouldSkipFolderSeatForDebugDev(string? envValue)
    {
#if DEBUG
        var trimmed = envValue?.Trim();
        return trimmed is not null
            && (trimmed.Equals("1", StringComparison.Ordinal)
                || trimmed.Equals("true", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase));
#else
        _ = envValue;
        return false;
#endif
    }

    /// <summary>
    /// Gives the folder its code for the hub's reports and starts the licence's folder limit, which does nothing until the
    /// HNMO developer's hub switches it on (<see cref="FolderSeat"/>).
    /// </summary>
    private void StartFolderSeat()
    {
#if DEBUG
        if (ShouldSkipFolderSeatForDebugDev(Environment.GetEnvironmentVariable("HNMO_DEV_SKIP_FOLDER_SEAT")))
        {
            this._logger.Warning("DEBUG build: skipping FolderSeat because HNMO_DEV_SKIP_FOLDER_SEAT is set.");
            return;
        }
#endif
        if (Path.GetDirectoryName(DeveloperHub.StateFile) is not { Length: > 0 } saveDir)
        {
            return;
        }

        try
        {
            (DeveloperHub.FolderCode, DeveloperHub.LegacyFolderCode) = FolderIdentity.CodesForSaveDirectory(saveDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.Warning(ex, "HNMO folder: the install id in {SaveDir} can't be written; the folder limit doesn't apply.", saveDir);
            return;
        }

        var logger = new Serilog.Extensions.Logging.SerilogLoggerFactory(this._logger).CreateLogger(typeof(FolderSeat).FullName!);
        FolderSeat.Configure(new FolderSeats(FolderSeats.DefaultDirectory(), DeveloperHub.MachineId, DeveloperHub.FolderCode, FolderIdentity.FolderOf(saveDir), legacyFolderCode: DeveloperHub.LegacyFolderCode), logger);
        FolderSeat.Start();
    }

    private void VerifyPreReleaseLeaseGate()
    {
        var serverDir = AppContext.BaseDirectory;
        var contentRoot = Path.GetFullPath(Path.Combine(serverDir, ".."));
        string? version = null;
        foreach (var candidate in new[]
                 {
                     Path.Combine(serverDir, "VERSION"),
                     Path.Combine(contentRoot, "VERSION"),
                     Path.Combine(Directory.GetCurrentDirectory(), "VERSION"),
                 })
        {
            if (File.Exists(candidate))
            {
                version = File.ReadAllText(candidate).Trim();
                break;
            }
        }

        if (!PreReleaseStartupGate.IsPreReleaseVersion(version))
        {
            return;
        }

        var saveDir = this._configuration["SaveDirectory"] ?? Path.Combine(contentRoot, "save");
        var leasePath = this._configuration["Canary:LeasePath"]
            ?? Environment.GetEnvironmentVariable("HNMO_CANARY_LEASE_PATH")
            ?? Path.Combine(saveDir, "canary-lease.json");
        var clockHighWaterPath = Path.Combine(saveDir, "canary-clock-hw.json");

        var result = PreReleaseStartupGate.EvaluateFile(
            version,
            leasePath,
            clockHighWaterPath,
            HostMachineIdentity.MachineId,
            HNMO.Security.Core.SecurityKeys.Documents, // the hub signs the lease with the key of its documents, not with the one of the packages
            DateTimeOffset.UtcNow);

        if (!result.Allowed)
        {
            throw new StartupCancelledException(result.Message);
        }
    }

    /// <summary>
    /// Checks the signed list of this build's files. A build which was changed starts all the same, as the free server with
    /// <see cref="PlayerLicense.DefaultMaximumPlayers"/> players and a warning for the host (<see cref="LicensedPlayerLimit"/>); only
    /// changed credit files refuse the start.
    /// </summary>
    private void VerifyBuildIntegrity()
    {
        var onMismatch = this._configuration["Integrity:OnMismatch"];
        var requireSigned = StartupIntegrityGate.ParseRequireSigned(
            this._configuration["Integrity:RequireSigned"],
            Environment.GetEnvironmentVariable("HNMO_REQUIRE_SIGNED"));
        var requireNative = StartupIntegrityGate.ParseRequireNative(
            this._configuration["Integrity:RequireNative"],
            Environment.GetEnvironmentVariable("HNMO_REQUIRE_NATIVE"));
        if (requireNative && IntegrityVerifier.IsPackagedBuild)
        {
            // A released server always starts. Without the library it came with, it is the free server (EntitlementAuthority).
            this._logger.Information("HNMO integrity: Integrity:RequireNative counts in developer builds only.");
            requireNative = false;
        }

        var buildStampValid = HnmoBuildStamp.IsValid();

        var publicKeyPem = IntegrityVerifier.LoadEmbeddedPublicKeyPem();
        this.VerifyPreReleaseLeaseGate();
        if (publicKeyPem is null)
        {
            DeveloperHub.Integrity = buildStampValid ? "unsigned" : "modified";
            if (!buildStampValid)
            {
                LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.ManifestInvalid);
                LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow);
            }

            if (requireSigned || (requireNative && !IntegrityVerifier.IsNativeSecurityLoaded))
            {
                throw new StartupCancelledException(
                    requireNative && !IntegrityVerifier.IsNativeSecurityLoaded
                        ? "HNMO integrity: native security library required (Integrity:RequireNative=true), but HNMO.Security.Native is not loaded; refusing startup."
                        : "HNMO integrity: the embedded public key is missing (Integrity:RequireSigned=true); refusing startup.");
            }

            this._logger.Warning("HNMO integrity: embedded public key resource not found (unsigned build).");
            return;
        }

        var serverDir = AppContext.BaseDirectory;
        var contentRoot = Path.GetFullPath(Path.Combine(serverDir, ".."));
        var isPackagedBuild = IntegrityVerifier.IsPackagedBuild;
        var cachedResult = IntegrityVerifier.VerifyFolder(serverDir, contentRoot, publicKeyPem);
        var cachedAtUtc = DateTime.UtcNow;
        var runtimeCreditShutdownScheduled = 0;
        var isUnreadableNoted = false;
        NoteUnreadable(cachedResult);

        void NoteUnreadable(IntegrityResult result)
        {
            var isHeld = result.UnreadableFiles is { Count: > 0 };
            if (isHeld && !isUnreadableNoted)
            {
                var files = string.Join(", ", result.UnreadableFiles!.Take(5));
                this._logger.Warning(
                    "HNMO integrity: another program (a virus scanner or a backup?) holds {Files}, so HNMO couldn't check them. HNMO goes on and checks again every minute. / Một chương trình khác (phần mềm diệt virus hoặc sao lưu?) đang giữ {Files} nên HNMO chưa kiểm tra được. HNMO vẫn chạy và kiểm tra lại mỗi phút.",
                    files,
                    files);
            }

            isUnreadableNoted = isHeld;
        }

        IntegrityStatus CheckIntegrity()
        {
            var now = DateTime.UtcNow;
            if (now - cachedAtUtc >= TimeSpan.FromMinutes(1))
            {
                var refresh = StartupIntegrityGate.VerifyRuntimeRefresh(
                    () => IntegrityVerifier.VerifyFolder(serverDir, contentRoot, publicKeyPem),
                    isPackagedBuild);
                cachedAtUtc = now;
                NoteUnreadable(refresh.Result);
                if (refresh.Result.IsIncomplete && cachedResult.Status != IntegrityStatus.Ok)
                {
                    // What couldn't be read now doesn't undo what an earlier look found.
                    return cachedResult.Status;
                }

                cachedResult = refresh.Result;
                DeveloperHub.Integrity = refresh.TelemetryStatus;
                DeveloperHub.CreditTamperDetected = refresh.CreditTamperConfirmed;
                DeveloperHub.CreditTamperFiles = refresh.CreditTamperFiles ?? string.Empty;

                if (refresh.ShouldScheduleCleanShutdown
                    && Interlocked.Exchange(ref runtimeCreditShutdownScheduled, 1) == 0)
                {
                    ServerIncidentTelemetry.Default.ReportSecurityAnomaly(
                        "INTEGRITY_TAMPER_DETECTED",
                        "Runtime credit or theme integrity tamper detected.");
                    _ = this.ScheduleCleanSaveAndShutdownForCreditTamperAsync(refresh.CreditTamperFiles);
                }

                return cachedResult.Status;
            }

            DeveloperHub.Integrity = cachedResult.Status switch
            {
                IntegrityStatus.Ok => "ok",
                IntegrityStatus.Unsigned => "unsigned",
                _ => "modified",
            };
            return cachedResult.Status;
        }

        var initialStatus = CheckIntegrity();
        LicensedPlayerLimit.ConfigureBuildIntegrity(CheckIntegrity);
        LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow);

        var decision = StartupIntegrityGate.Evaluate(
            cachedResult,
            onMismatch,
            requireSigned,
            buildStampValid,
            isPackagedBuild: isPackagedBuild,
            requireNative: requireNative,
            nativeLoaded: IntegrityVerifier.IsNativeSecurityLoaded);
        DeveloperHub.Integrity = decision.TelemetryStatus;
        DeveloperHub.CreditTamperDetected = !decision.Allowed && isPackagedBuild && cachedResult.HasCreditMismatch;
        DeveloperHub.CreditTamperFiles = DeveloperHub.CreditTamperDetected
            ? string.Join(", ", cachedResult.MismatchedCreditFiles ?? cachedResult.MismatchedFiles)
            : string.Empty;

        var collision = ServerClientCollisionDetector.DetectInDirectory(serverDir);
        if (collision.HasCollision)
        {
            this._logger.Error("{MessageEn} {MessageVi}", collision.MessageEn, collision.MessageVi);
        }

        if (!decision.Allowed)
        {
            ServerIncidentTelemetry.Default.ReportSecurityAnomaly(
                "INTEGRITY_TAMPER_DETECTED",
                "Startup integrity gate refused execution.");
            ServerIncidentTelemetry.Default.FlushAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
            this._logger.Error("{Message}", decision.RefusalReason);
            var reason = collision.HasCollision
                ? $"{collision.MessageEn} {collision.MessageVi} ({decision.RefusalReason ?? cachedResult.Message})"
                : (decision.RefusalReason ?? cachedResult.Message);
            throw new StartupCancelledException(reason);
        }

        if (initialStatus == IntegrityStatus.Ok)
        {
            this._logger.Information("{Message} (security core: {Backend})", cachedResult.Message, IntegrityVerifier.IsNativeSecurityLoaded ? "native" : "managed");
        }
        else if (initialStatus is IntegrityStatus.FileMismatch or IntegrityStatus.SignatureInvalid or IntegrityStatus.ManifestInvalid)
        {
            this._logger.Warning("{Message} Keeping the server online with players capped at {DefaultLimit}.", cachedResult.Message, PlayerLicense.DefaultMaximumPlayers);
        }
        else
        {
            this._logger.Warning("{Message}", cachedResult.Message);
        }

        if (EntitlementAuthority.IsLibraryMissing)
        {
            this._logger.Warning(
                "HNMO integrity: the security library of this release is missing or can't be loaded. Up to {DefaultLimit} players can play at once until it is back; please reinstall HNMO or check the virus scanner. / Thư viện bảo mật của bản phát hành này bị thiếu hoặc không nạp được. Tối đa {DefaultLimit} người chơi cùng lúc cho đến khi có lại; vui lòng cài lại HNMO hoặc kiểm tra phần mềm diệt virus.",
                PlayerLicense.DefaultMaximumPlayers,
                PlayerLicense.DefaultMaximumPlayers);
        }
    }

    private async Task ScheduleCleanSaveAndShutdownForCreditTamperAsync(string? creditFiles)
    {
        this._logger.Fatal(
            "HNMO integrity: developer credit or fixed theme files were modified during runtime ({Files}). Scheduling clean state save and shutdown; next startup will be refused. / Phát hiện tệp ghi công nhà phát triển hoặc giao diện cố định bị sửa khi đang chạy ({Files}). Đang lưu trạng thái an toàn và tắt server; lần khởi động tiếp theo sẽ bị từ chối.",
            creditFiles ?? string.Empty);

        try
        {
            foreach (var server in this._servers.ToArray())
            {
                try
                {
                    await server.ShutdownAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    this._logger.Error(ex, "Error shutting down server {Server} during runtime credit integrity enforcement.", server);
                }
            }

            Environment.ExitCode = 1;
            if (this._serverHost is { } serverHost)
            {
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await serverHost.StopAsync(stopCts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger.Error(ex, "Failed to stop host cleanly during runtime credit integrity enforcement.");
        }
        finally
        {
            if (this._exitCts is { } exitCts)
            {
                await exitCts.CancelAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Stops the start when the host's settings file is there but can't be read: ports, seasons and limits would all be
    /// wrong with default settings. A file which is only busy gets some time first.
    /// </summary>
    private static void ThrowIfHostSettingsUnreadable()
    {
        try
        {
            HostSettingsStore.ThrowIfUnreadable(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory), HostSettingsStore.StartBusyWait);
        }
        catch (HostSettingsUnreadableException ex)
        {
            throw new StartupCancelledException(ex.Message, HostSettingsStore.UnreadableSettingsExitCode);
        }
    }

    /// <summary>
    /// Finds the <see cref="StartupCancelledException"/> in the given exception, which can be wrapped, e.g. when the
    /// context provider is created while the host resolves its services.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The found cancellation; <c>null</c>, if there is none.</returns>
    private static StartupCancelledException? FindStartupCancellation(Exception exception)
    {
        return exception switch
        {
            StartupCancelledException cancellation => cancellation,
            AggregateException aggregate => aggregate.InnerExceptions.Select(FindStartupCancellation).FirstOrDefault(found => found is not null),
            { InnerException: { } inner } => FindStartupCancellation(inner),
            _ => null,
        };
    }

    private static void DisplayCommands()
    {
        var commandList = "help, exit, gc, pid";
        Console.WriteLine($"Commands available: {commandList}");
    }

    private static async Task HandleConsoleInputAsync(CancellationTokenSource exitCts, CancellationToken exitToken)
    {
        Console.Write("> ");
        var input = (await Console.In.ReadLineAsync(exitToken).ConfigureAwait(false))?.ToLower();

        switch (input)
        {
            case "y" when _confirmExit:
            case "exit":
                await exitCts.CancelAsync().ConfigureAwait(false);
                break;
            case "gc":
                GC.Collect();
                Console.WriteLine("Garbage Collected!");
                break;
            case "pid":
                var process = Process.GetCurrentProcess();
                var pid = process.Id.ToString();
                Console.WriteLine($"PID: {pid}");
                break;
            case "?":
            case "help":
                DisplayCommands();
                break;
            case "":
            case null:
                break;
            default:
                Console.WriteLine("Unknown command");
                DisplayCommands();
                break;
        }

        if (_confirmExit && !string.IsNullOrWhiteSpace(input))
        {
            _confirmExit = false;
        }
    }

    private static IPacketCaptureService CreatePacketCaptureService(IServiceProvider serviceProvider)
    {
        var serverProvider = serviceProvider.GetService<IServerProvider>()
                             ?? throw new InvalidOperationException($"{nameof(IServerProvider)} not registered.");
        var bufferSize = _systemConfiguration?.NetworkAnalyzerLiveBufferSize ?? 0;
        return new PacketCaptureService(
            serverProvider,
            bufferSize > 0 ? bufferSize : LiveCapturedConnection.DefaultMaximumPacketCount);
    }

    /// <summary>
    /// Determines whether the database schema and the mandatory configuration updates are applied
    /// at start without asking the user.
    /// </summary>
    /// <param name="contextProvider">The context provider.</param>
    /// <returns><c>true</c>, if <see cref="SystemConfiguration.AutoUpdateSchema"/> is set.</returns>
    private static async Task<bool> ShouldUpdateAutomaticallyAsync(IMigratableDatabaseContextProvider contextProvider)
    {
        return _systemConfiguration?.AutoUpdateSchema is true
               || await contextProvider.ShouldDoAutoSchemaUpdateAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a plugin manager with the configuration update plugins, which are active according to their plugin configurations.
    /// </summary>
    /// <param name="contextProvider">The context provider.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <returns>The plugin manager.</returns>
    private static async Task<PlugInManager> CreateUpdatePlugInManagerAsync(IPersistenceContextProvider contextProvider, ILoggerFactory loggerFactory)
    {
        var plugInManager = new PlugInManager(null, loggerFactory, null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IConfigurationUpdatePlugIn>();

        // An update which is deactivated in its plugin configuration isn't offered on the admin panel either.
        var updateTypeIds = plugInManager.KnownPlugInTypes.Select(type => type.GUID).ToHashSet();
        using var context = contextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var configurations = await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false);
        plugInManager.ReadConfigurations(configurations.Where(configuration => updateTypeIds.Contains(configuration.TypeId)));
        return plugInManager;
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        ServerIncidentTelemetry.Default.ReportCrash(
            e.ExceptionObject as Exception,
            e.IsTerminating ? "UNHANDLED_FATAL_EXCEPTION" : "UNHANDLED_EXCEPTION",
            e.IsTerminating);
        if (e.IsTerminating)
        {
            this._logger.Fatal(e.ExceptionObject as Exception, "Unhandled exception leading to terminating application: {0}", e.ExceptionObject);

            // The process ends when this handler returns: without the wait, the report is never sent.
            ServerIncidentTelemetry.Default.FlushAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
        }
        else
        {
            this._logger.Error(e.ExceptionObject as Exception, "Unhandled exception: {0}", e.ExceptionObject);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        ServerIncidentTelemetry.Default.ReportCrash(e.Exception, "UNOBSERVED_TASK_EXCEPTION");
        this._logger.Error(e.Exception, "Unobserved task exception.");
    }

    /// <summary>
    /// Adds the logging with Serilog and, if an OTLP endpoint is configured, the export of
    /// logs, metrics and traces with OpenTelemetry.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    /// <remarks>
    /// Serilog stays in charge of the log levels, the console and the log files.
    /// It writes to the logger providers of the host as well, of which only the OpenTelemetry
    /// one is left - otherwise, the console of the host would get every entry twice.
    /// </remarks>
    private void AddLoggingAndTelemetry(WebApplicationBuilder builder)
    {
        if (!builder.Configuration.IsOtlpExportConfigured())
        {
            builder.Host.UseSerilog(this._logger);
            return;
        }

        builder.Logging.ClearProviders();
        builder.AddOpenTelemetry("hnmo");

        var metricsRegistry = new MetricsRegistry();
        metricsRegistry.AddNetworkMeters();
        metricsRegistry.AddMeters(GameLogic.Metrics.Meters);
        builder.AddOpenTelemetryMetrics(metricsRegistry);

        builder.Host.UseSerilog(this._logger, providers: this._loggerProviders);
    }

    private async Task<IHost> CreateHostAsync(string[] args)
    {
        // Ensure GameLogic and GameServer Assemblies are loaded
        _ = GameLogic.Rand.NextInt(1, 2);
        _ = DataInitialization.Id;
        _ = HNMO.GameServer.ClientVersionResolver.DefaultVersion;

        var isDemo = IsDemoMode(args);
        var addAdminPanel = this.IsAdminPanelEnabled(args);
        await new ConfigFileDatabaseConnectionStringProvider().InitializeAsync(default).ConfigureAwait(false);
        if (!isDemo)
        {
            _ = TryRegisterPre108GrandfatherProbe(isDemo, PersistenceContextProvider.ResolveConnectionString(), AppContext.BaseDirectory);

            // Without the launcher's value (a host's own PostgreSQL), read the connection limit before anything connects,
            // so that the pools fit it (DatabaseConnectionLimits).
            using var detectionLoggerFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(this._logger);
            var poolLogger = detectionLoggerFactory.CreateLogger(typeof(ConnectionConfigurator).FullName!);
            await ConnectionConfigurator.DetectServerConnectionsAsync(poolLogger).ConfigureAwait(false);
            await ConnectionConfigurator.WarnWithoutPreparedTransactionsAsync(poolLogger).ConfigureAwait(false);
            ConnectionConfigurator.LogPoolConfiguration(poolLogger);
        }

        var builder = WebApplication.CreateBuilder(args);

        this.AddLoggingAndTelemetry(builder);
        if (addAdminPanel)
        {
            // The storage of the admin panel users has to be registered before the panel itself,
            // which only adds a fallback when nothing else is registered.
            builder.Services.AddAdminUserRepository();
            builder.Services.AddSingleton<IBackupService>(s =>
            {
                var contextProvider = s.GetRequiredService<IMigratableDatabaseContextProvider>();
                if (contextProvider is IPersistenceContextProvider persistenceContextProvider)
                {
                    return new BackupService(persistenceContextProvider, s.GetRequiredService<IAdminUserRepository>());
                }

                return new InMemoryBackupService(s.GetRequiredService<IPersistenceContextProvider>(), s.GetRequiredService<IAdminUserRepository>());
            });
            if (!args.Contains("-demo"))
            {
                // A snapshot of the database is only possible when there is a real database.
                builder.Services.AddSingleton<IDatabaseSnapshotService, DatabaseSnapshotService>();
            }

            builder.Services.AddSingleton(new HNMO.Web.AdminPanel.Operations.AdminAuditSettings { IsDemo = isDemo });
            TestModeSpeedController.Default.ConfigureTestMode(isDemo);
            TestModeSpeedController.Default.AuditSink = entry =>
            {
                if (entry.Accepted)
                {
                    this._logger.Information("Test-mode speed audit ({Actor}): {Details}", entry.Actor, entry.Details);
                }
                else
                {
                    this._logger.Warning("Test-mode speed blocked ({Actor}): {Details}", entry.Actor, entry.Details);
                }

                HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.RecordExternal(new HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogEntry
                {
                    Id = $"test-speed-{Guid.NewGuid():N}",
                    TimestampUtc = entry.TimestampUtc,
                    Kind = HNMO.GameLogic.PlugIns.ActivityLog.ActivityKind.Administration,
                    Account = entry.Actor,
                    Details = $"{entry.Details} / {entry.DetailsVi}",
                });
            };
            builder.AddAdminPanel(includeMapApp: true);
            builder.Services.AddAdminMcp(builder.Configuration);
            builder.Services.AddSingleton<HNMO.Web.AdminPanel.Operations.AdminWriteSettings>(sp =>
            {
                var mcp = sp.GetRequiredService<HNMO.Web.AdminPanel.Mcp.AdminMcpOptions>();
                return new HNMO.Web.AdminPanel.Operations.AdminWriteSettings
                {
                    ReadOnly = mcp.ReadOnly,
                    MaxBulkSize = mcp.MaxBulkSize,
                    MaxPanelPluginConfigurationLength = mcp.MaxPanelPluginConfigurationLength,
                    AllowedPluginWrites = mcp.AllowedPluginWrites,
                    HostMode = HostMode,
                };
            });
        }

        builder.Services.AddSingleton(this._servers)
            .AddSingleton<IConfigurationChangePublisher, ConfigurationChangeHandler>()
            .AddSingleton<IConfigurationChangeListener, ConfigurationChangeListener>()
            .AddSingleton<ConfigurationChangeMediator>()
            .AddSingleton<IConfigurationChangeMediator>(s => s.GetRequiredService<ConfigurationChangeMediator>())
            .AddSingleton<IConfigurationChangeMediatorListener>(s => s.GetRequiredService<ConfigurationChangeMediator>())
            .AddSingleton(s => this.CreateIpResolver(s, args))
            .AddSingleton(this._gameServers)
            .AddSingleton(this._gameServers.Values)
            .AddSingleton(s =>
                this.DeterminePersistenceContextProviderAsync(
                    args,
                    s.GetService<ILoggerFactory>() ?? throw new InvalidOperationException($"{nameof(ILoggerFactory)} not registered."),
                    s.GetService<IConfigurationChangeListener>() ?? throw new InvalidOperationException($"{nameof(IConfigurationChangeListener)} not registered."),
                    s.GetService<IConfigurationChangePublisher>() ?? throw new InvalidOperationException($"{nameof(IConfigurationChangePublisher)} not registered."))
                    .WaitAndUnwrapException())
            .AddSingleton<IPersistenceContextProvider>(s => s.GetService<IMigratableDatabaseContextProvider>()!)
            .AddSingleton<Lazy<IPersistenceContextProvider>>(s => new(() => s.GetService<IMigratableDatabaseContextProvider>()!))
            .AddSingleton<ILoginNameCheck>(s => LoginRenameCommand.CreateRun(s.GetRequiredService<ILogger<LoginNameRun>>()))
            .AddSingleton<ILoginServer, LoginServer>()
            .AddSingleton<IGuildServer, GuildServer>()
            .AddSingleton<IFriendServer, FriendServer>()
            .AddDiscordIntegration(builder.Configuration.GetSection(DiscordSettings.SectionName), () => ServerTimeZone)
            .AddSingleton<ChatServer>()
            .AddSingleton<IChatServer>(s => s.GetService<ChatServer>()!)
            .AddSingleton<ConnectServerFactory>()
            .AddSingleton<ConnectServerContainer>()
            .AddSingleton<IConnectServerInstanceManager>(provider => provider.GetService<ConnectServerContainer>()!)
            .AddSingleton<GameServerContainer>()
            .AddSingleton<IGameServerInstanceManager>(provider => provider.GetService<GameServerContainer>()!)
            .AddSingleton<IEventPublisher>(provider => provider.GetRequiredService<GameServerContainer>().EventPublisher)
            .AddScoped<IMapFactory, JavascriptMapFactory>()
            .AddCircuitConnectionState()
            .AddSingleton<SetupService>()
            .AddSingleton<IEnumerable<IConnectServer>>(provider => provider.GetService<ConnectServerContainer>() ?? throw new Exception($"{nameof(ConnectServerContainer)} not registered."))
            .AddSingleton<IRemoteConnectServerRegistry>(provider => new ContainerBackedConnectServerRegistry(provider.GetRequiredService<ConnectServerContainer>()))
            .AddSingleton<IGuildChangePublisher, GuildChangeToGameServerPublisher>()
            .AddSingleton<IFriendNotifier, FriendNotifierToGameServer>()
            .AddSingleton<PlugInManager>()
            .AddSingleton<IServerProvider, LocalServerProvider>()
            .AddSingleton<IServerRestartService>(s => new ServerRestartService(s.GetRequiredService<IHostApplicationLifetime>(), this._servers, this._logger))
            .AddSingleton<IHostLicenseProvider, HostLicenseProvider>()
            .AddSingleton<ServerIncidentTelemetry>(sp =>
            {
                var reporter = new ServerIncidentTelemetry(sp.GetService<IConfiguration>(), autoReportSettingProvider: ServerIncidentTelemetry.HostSwitch());
                ServerIncidentTelemetry.ConfigureDefault(reporter);
                return reporter;
            })
            .AddHostedService(sp => sp.GetRequiredService<ServerIncidentTelemetry>())
            .AddSingleton<HNMO.Interfaces.LiveReload.ILiveConfigReloadService, HNMO.GameLogic.LiveReload.LiveConfigReloadService>()
            .AddHostedService<HNMO.Interfaces.ItemTraceFlushService>() // first, so it stops last (after the game servers' saves)
            .AddHostedService<HostBlockHostedService>();

        if (!isDemo && PersistenceContextProvider.ResolveConnectionString() is { Length: > 0 } databaseConnection)
        {
            builder.Services.AddSingleton<IFinalAccountDeletion>(provider => new PostgresFinalAccountDeletion(
                ConnectionConfigurator.SharedDatabaseConnectionString(databaseConnection, ConnectionConfigurator.HostSetsPoolSize<EntityDataContext>()),
                provider.GetRequiredService<ILogger<PostgresFinalAccountDeletion>>(),
                () => ConnectionConfigurator.SharedDatabaseConnectionString(
                    PersistenceContextProvider.ResolveConnectionString() ?? databaseConnection,
                    ConnectionConfigurator.HostSetsPoolSize<EntityDataContext>())));
        }

        RegisterDemoAwareHostedServices(builder.Services, isDemo, StartupDevPreset.IsEnabled(args));

        builder.Services
            .AddHostedService<AdvertisedAddressRefreshService>()
            .AddHostedService<LanDiscoveryResponder>()
            .AddHostedService<ItemTraceScanService>()
            .AddHostedService<ActivityLogRetentionService>()
            .AddHostedService<SharedSettingsFollower>()
            .AddHostedService(provider => new HNMO.Web.AdminPanel.API.WebsiteHallOfFameService(
                provider.GetRequiredService<IDictionary<int, IGameServer>>(),
                provider.GetRequiredService<IPersistenceContextProvider>(),
                () => ServerTimeZone,
                provider.GetRequiredService<ILogger<HNMO.Web.AdminPanel.API.WebsiteHallOfFameService>>()))
            .AddSingleton<IDatabasePasswordUpdater, PostgresPasswordUpdater>()
            .AddSingleton<IPacketCaptureService>(CreatePacketCaptureService)
            .AddSingleton<ICollection<PlugInConfiguration>>(this.PlugInConfigurationsFactory)
            .AddTransient<ReferenceHandler, ByDataSourceReferenceHandler>(provider =>
            {
                var persistenceContextProvider = provider.GetService<IPersistenceContextProvider>();
                var dataSource = this.GetOrCreateReferenceHandlerDataSource(
                    provider.GetService<ILogger<GameConfigurationDataSource>>()!,
                    persistenceContextProvider!);
                using var configurationContext = persistenceContextProvider!.CreateNewConfigurationContext();
                var configId = configurationContext.GetDefaultGameConfigurationIdAsync(default).AsTask().WaitAndUnwrapException();
                if (configId is { } gameConfigurationId)
                {
                    dataSource.GetOwnerAsync(gameConfigurationId).AsTask().WaitAndUnwrapException();
                }
                else
                {
                    // The database doesn't contain a game configuration yet. It's created later,
                    // e.g. through the admin panel. The data source is then loaded again,
                    // see OnDatabaseInitializedAsync.
                    this._logger.Debug("No game configuration found in the database, so the data source is not loaded yet.");
                }

                var referenceHandler = new ByDataSourceReferenceHandler(dataSource);
                return referenceHandler;
            })
            .AddSingleton<IDataSource<GameConfiguration>>(provider => HostMode == HnmoHostMode.Shared
                ? ActivatorUtilities.CreateInstance<SharedHostGameConfigurationSource>(provider)
                : ActivatorUtilities.CreateInstance<GameConfigurationDataSource>(provider));

        RegisterHostedServerContainers(builder.Services)
            .AddNetworkObservation()
            .AddControllers().AddApplicationPart(typeof(ServerController).Assembly);

        this.AddActorControlEndpoint(builder.Services);

        var host = builder.Build();

        // The bot is listed with the other servers, e.g. in the admin panel.
        this._servers.Add(host.Services.GetRequiredService<DiscordIntegration>());

        // NpgsqlLoggingConfiguration.InitializeLogging(host.Services.GetRequiredService<ILoggerFactory>())
        this._logger.Information("Host created");

        if (addAdminPanel)
        {
            host.UseAdminMcpProtection();
            host.ConfigureAdminPanel();
            host.MapAdminMcp();
        }

        // When the server is started with an uninitialized database, the plugin configurations
        // are not available yet. They're created during the data initialization, so we have to
        // load them afterwards. The subscribers are invoked one after another in the order of
        // their registration, so we subscribe before the host is started (and with it, the
        // server containers) to get the plugins ready before the servers are restarted.
        host.Services.GetRequiredService<SetupService>().DatabaseInitialized += async () =>
        {
            await this.DiscardReferenceHandlerDataSourceAsync().ConfigureAwait(false);
            await OnDatabaseInitializedAsync(host.Services, this._logger).ConfigureAwait(false);
        };

        await this.StopStartingAdminHostAsync().ConfigureAwait(false);

        host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(() =>
        {
            try
            {
                this._exitCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        });

        // Load SystemConfiguration before hosted services start so ChatServer and GameServer observe the
        // configured IP resolver during host.StartAsync() (when not overridden by CLI args or RESOLVE_IP).
        _ = host.Services.GetRequiredService<IPersistenceContextProvider>();
        if (!StartupDevPreset.IsEnabled(args)
            && _systemConfiguration is { }
            && host.Services.GetService<IIpAddressResolver>() is ConfigurableIpResolver resolver)
        {
            resolver.Configure(_systemConfiguration.IpResolver, _systemConfiguration.IpResolverParameter);
        }

        this._logger.Information("Starting host...");
        var stopwatch = new Stopwatch();
        stopwatch.Start();

        await host.StartAsync().ConfigureAwait(false);
        stopwatch.Stop();
        this._logger.Information("Host started, elapsed time: {elapsed}", stopwatch.Elapsed);
        this._logger.Information("Admin Panel bound to urls: {urls}", string.Join("; ", host.Urls));
        return host;
    }

    private GameConfigurationDataSource? _referenceHandlerDataSource;
    private readonly object _referenceHandlerDataSourceLock = new();

    private GameConfigurationDataSource GetOrCreateReferenceHandlerDataSource(
        ILogger<GameConfigurationDataSource> logger,
        IPersistenceContextProvider persistenceContextProvider)
    {
        lock (this._referenceHandlerDataSourceLock)
        {
            return this._referenceHandlerDataSource ??= new GameConfigurationDataSource(logger, persistenceContextProvider);
        }
    }

    private async ValueTask DiscardReferenceHandlerDataSourceAsync()
    {
        GameConfigurationDataSource? existing;
        lock (this._referenceHandlerDataSourceLock)
        {
            existing = this._referenceHandlerDataSource;
            this._referenceHandlerDataSource = null;
        }

        if (existing is not null)
        {
            try
            {
                await existing.ForceDiscardChangesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.Error(ex, "Error when discarding the reference handler game configuration after database initialization.");
            }
        }
    }

    private sealed class ServerRestartService(IHostApplicationLifetime lifetime, IList<IManageableServer> servers, Serilog.ILogger logger) : IServerRestartService
    {
        public bool IsSupported => true;

        public async Task RequestRestartAsync(CancellationToken cancellationToken = default)
        {
            var snapshot = servers.ToArray();
            logger.Information("Server restart requested; shutting down {Count} server(s)...", snapshot.Length);
            foreach (var server in snapshot)
            {
                try
                {
                    await server.ShutdownAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "Error shutting down server {Server} during restart; continuing shutdown.", server);
                }
            }

            Environment.ExitCode = HostSettingsStore.RestartExitCode;
            lifetime.StopApplication();
        }
    }

    /// <summary>
    /// Registers background Hub/licence hosted services when not running in <c>-demo</c> mode (and skips the weekly
    /// Hub reporter when the dev preset is enabled).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="isDemo">Whether the server is running with <c>-demo</c>.</param>
    /// <param name="devPresetEnabled">Whether the development preset is enabled.</param>
    internal static void RegisterDemoAwareHostedServices(IServiceCollection services, bool isDemo, bool devPresetEnabled)
    {
        if (!isDemo)
        {
            services.AddHostedService<LicencePickupService>();
            services.AddHostedService<RemoteAdminWorker>();
        }

        if (!devPresetEnabled && !isDemo)
        {
            services.AddHostedService<DeveloperHubWeeklyService>();
            services.AddHostedService<HubStatisticsService>();
            services.AddHostedService<PublicServerListService>();
        }
    }

    internal sealed class HostLicenseProvider : IHostLicenseProvider
    {
        private readonly Func<byte[]?, DateOnly, PlayerLicense>? _licenseEvaluator;

        /// <summary>
        /// Initializes a new instance of the <see cref="HostLicenseProvider"/> class.
        /// </summary>
        public HostLicenseProvider()
            : this(null)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="HostLicenseProvider"/> class with a custom verifier for tests.
        /// </summary>
        /// <param name="licenseEvaluator">Optional custom license evaluator.</param>
        internal HostLicenseProvider(Func<byte[]?, DateOnly, PlayerLicense>? licenseEvaluator)
        {
            this._licenseEvaluator = licenseEvaluator;
        }

        public LicenseStatusInfo GetStatus(string? configuredPath)
        {
            var content = ReadOrInUse(configuredPath, out var isUnreadable);
            return this.Describe(content, content is not null || isUnreadable);
        }

        public LicenseStatusInfo Check(byte[] content) => this.Describe(content, true);

        public LicenseStatusInfo Apply(string? configuredPath)
        {
            var status = this.GetStatus(configuredPath);
            var bytes = ReadOrInUse(configuredPath, out var isUnreadable);
            if (isUnreadable)
            {
                // Held by another program: what is in use stays, and the file is read once it can be.
                return status;
            }

            DeveloperHub.LicenceFile = bytes is null ? null : System.Text.Encoding.UTF8.GetString(bytes);
            var enforced = LicensedPlayerLimit.ApplyLicence(bytes, DateTime.UtcNow);
            if (!status.IsValid || !LicensedPlayerLimit.HasVerifiedEntitlement)
            {
                status = status with { IsValid = false, MaximumPlayers = enforced, Licensee = null };
            }
            else if (enforced != status.MaximumPlayers)
            {
                status = status with { MaximumPlayers = enforced };
            }

            if (status.IsValid)
            {
                // A new licence ends the grace week (it was the reason for it).
                DeveloperHub.ClearGrace();
            }

            return status;
        }

        /// <summary>Reads this folder's licence; while another program holds the file, the licence in use stands for it.</summary>
        private static byte[]? ReadOrInUse(string? configuredPath, out bool isUnreadable)
            => FolderLicence.Read(FolderLicence.OldFiles(AppContext.BaseDirectory, configuredPath), out isUnreadable, TimeSpan.FromMilliseconds(20))
                ?? (isUnreadable && LicensedPlayerLimit.HasVerifiedEntitlement && DeveloperHub.LicenceFile is { Length: > 0 } inUse
                    ? System.Text.Encoding.UTF8.GetBytes(inUse)
                    : null);

        private LicenseStatusInfo Describe(byte[]? content, bool exists)
        {
            var contentText = content is null ? null : System.Text.Encoding.UTF8.GetString(content);
            var today = DeveloperHub.LicenceDay(contentText, DateTime.UtcNow);
            var legacyRetired = DeveloperHub.IsLegacyRetired(DeveloperHub.LicenceIdOf(contentText));
            var license = this._licenseEvaluator?.Invoke(content, today)
                ?? PlayerLicense.CheckWithEmbeddedKeys(
                    content,
                    PlayerLicense.MachineId,
                    today,
                    PlayerLicense.LegacyMachineId,
                    season: null,
                    legacyRetired: legacyRetired);

            // The folder's own licence after a reinstalled system; a file that is only being checked never starts these days.
            if (contentText is not null
                && string.Equals(contentText, DeveloperHub.LicenceFile, StringComparison.Ordinal)
                && LicensedPlayerLimit.KeepOnNewComputer(license, contentText, today, DateTime.UtcNow) is { IsOverdue: false } kept)
            {
                license = kept.License;
            }

            if (license.IsValid && contentText is not null && DeveloperHub.IsWithdrawn(contentText))
            {
                license = PlayerLicense.Default("The HNMO developer withdrew this licence: up to 10 players at once.");
            }

            var hasEntitlement = license.IsValid && (license.MaximumPlayers > LicensedPlayerLimit.DefaultMaximum || license.HasCommercialAddonEntitlement);
            return new LicenseStatusInfo(
                license.MaximumPlayers,
                license.Message,
                PlayerLicense.MachineId,
                string.Empty,
                exists,
                hasEntitlement,
                hasEntitlement ? license.Licensee : null,
                license.Expires,
                license.Seasons,
                license.Folders,
                license.Features,
                license.FeatureAddonOnly);
        }
    }

    private sealed class PostgresPasswordUpdater : IDatabasePasswordUpdater
    {
        public async Task UpdatePasswordAsync(HostSettings settings, string newPassword, CancellationToken cancellationToken = default)
        {
            var effectiveHost = Environment.GetEnvironmentVariable("DB_HOST")?.Trim() is { Length: > 0 } envHost
                ? envHost
                : settings.DatabaseHost;
            var effectiveUser = Environment.GetEnvironmentVariable("DB_ADMIN_USER")?.Trim() is { Length: > 0 } envUser
                ? envUser
                : settings.DatabaseUser;
            var effectivePassword = Environment.GetEnvironmentVariable("DB_ADMIN_PW") is { } envPassword
                && !string.IsNullOrWhiteSpace(envPassword)
                ? envPassword
                : settings.DatabasePassword;

            var portOffset = DeveloperFolderPortPlanner.ResolveRuntimePortOffset();
            if (portOffset == 0 && settings.PortOffset > 0)
            {
                portOffset = settings.PortOffset;
            }

            var builder = new Npgsql.NpgsqlConnectionStringBuilder
            {
                Host = HNMO.Persistence.EntityFramework.DatabaseConnectionStringHelper.DialedHost(effectiveHost),
                Port = DeveloperFolderPortPlanner.ApplyOffset(settings.DatabasePort, portOffset),
                Database = settings.DatabaseName,
                Username = effectiveUser,
                Password = effectivePassword,
                Timeout = 5,
            };

            await using var conn = new Npgsql.NpgsqlConnection(builder.ToString());
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            var safeUser = effectiveUser.Replace("\"", "\"\"", StringComparison.Ordinal);
            var safePassword = newPassword.Replace("'", "''", StringComparison.Ordinal);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"ALTER USER \"{safeUser}\" WITH PASSWORD '{safePassword}';";
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DB_ADMIN_PW")))
            {
                Environment.SetEnvironmentVariable("DB_ADMIN_PW", newPassword);
            }

            HNMO.Persistence.EntityFramework.ConnectionConfigurator.Reload();
        }
    }

    /// <summary>
    /// Adds the test actor control endpoint, but only when <c>HNMO_ACTOR_PORT</c> names a
    /// port; it binds loopback unless <c>HNMO_ACTOR_ADDRESS</c> says otherwise. It is
    /// unauthenticated development tooling and stays off by default, and it is registered after
    /// the server containers on purpose -
    /// hosted services are stopped in reverse order, so the actors are logged out (and their
    /// progress saved) before the game servers go down.
    /// </summary>
    /// <param name="services">The service collection.</param>
    private void AddActorControlEndpoint(IServiceCollection services)
    {
        if (ActorControlService.ConfiguredOptions is not { } actorOptions)
        {
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ActorControlService.PortVariableName)))
            {
                this._logger.Warning("{portVariable} is set, but it, {addressVariable} (this computer only) or {tokenVariable} (32 characters or more) is not valid; the actor control endpoint stays off.", ActorControlService.PortVariableName, ActorControlService.AddressVariableName, ActorControlService.TokenVariableName);
            }

            return;
        }

        this._logger.Information("Actor control endpoint enabled on {endPoint}", actorOptions.EndPoint);
        services
            .AddSingleton(actorOptions)
            .AddSingleton<IGameServerContextLocator>(_ => new GameServerContextLocator(this._gameServers))
            .AddSingleton<IActorFactory, ActorFactory>()
            .AddSingleton<IActorRegistry, ActorRegistry>()
            .AddSingleton<BotsController>()
            .AddSingleton<ActorProtocolHandler>()
            .AddHostedService<ActorControlService>();
    }

    private IIpAddressResolver CreateIpResolver(IServiceProvider serviceProvider, string[] args)
    {
        (IpResolverType IpResolver, string? IpResolverParameter)? settings = default;
        if (_systemConfiguration is not null)
        {
            settings = (_systemConfiguration.IpResolver, _systemConfiguration.IpResolverParameter);
        }

        return IpAddressResolverFactory.CreateIpResolver(args, settings, serviceProvider.GetService<ILoggerFactory>()!);
    }

    private ICollection<PlugInConfiguration> PlugInConfigurationsFactory(IServiceProvider serviceProvider)
    {
        var persistenceContextProvider = serviceProvider.GetService<IPersistenceContextProvider>() ?? throw new Exception($"{nameof(IPersistenceContextProvider)} not registered.");
        using var context = persistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);

        var configs = context.GetAsync<PlugInConfiguration>().AsTask().WaitAndUnwrapException().ToList();
        if (HostMode == HnmoHostMode.Shared)
        {
            // What is there belongs to the old copy of a world which has moved: it's used until the shared settings are
            // saved for the first time, but never changed.
            return configs;
        }

        var referenceHandler = new ByDataSourceReferenceHandler(
            this.GetOrCreateReferenceHandlerDataSource(serviceProvider.GetService<ILogger<GameConfigurationDataSource>>()!, persistenceContextProvider));

        // We check if we miss any plugin configurations in the database. If we do, we try to add them.
        var pluginManager = new PlugInManager(null, serviceProvider.GetService<ILoggerFactory>()!, serviceProvider, referenceHandler);
        pluginManager.DiscoverAndRegisterPlugIns();

        var typesWithCustomConfig = pluginManager.KnownPlugInTypes.Where(t => t.GetInterfaces().Contains(typeof(ISupportDefaultCustomConfiguration))).ToDictionary(t => t.GUID, t => t);

        using var notificationSuspension = context.SuspendChangeNotifications();
        MissingPlugInSettings.Fill(
            configs,
            typesWithCustomConfig,
            context,
            persistenceContextProvider,
            (type, config, gameConfig) => this.CreateDefaultPlugInConfiguration(type, config, gameConfig, referenceHandler));

        var typesWithMissingConfigs = pluginManager.KnownPlugInTypes.Where(t => configs.All(c => c.TypeId != t.GUID)).ToList();
        if (!typesWithMissingConfigs.Any())
        {
            return configs;
        }

        configs.AddRange(this.CreateMissingPlugInConfigurations(typesWithMissingConfigs, persistenceContextProvider, referenceHandler));
        _ = context.SaveChangesAsync().AsTask().WaitAndUnwrapException();
        return configs;
    }

    /// <summary>
    /// Lets go of everything which was read from the database before it was initialized anew, and applies the new plug-in configurations.
    /// </summary>
    /// <param name="services">The services of the program.</param>
    /// <param name="logger">The logger.</param>
    internal static async ValueTask OnDatabaseInitializedAsync(IServiceProvider services, Serilog.ILogger logger)
    {
        try
        {
            // The shared data source of the admin panel still has the entities of the dropped database. Without this,
            // saving a setting failed until the next restart. It's loaded again at the next access.
            if (services.GetService<IDataSource<GameConfiguration>>() is { } sharedDataSource)
            {
                await sharedDataSource.ForceDiscardChangesAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Error when discarding the previous game configuration after the database initialization.");
        }

        try
        {
            if (services.GetService<PlugInManager>() is not { } plugInManager
                || services.GetService<IPersistenceContextProvider>() is not { } persistenceContextProvider)
            {
                return;
            }

            var configurations = await LoadPlugInConfigurationsAsync(plugInManager, persistenceContextProvider).ConfigureAwait(false);
            plugInManager.ReadConfigurations(configurations);

            if (services.GetService<ICollection<PlugInConfiguration>>() is { } registeredConfigurations)
            {
                // The registered collection was created before the data initialization
                // and would keep the outdated (or empty) configurations otherwise.
                registeredConfigurations.Clear();
                configurations.ForEach(registeredConfigurations.Add);
            }

            logger.Information("Applied {count} plugin configurations after the database initialization.", configurations.Count);
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Error when applying the plugin configurations after the database initialization.");
        }
    }

    private static async ValueTask<List<PlugInConfiguration>> LoadPlugInConfigurationsAsync(PlugInManager plugInManager, IPersistenceContextProvider persistenceContextProvider)
    {
        if (plugInManager.CustomConfigReferenceHandler is ByDataSourceReferenceHandler referenceHandler)
        {
            // The data source of the reference handler was loaded (or not) before the data
            // initialization. Without reloading it, the references within the custom plugin
            // configurations would be resolved on the previous - now deleted - game configuration.
            var dataSource = referenceHandler.DataSource;
            await dataSource.ForceDiscardChangesAsync().ConfigureAwait(false);
            var gameConfiguration = await dataSource.GetOwnerAsync().ConfigureAwait(false);

            // The configurations of the data source are used, so that they stay alive
            // as long as the reference handler does.
            return gameConfiguration.PlugInConfigurations.ToList();
        }

        using var context = persistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        return (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
    }

    private IEnumerable<PlugInConfiguration> CreateMissingPlugInConfigurations(IEnumerable<Type> plugInTypes, IPersistenceContextProvider persistenceContextProvider, ReferenceHandler referenceHandler)
    {
        GameConfiguration? gameConfiguration;

        using (var context = persistenceContextProvider.CreateNewContext())
        {
            gameConfiguration = context.GetAsync<GameConfiguration>().AsTask().WaitAndUnwrapException().FirstOrDefault();
        }

        if (gameConfiguration is null)
        {
            // The database is not initialized yet - the plugin configurations are created
            // together with the game configuration.
            this._logger.Warning("No game configuration found in the database, so the missing plugin configurations can't be created yet.");
            yield break;
        }

        using var saveContext = persistenceContextProvider.CreateNewContext(gameConfiguration);
        saveContext.Attach(gameConfiguration);
        foreach (var plugInType in plugInTypes)
        {
            var plugInConfiguration = saveContext.CreateNew<PlugInConfiguration>();
            plugInConfiguration.TypeId = plugInType.GUID;
            plugInConfiguration.IsActive = !plugInType.IsAssignableTo(typeof(IDisabledByDefault));
            gameConfiguration.PlugInConfigurations.Add(plugInConfiguration);
            if (plugInType.GetInterfaces().Contains(typeof(ISupportDefaultCustomConfiguration)))
            {
                this.CreateDefaultPlugInConfiguration(plugInType, plugInConfiguration, gameConfiguration, referenceHandler);
            }

            this._logger.Information("Created missing plugin configuration for plugin type {plugInType}", plugInType);
            yield return plugInConfiguration;
        }

        using var notificationSuspension = saveContext.SuspendChangeNotifications();
        _ = saveContext.SaveChangesAsync().AsTask().WaitAndUnwrapException();
    }

    private void CreateDefaultPlugInConfiguration(Type plugInType, PlugInConfiguration plugInConfiguration, GameConfiguration? gameConfiguration, ReferenceHandler referenceHandler)
    {
        try
        {
            MissingPlugInSettings.SetDefault(plugInType, plugInConfiguration, gameConfiguration, referenceHandler);
        }
        catch (Exception ex)
        {
            this._logger.Warning(ex, "Could not create custom default configuration for plugin type {plugInType}", plugInType);
        }
    }

    private ushort DetermineUshort(string parameterName, string[] args, ushort defaultValue)
    {
        var parameter = args.FirstOrDefault(a => a.StartsWith($"-{parameterName}:", StringComparison.InvariantCultureIgnoreCase));
        if (parameter != null
            && int.TryParse(parameter.Substring(parameter.IndexOf(':') + 1), out int value)
            && value is >= 0 and <= ushort.MaxValue)
        {
            return (ushort)value;
        }

        return defaultValue;
    }

    private bool IsAdminPanelEnabled(string[] args) => this.IsFeatureEnabled("adminpanel", args);

    private bool IsFeatureEnabled(string featureName, string[] args)
    {
        var parameter = args.FirstOrDefault(a => a.StartsWith($"-{featureName}:", StringComparison.InvariantCultureIgnoreCase));
        if (parameter is null)
        {
            return true;
        }

        return parameter.Substring(parameter.IndexOf(':') + 1).StartsWith("enabled", StringComparison.InvariantCultureIgnoreCase);
    }

    private string GetVersionParameter(string[] args)
    {
        var parameter = args.FirstOrDefault(a => a.StartsWith("-version:", StringComparison.InvariantCultureIgnoreCase));
        if (parameter is null)
        {
            return HnmoSeasonInstance.IsClassic
                ? HNMO.Persistence.Initialization.Version097d.DataInitialization.Id
                : HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization.Id;
        }

        return parameter.Substring(parameter.IndexOf(':') + 1);
    }

    private async Task<IMigratableDatabaseContextProvider> DeterminePersistenceContextProviderAsync(string[] args, ILoggerFactory loggerFactory, IConfigurationChangeListener changeListener, IConfigurationChangePublisher changePublisher)
    {
        var version = this.GetVersionParameter(args);

        IMigratableDatabaseContextProvider contextProvider;
        if (args.Contains("-demo"))
        {
            var inMemoryProvider = new InMemoryPersistenceContextProvider();
            contextProvider = inMemoryProvider;

            // K3: the in-memory demo (the browser tests' server) has no admin users and no saved settings. Without a
            // settings file, its two seeded game masters are the host's game accounts, the /item command is on, and the
            // demo host's gifts are unbound so the tests can drop and open what they get. A settings file still wins.
            HostSettingsStore.DefaultsWhenMissing = static () => new HostSettings
            {
                HostGameAccounts = ["testgm", "testgm2"],
                GmItemChatCommandEnabled = true,
                GiftBoundByDefault = false,
            };
            await this.InitializeDataAsync(version, loggerFactory, contextProvider, ShouldCreateTestAccounts(args, Environment.GetEnvironmentVariable(TestAccountsEnvVar))).ConfigureAwait(false);

            // Only the demo database, and only when asked: the social browser test's own pair of accounts.
            if (version == HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization.Id
                && Environment.GetEnvironmentVariable("HNMO_SOCIAL_TEST_ACCOUNTS") == "1")
            {
                await HNMO.Persistence.Initialization.VersionSeasonSix.TestAccounts.TestAccountsInitialization
                    .SeedSocialPairAsync(inMemoryProvider).ConfigureAwait(false);
            }

            inMemoryProvider.ChangePublisher = changePublisher;

            _ = int.TryParse(Environment.GetEnvironmentVariable("HNMO_PORT_OFFSET"), out var portOffset);
            portOffset += HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Current);
            if (portOffset != 0)
            {
                await ShiftPortsAsync(contextProvider, portOffset).ConfigureAwait(false);
            }
        }
        else
        {
            if (HostMode != HnmoHostMode.Shared
                && HnmoSeasonInstance.Current == HnmoSeasonInstance.SeasonSix
                && HnmoSeasonInstance.IsSplitSeasonSixEnabled()
                && PersistenceContextProvider.ResolveConnectionString() is { Length: > 0 } realmConn)
            {
                var sharedConn = ConnectionConfigurator.SharedDatabaseConnectionString(
                    realmConn,
                    ConnectionConfigurator.HostSetsPoolSize<EntityDataContext>());

                // The migrator must not take a database for missing or empty while its data waits in a copy.
                if (SeasonDatabaseLogins.HasActiveProcessLoginOverride())
                {
                    await RecoverInterruptedRestoreAsync(realmConn, loggerFactory).ConfigureAwait(false);
                    var markerStatus = await SplitSeasonSixMigrator.TryReadMarkerStatusAsync(sharedConn).ConfigureAwait(false);
                    if (markerStatus is not null && !string.Equals(markerStatus, SplitSeasonSixMigrator.StatusCompleted, StringComparison.Ordinal))
                    {
                        throw new StartupCancelledException(
                            $"The Season 6.3 database split ledger state is '{markerStatus}'. Start via the launcher or run '--prepare-db' with the owner login first.");
                    }

                    this._logger.Information(
                        "Skipping inline Split Season 6.3 migration ({MigrationId}) under scoped season login (ledger status: {Status}).",
                        SplitSeasonSixMigrator.MigrationId,
                        markerStatus ?? "none");
                }
                else
                {
                    await RecoverInterruptedRestoreAsync(sharedConn, loggerFactory).ConfigureAwait(false);
                    await RecoverInterruptedRestoreAsync(realmConn, loggerFactory).ConfigureAwait(false);
                    var migrationResult = await SplitSeasonSixMigrator.MigrateIfNeededAsync(
                        new SplitSeasonSixMigrationOptions(
                            SourceConnectionString: sharedConn,
                            TargetConnectionString: realmConn,
                            SplitEnabled: true,
                            IsSeasonSixRealm: true,
                            CopyChatLog: true,
                            SaveDirectory: HnmoSaveFolder.Default.Directory,
                            Logger: loggerFactory.CreateLogger(typeof(SplitSeasonSixMigrator)))).ConfigureAwait(false);
                    if (migrationResult.Outcome == SplitMigrationOutcome.Migrated)
                    {
                        this._logger.Information(
                            "Split Season 6.3 migration ({MigrationId}) completed: {Tables} table(s), {Rows} row(s), state file copied: {StateCopied}.",
                            SplitSeasonSixMigrator.MigrationId,
                            migrationResult.TablesCopied,
                            migrationResult.RowsCopied,
                            migrationResult.StateFileCopied);
                    }
                    else
                    {
                        this._logger.Information(
                            "Split Season 6.3 migration ({MigrationId}): {Outcome} ({Detail}).",
                            SplitSeasonSixMigrator.MigrationId,
                            migrationResult.Outcome,
                            migrationResult.Detail);
                    }
                }
            }

            var reinit = args.Contains("-reinit", StringComparer.OrdinalIgnoreCase);
            var initWorld = args.Contains("--init-world", StringComparer.OrdinalIgnoreCase);
            contextProvider = await this.PrepareRepositoryProviderAsync(reinit, initWorld, version, loggerFactory, changeListener).ConfigureAwait(false);
            await this.MoveSeasonNinePortsAsync().ConfigureAwait(false);
            await this.UseSharedAccountsAsync(loggerFactory, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            await this.ShareNewTestAccountsAsync().ConfigureAwait(false);
            await this.RecoverSharedCoinsAsync(contextProvider).ConfigureAwait(false);
            await this.GiveMissedWelcomeCoinsAsync().ConfigureAwait(false);
        }

        await this.ReadSystemConfigurationAsync(contextProvider).ConfigureAwait(false);

        return contextProvider;
    }

    private static async Task ShiftPortsAsync(IPersistenceContextProvider contextProvider, int portOffset)
    {
        using var portContext = contextProvider.CreateNewConfigurationContext();
        foreach (var cs in await portContext.GetAsync<ConnectServerDefinition>().ConfigureAwait(false))
        {
            cs.ClientListenerPort += portOffset;
        }

        foreach (var gs in await portContext.GetAsync<GameServerDefinition>().ConfigureAwait(false))
        {
            foreach (var ep in gs.Endpoints)
            {
                ep.NetworkPort += portOffset;
            }
        }

        foreach (var ep in await portContext.GetAsync<HNMO.DataModel.Configuration.ChatServerEndpoint>().ConfigureAwait(false))
        {
            ep.NetworkPort += portOffset;
        }

        await portContext.SaveChangesAsync().ConfigureAwait(false);
        RuntimePortsShiftedInMemory = true;
    }

    /// <summary>Gets the name of this program's season in the log.</summary>
    private static string SeasonLabel => HostMode == HnmoHostMode.Shared
        ? "Shared Host"
        : HnmoSeasonInstance.Describe(HnmoSeasonInstance.Current).DisplayName;

    /// <summary>
    /// A login is checked in the shared database, so the test accounts which this start made in the season's own
    /// database have to be there as well. Only after this program made them, never for an existing database.
    /// </summary>
    private async Task ShareNewTestAccountsAsync()
    {
        if (!this._testAccountsAreNew
            || SharedAccountStore.Current is not PostgresSharedAccountStore { IsSeparateDatabase: true } sharedStore
            || PersistenceContextProvider.ResolveConnectionString() is not { Length: > 0 } connectionString)
        {
            return;
        }

        var added = await sharedStore.AddMissingAccountsAsync(connectionString, HNMO.Persistence.Initialization.Updates.TestAccountsCleanup.SeededLoginNames).ConfigureAwait(false);
        this._logger.Information("{Season}: {Count} test account(s) added to the shared accounts.", SeasonLabel, added);
    }

    /// <summary>
    /// A Season 9 or Arena program takes logins and coins from the shared (Season 6.3) database (owner's decisions,
    /// 2026-11-19 and 2026-11-20).
    /// </summary>
    private async Task UseSharedAccountsAsync(ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        if (PersistenceContextProvider.ResolveConnectionString() is not { Length: > 0 } connectionString)
        {
            return;
        }

        // A pool of its own, smaller than the game database's (DatabaseConnectionLimits; smaller still when PostgreSQL
        // runs with fewer connections), and the 60 s wait for a pool connection; a size or Timeout set by the host wins.
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(
            ConnectionConfigurator.SharedDatabaseConnectionString(connectionString, ConnectionConfigurator.HostSetsPoolSize<EntityDataContext>()));

        var initialShared = builder.ToString();
        string ResolveShared() => ConnectionConfigurator.SharedDatabaseConnectionString(
            PersistenceContextProvider.ResolveConnectionString() ?? connectionString,
            ConnectionConfigurator.HostSetsPoolSize<EntityDataContext>());

        // The website's login tickets, in the shared database: "Play" works for a server of either season.
        SharedLoginTicketStore.Current = new PostgresSharedLoginTicketStore(initialShared, ResolveShared);

        // The HNMO Arena's points and ratings, in the shared database: earned in the Arena, spent and shown at home.
        ArenaShared.Current = new PostgresArenaShared(initialShared, ResolveShared);

        // Season 6.3 owns the guilds Arena Guild War fights for: publish the authoritative account->guild snapshot at startup and periodically.
        if (!HnmoSeasonInstance.IsSecondary && HostMode != HnmoHostMode.Shared)
        {
            string ResolveSeasonSix() => PersistenceContextProvider.ResolveConnectionString() ?? connectionString;
            HNMO.GameLogic.PlugIns.Guilds.GuildsPlugIn.SyncArenaGuildMembers = () =>
                PostgresArenaShared.SyncGuildMembersFromSeasonSix(ResolveSeasonSix(), ArenaShared.Current!);
            try
            {
                var synced = HNMO.GameLogic.PlugIns.Guilds.GuildsPlugIn.SyncArenaGuildMembers();
                loggerFactory.CreateLogger<Program>().LogInformation("Arena guild snapshot synced from Season 6.3 ({Count} accounts).", synced);
            }
            catch (Exception ex)
            {
                loggerFactory.CreateLogger<Program>().LogWarning(ex, "Arena guild snapshot couldn't be synced at startup; the first guild tick will retry.");
            }
        }

        // The maintenance page asks every season's database before it calls a shared account empty.
        SeasonAccountContents.Current = new PostgresSeasonAccountContents(connectionString);

        // One player limit for the whole folder (owner, 2026-11-21): every program publishes its accounts there.
        LicensedPlayerLimit.StartSharing();
        if (HostMode is HnmoHostMode.Shared or HnmoHostMode.Realm || HnmoSeasonInstance.IsSplitSeasonSixEnabled())
        {
            SharedPlugInSettingsRegistry.Configure(new PostgresSharedPlugInSettingsStore(initialShared, ResolveShared));
        }

        var needsSharedStore = HostMode == HnmoHostMode.Shared || HnmoSeasonInstance.UsesSeparateSharedDatabase();
        if (!needsSharedStore)
        {
            // This program's own database is the shared one (Season 6.3 without a Shared Host).
            this._sharedCoinUpkeep ??= await SharedCoinUpkeep.StartAsync(initialShared, null, null, loggerFactory.CreateLogger<SharedCoinUpkeep>(), cancellationToken, ResolveShared).ConfigureAwait(false);
            return;
        }

        var isSeparateDatabase = HostMode != HnmoHostMode.Shared && HnmoSeasonInstance.UsesSeparateSharedDatabase();
        if (HostMode != HnmoHostMode.Shared && ConnectionConfigurator.RequiresPreparedTransactionsPreflight())
        {
            await ConnectionConfigurator.EnsurePreparedTransactionsSupportedAsync(
                initialShared,
                ConnectionConfigurator.DetectPreparedTransactionsAsync,
                loggerFactory.CreateLogger(typeof(ConnectionConfigurator)),
                cancellationToken).ConfigureAwait(false);
        }

        var sharedStore = new PostgresSharedAccountStore(initialShared, loggerFactory, isSeparateDatabase, ResolveShared);
        await sharedStore.EnsureSharedSchemaMigratedAsync(cancellationToken).ConfigureAwait(false);

        // Before the first coin change of this program: a season marks here that it runs.
        this._sharedCoinUpkeep ??= await SharedCoinUpkeep.StartAsync(
            initialShared,
            isSeparateDatabase ? SharedCoinRealm.Current : null,
            isSeparateDatabase ? connectionString : null,
            loggerFactory.CreateLogger<SharedCoinUpkeep>(),
            cancellationToken,
            ResolveShared,
            isSeparateDatabase ? () => PersistenceContextProvider.ResolveConnectionString() : null).ConfigureAwait(false);
        SharedAccountStore.Current = sharedStore;
        this._logger.Information("{Season}: accounts and coins are shared via database {Database}.", SeasonLabel, builder.Database);
    }

    /// <summary>
    /// Once after the update to 1.0.8: the player accounts made since 11 December 2026 which got no welcome coins get
    /// them now (i393). A failure never stops the server; the next start tries again.
    /// </summary>
    private async Task GiveMissedWelcomeCoinsAsync()
    {
        if (PersistenceContextProvider.ResolveConnectionString() is not { Length: > 0 } connectionString)
        {
            return;
        }

        if (!HNMO.GameLogic.CashShop.CashShopFeaturePlugIn.GivesNewCoins)
        {
            // They are given once: a start without coins mustn't use that up.
            this._logger.Information("New coins aren't given now, so missed welcome coins wait for a later start.");
            return;
        }

        if (HNMO.Web.AdminPanel.Services.WelcomeCoins.ReadOffer() is not { } offer)
        {
            this._logger.Warning("The host settings could not be read, so missed welcome coins wait for the next start.");
            return;
        }

        try
        {
            var given = await PostgresMissedWelcomeCoins.GiveOnceAsync(
                ConnectionConfigurator.SharedDatabaseConnectionString(connectionString, ConnectionConfigurator.HostSetsPoolSize<EntityDataContext>()),
                offer.Amount,
                offer.CoinType,
                HNMO.Web.AdminPanel.Services.WelcomeCoins.GrantedBy,
                HNMO.Web.AdminPanel.Services.WelcomeCoins.Reason,
                HNMO.Persistence.Initialization.Updates.TestAccountsCleanup.SeededLoginNames.Concat(TestAccountRegistry.List())).ConfigureAwait(false);
            if (given > 0)
            {
                this._logger.Information("{Count} accounts made since 11 December 2026 got the welcome coins they had missed ({Offer} each).", given, offer);
            }
        }
        catch (Exception ex)
        {
            this._logger.Warning(ex, "Missed welcome coins could not be given; the next start tries again.");
        }
    }

    private async Task RecoverSharedCoinsAsync(IPersistenceContextProvider contextProvider)
    {
        if (HostMode == HnmoHostMode.Shared
            || !HnmoSeasonInstance.UsesSeparateSharedDatabase()
            || SharedAccountStore.Current is not ICoordinatedSharedCoinStore coordinated)
        {
            return;
        }

        try
        {
            var gameConfiguration = await new GameConfigurationDataSource(
                Microsoft.Extensions.Logging.Abstractions.NullLogger<GameConfigurationDataSource>.Instance,
                contextProvider).GetOwnerAsync(Guid.Empty, default).ConfigureAwait(false);
            var report = await HNMO.GameLogic.Seasons.SharedCoinCoordinator.RecoverAsync(
                coordinated,
                () => contextProvider.CreateNewPlayerContext((HNMO.DataModel.Configuration.GameConfiguration)gameConfiguration),
                HNMO.Persistence.SharedCoinRealm.Current,
                logger: null).ConfigureAwait(false);
            if (report.Committed.Count > 0 || report.RolledBack.Count > 0 || report.KeptPendingLocalUnreadable.Count > 0)
            {
                this._logger.Information(
                    "Shared coin recovery ({Realm}): committed {Committed}, rolled back {RolledBack}, kept pending {Pending}.",
                    HNMO.Persistence.SharedCoinRealm.Current,
                    report.Committed.Count,
                    report.RolledBack.Count,
                    report.KeptPendingLocalUnreadable.Count);
            }
        }
        catch (Exception ex)
        {
            this._logger.Warning(ex, "Shared coin start-up recovery ({Realm}) encountered an error.", HNMO.Persistence.SharedCoinRealm.Current);
        }
    }

    /// <summary>
    /// A Season 9 or Arena program runs next to Season 6.3's, so its servers listen on other ports (Season 9 100 higher,
    /// the Arena 200: connect server 44506 or 44606 instead of 44406). Done once, on its database's first start: a port
    /// an administrator changed afterwards stays as set.
    /// </summary>
    private async Task MoveSeasonNinePortsAsync()
    {
        if (!HnmoSeasonInstance.IsSecondary || PersistenceContextProvider.ResolveConnectionString() is not { Length: > 0 } connectionString)
        {
            return;
        }

        // The configuration contexts may only read: the ports change with the database's own role, in one transaction.
        await using var connection = new Npgsql.NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        var offset = HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Current);
        var (shiftedConnectAndGame, shiftedChat) = await MoveSecondaryRealmPortsAsync(connection, offset).ConfigureAwait(false);
        if (shiftedConnectAndGame || shiftedChat > 0)
        {
            this._logger.Information(
                "{Season}: shifted secondary realm ports by {Offset} (connect/game shifted: {ShiftedConnectAndGame}, chat endpoints shifted: {ShiftedChat}, connect server {Port}).",
                SeasonLabel,
                offset,
                shiftedConnectAndGame,
                shiftedChat,
                DefaultConnectServerPort + offset);
        }
    }

    internal static async Task<(bool ShiftedConnectAndGame, int ShiftedChatEndpoints)> MoveSecondaryRealmPortsAsync(
        System.Data.Common.DbConnection connection,
        int offset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (offset == 0)
        {
            return (false, 0);
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT count(*) FROM config."ConnectServerDefinition" WHERE "ClientListenerPort" = @port;
            """;
        var connectPortParam = command.CreateParameter();
        connectPortParam.ParameterName = "port";
        connectPortParam.Value = DefaultConnectServerPort;
        command.Parameters.Add(connectPortParam);

        var shiftedConnectAndGame = Convert.ToInt64(
            await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture) > 0;

        command.Parameters.Clear();
        var offsetParam = command.CreateParameter();
        offsetParam.ParameterName = "offset";
        offsetParam.Value = offset;
        command.Parameters.Add(offsetParam);

        if (shiftedConnectAndGame)
        {
            command.CommandText = """
                UPDATE config."ConnectServerDefinition" SET "ClientListenerPort" = "ClientListenerPort" + @offset;
                UPDATE config."GameServerEndpoint" SET "NetworkPort" = "NetworkPort" + @offset;
                """;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var chatPortParam = command.CreateParameter();
        chatPortParam.ParameterName = "chatPort";
        chatPortParam.Value = DefaultChatServerPort;
        command.Parameters.Add(chatPortParam);
        command.CommandText = """
            UPDATE config."ChatServerEndpoint" SET "NetworkPort" = "NetworkPort" + @offset WHERE "NetworkPort" = @chatPort;
            """;
        var shiftedChat = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (shiftedConnectAndGame || shiftedChat > 0)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return (shiftedConnectAndGame, shiftedChat);
    }

    internal const int DatabaseCheckMaxAttempts = 5;

    internal static readonly TimeSpan[] DatabaseCheckRetryDelays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
    ];

    internal sealed record DatabaseInitializationDecision(
        bool DatabaseExists,
        bool ConfigurationExists,
        bool ShouldInitialize,
        bool DropDatabase);

    internal static string? TryGetDatabaseName(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        try
        {
            var database = new Npgsql.NpgsqlConnectionStringBuilder(connectionString).Database;
            return string.IsNullOrWhiteSpace(database) ? null : database;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    internal static string FormatDatabaseCheckFailureMessage(string season, string? databaseName, int maxAttempts, string? sqlState = null)
    {
        var dbPartEn = string.IsNullOrWhiteSpace(databaseName) ? string.Empty : $" (database '{databaseName}')";
        var dbPartVi = string.IsNullOrWhiteSpace(databaseName) ? string.Empty : $" (cơ sở dữ liệu '{databaseName}')";
        var codePart = string.IsNullOrWhiteSpace(sqlState) ? string.Empty : $" [SQLSTATE {sqlState}]";
        return $"Database check failed after {maxAttempts} attempts for realm '{season}'{dbPartEn}{codePart}. Startup aborted without dropping or seeding the database. / "
            + $"Kiểm tra cơ sở dữ liệu thất bại sau {maxAttempts} lần thử cho server '{season}'{dbPartVi}{codePart}. Đã dừng khởi động mà không xóa hay khởi tạo lại cơ sở dữ liệu.";
    }

    internal static async Task<DatabaseInitializationDecision> ResolveDatabaseInitializationDecisionAsync(
        Func<CancellationToken, Task<bool>> databaseExistsAsync,
        Func<CancellationToken, Task<bool>> configurationExistsAsync,
        Func<bool, bool, CancellationToken, Task<bool>> shouldDropDatabaseAsync,
        bool reinit,
        bool assumeExternallyProvisioned,
        string season,
        string? databaseName,
        Action<int, int, TimeSpan?, DatabaseCheckFailedException>? onAttemptFailed = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        int maxAttempts = DatabaseCheckMaxAttempts,
        IReadOnlyList<TimeSpan>? retryDelays = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        var delays = retryDelays ?? DatabaseCheckRetryDelays;
        var waitAsync = delayAsync ?? Task.Delay;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                var databaseExists = await databaseExistsAsync(cancellationToken).ConfigureAwait(false);
                var configurationExists = databaseExists && await configurationExistsAsync(cancellationToken).ConfigureAwait(false);
                var shouldInitialize = reinit || !databaseExists || !configurationExists;
                var dropDatabase = shouldInitialize
                    && await shouldDropDatabaseAsync(reinit, assumeExternallyProvisioned, cancellationToken).ConfigureAwait(false);
                return new DatabaseInitializationDecision(databaseExists, configurationExists, shouldInitialize, dropDatabase);
            }
            catch (DatabaseCheckFailedException ex)
            {
                var isFinalAttempt = attempt >= maxAttempts;
                TimeSpan? delay = isFinalAttempt || delays.Count == 0
                    ? null
                    : delays[Math.Min(attempt - 1, delays.Count - 1)];
                onAttemptFailed?.Invoke(attempt, maxAttempts, delay, ex);
                if (isFinalAttempt)
                {
                    throw new StartupCancelledException(
                        FormatDatabaseCheckFailureMessage(season, databaseName, maxAttempts, ex.SqlState));
                }

                await waitAsync(delay ?? TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new StartupCancelledException(FormatDatabaseCheckFailureMessage(season, databaseName, maxAttempts));
    }

    /// <summary>
    /// Returns whether this program must not start when the world data of Season 6.3 was moved into its own database.
    /// In the mode with one database per season the moved data is the right one. In the old mode the program would go on
    /// with the old rows.
    /// </summary>
    /// <param name="splitSeasonSix">Whether Season 6.3 has its own database.</param>
    /// <returns><see langword="true"/>, if the start must stop on moved data.</returns>
    internal static bool MustNotStartOnMovedWorldData(bool splitSeasonSix) => !splitSeasonSix;

    /// <summary>
    /// Stops the start when a newer version already moved the world data out of the shared database, or when that can't
    /// be read after the usual retries.
    /// </summary>
    /// <param name="isMovedAsync">Reads whether the data was moved.</param>
    /// <param name="season">The season of this program.</param>
    /// <param name="databaseName">The name of the database, for the message.</param>
    /// <param name="delayAsync">Waits between two attempts (tests).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    internal static async Task ThrowIfWorldDataMovedAsync(
        Func<CancellationToken, Task<bool>> isMovedAsync,
        string season,
        string? databaseName,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (await isMovedAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new StartupCancelledException(NewerDataText.Both, HostSettingsStore.NewerDataExitCode);
                }

                return;
            }
            catch (DatabaseCheckFailedException ex)
            {
                if (attempt >= DatabaseCheckMaxAttempts)
                {
                    throw new StartupCancelledException(FormatDatabaseCheckFailureMessage(season, databaseName, DatabaseCheckMaxAttempts, ex.SqlState));
                }

                await (delayAsync ?? Task.Delay)(DatabaseCheckRetryDelays[attempt - 1], cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal static async Task<DatabaseInitializationDecision> PrepareDatabaseInitializationAsync(
        Func<CancellationToken, Task<bool>> databaseExistsAsync,
        Func<CancellationToken, Task<bool>> configurationExistsAsync,
        Func<bool, bool, CancellationToken, Task<bool>> shouldDropDatabaseAsync,
        Func<bool, Task<IDisposable>> reCreateDatabaseAsync,
        Func<Task> initializeDataAsync,
        bool reinit,
        bool assumeExternallyProvisioned,
        string season,
        string? databaseName,
        Action<DatabaseInitializationDecision>? onBeforeInitialize = null,
        Action<int, int, TimeSpan?, DatabaseCheckFailedException>? onAttemptFailed = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        int maxAttempts = DatabaseCheckMaxAttempts,
        IReadOnlyList<TimeSpan>? retryDelays = null,
        CancellationToken cancellationToken = default)
    {
        var decision = await ResolveDatabaseInitializationDecisionAsync(
            databaseExistsAsync,
            configurationExistsAsync,
            shouldDropDatabaseAsync,
            reinit,
            assumeExternallyProvisioned,
            season,
            databaseName,
            onAttemptFailed,
            delayAsync,
            maxAttempts,
            retryDelays,
            cancellationToken).ConfigureAwait(false);

        if (decision.ShouldInitialize)
        {
            onBeforeInitialize?.Invoke(decision);
            using var update = await reCreateDatabaseAsync(decision.DropDatabase).ConfigureAwait(false);
            await initializeDataAsync().ConfigureAwait(false);
        }

        return decision;
    }

    /// <summary>
    /// Decides whether the world of a season with its own database is built at this start.
    /// </summary>
    /// <param name="state">The state of the database.</param>
    /// <param name="reinit">Whether the host asked with <c>-reinit</c> to delete everything.</param>
    /// <param name="initWorld">Whether <c>--init-world</c> was passed.</param>
    /// <returns><see langword="true"/>, if it's built. An interrupted build goes on without being asked: its mark shows that it was asked for.</returns>
    internal static bool ShouldBuildRealmWorld(RealmWorldState state, bool reinit, bool initWorld)
        => reinit
            || state == RealmWorldState.Interrupted
            || (initWorld && state is RealmWorldState.Missing or RealmWorldState.Empty or RealmWorldState.NotBuilt);

    /// <summary>Puts the data of an interrupted snapshot restore back, with the usual retries while PostgreSQL isn't reachable yet.</summary>
    /// <param name="connectionString">The connection string of the database.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <returns>The task.</returns>
    internal static Task RecoverInterruptedRestoreAsync(
        string connectionString,
        ILoggerFactory loggerFactory,
        Func<string, ILoggerFactory, CancellationToken, Task>? recoverOnceAsync = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
        => ThrowIfWorldDataMovedAsync(
            async token =>
            {
                await (recoverOnceAsync is not null
                    ? recoverOnceAsync(connectionString, loggerFactory, token)
                    : RecoverInterruptedRestoreOnceAsync(connectionString, loggerFactory, token)).ConfigureAwait(false);
                return false;
            },
            HnmoSeasonInstance.Current,
            TryGetDatabaseName(connectionString),
            delayAsync: delayAsync);

    private static async Task RecoverInterruptedRestoreOnceAsync(string connectionString, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        try
        {
            await PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync(
                connectionString,
                loggerFactory.CreateLogger(typeof(PostgresBootstrap)),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Npgsql.NpgsqlException ex)
        {
            throw new DatabaseCheckFailedException("Could not check for an interrupted snapshot restore.", ex, ex.SqlState);
        }
    }

    /// <summary>
    /// Reads the state of the season's own database, and deletes it when it's nothing but an interrupted first start.
    /// </summary>
    /// <returns>The state which was read.</returns>
    /// <exception cref="StartupCancelledException">The state can't be read, or the database must not be changed.</exception>
    private async Task<RealmWorldState> PrepareRealmWorldAsync(string connectionString, bool reinit, bool assumeExternallyProvisioned, string? databaseName)
    {
        try
        {
            var state = await RealmWorldProbe.InspectAsync(connectionString).ConfigureAwait(false);
            if (reinit)
            {
                return state;
            }

            switch (state)
            {
                case RealmWorldState.Unclear:
                    throw new StartupCancelledException(
                        $"The database '{databaseName}' holds players or unknown tables, but no finished game world. HNMO changed nothing. Restore a backup of this season, then start it again. / "
                        + $"Cơ sở dữ liệu '{databaseName}' có dữ liệu người chơi hoặc bảng lạ nhưng chưa có thế giới game hoàn chỉnh. HNMO không thay đổi gì. Hãy khôi phục bản sao lưu của mùa này rồi bật lại.");
                case RealmWorldState.Interrupted when assumeExternallyProvisioned:
                    throw new StartupCancelledException(
                        $"The first start of the database '{databaseName}' was interrupted, and HNMO may not delete an externally managed database. Create it again empty, then start with '--init-world'. / "
                        + $"Lần khởi động đầu tiên của cơ sở dữ liệu '{databaseName}' bị gián đoạn, và HNMO không được xóa cơ sở dữ liệu do bên ngoài quản lý. Hãy tạo lại cơ sở dữ liệu trống rồi khởi động với '--init-world'.");
                case RealmWorldState.Interrupted:
                    this._logger.Warning("The first start of database {Database} was interrupted before its game world was finished. There are no players in it, so it's built again from the beginning.", databaseName);
                    await RealmWorldBuild.DropInterruptedAsync(connectionString).ConfigureAwait(false);
                    break;
                case RealmWorldState.Finished:
                    // Left over when the program ended between the last row and the removal of the mark.
                    await RealmWorldBuild.ClearMarkAsync(connectionString).ConfigureAwait(false);
                    break;
            }

            return state;
        }
        catch (Npgsql.NpgsqlException ex)
        {
            this._logger.Error(ex, "The state of database {Database} couldn't be read or repaired; nothing is initialized.", databaseName);
            throw new StartupCancelledException(FormatDatabaseCheckFailureMessage(HnmoSeasonInstance.Current, databaseName, 1, ex.SqlState));
        }
    }

    private async Task<IMigratableDatabaseContextProvider> PrepareRepositoryProviderAsync(bool reinit, bool explicitInitWorld, string version, ILoggerFactory loggerFactory, IConfigurationChangeListener changeListener)
    {
        var contextProvider = new PersistenceContextProvider(loggerFactory, changeListener);
        contextProvider.EnableHnmoRowPersistence();
        var resolvedConnectionString = PersistenceContextProvider.ResolveConnectionString();
        if (resolvedConnectionString is { } dbConn && !string.IsNullOrWhiteSpace(dbConn))
        {
            PostgresDbLogRetentionStore.RegisterExporter(dbConn);
            HNMO.Interfaces.ItemTraceScan.Configure(new PostgresItemTraceScanner(dbConn));
            HNMO.Interfaces.ItemTraceRegistry.OnWriteProblem = (message, exception) => this._logger.Warning(exception, message);
            var batchSink = new ChatLogBatchSink(entry =>
                PostgresDbLogRetentionStore.AppendChatLine(
                    dbConn,
                    entry.TimeUtc,
                    entry.ServerId,
                    entry.MapName,
                    entry.Sender,
                    entry.AccountId,
                    (int)entry.Kind,
                    entry.Receiver,
                    entry.Text));
            this._chatLogBatchSink = batchSink;
            HNMO.GameLogic.PlugIns.Chat.ChatLog.PersistentSink = entry => batchSink.Enqueue(entry);
        }

        if (HostMode == HnmoHostMode.Shared)
        {
            this._logger.Information("Standalone shared host mode: applying schema migrations without world seeding.");
            if (resolvedConnectionString is { Length: > 0 } sharedConn)
            {
                await MigrateSharedHostDatabaseAsync(
                    sharedConn,
                    SeasonDatabaseLogins.HasActiveProcessLoginOverride(),
                    loggerFactory).ConfigureAwait(false);
                var primary = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.GetPrimarySeason() ?? HnmoSeasonInstance.SeasonSix;
                if (await SharedSettingsTransfer.TakeOverFromPrimarySeasonAsync(sharedConn, primary).ConfigureAwait(false) is > 0 and var taken)
                {
                    this._logger.Information("Took over {Count} settings of the whole server from {Season}.", taken, primary);
                }

                SharedPlugInSettingsRegistry.Configure(new PostgresSharedPlugInSettingsStore(sharedConn));
            }

            return contextProvider;
        }

        // The database can be provisioned externally (e.g. by a Kubernetes operator,
        // infrastructure-as-code, or a managed cloud database), where the connecting role is
        // typically not permitted to create or drop databases. Enabling
        // Database:AssumeExternallyProvisioned keeps the existing database and only builds its
        // schema via migrations, instead of dropping and recreating it. The default (false)
        // preserves the original drop-and-recreate behaviour; an explicit -reinit always recreates.
        //
        // The packaged folder's launcher creates the database empty before the server starts: it is kept and
        // filled, not dropped. Similarly, a shared hnmo DB initialized only by Season 9 / Arena (migrations
        // & accounts exist, GameConfiguration does not) must be populated without dropping existing accounts.
        // Check failures are retried with bounded backoff and abort startup without dropping or seeding.
        var assumeExternallyProvisioned = !reinit
            && this._configuration.GetValue<bool>("Database:AssumeExternallyProvisioned");
        var databaseName = TryGetDatabaseName(resolvedConnectionString);

        // An interrupted snapshot restore is recovered before anything decides that the database is missing or empty. Then the
        // moved data is refused, before anything is written. A database server which isn't reachable yet is retried.
        if (!string.IsNullOrWhiteSpace(resolvedConnectionString))
        {
            await ThrowIfWorldDataMovedAsync(
                async token =>
                {
                    await RecoverInterruptedRestoreOnceAsync(resolvedConnectionString, loggerFactory, token).ConfigureAwait(false);
                    return MustNotStartOnMovedWorldData(HnmoSeasonInstance.IsSplitSeasonSixEnabled())
                        && await WorldDataMoveGuard.IsMovedAsync(resolvedConnectionString, token).ConfigureAwait(false);
                },
                HnmoSeasonInstance.Current,
                databaseName).ConfigureAwait(false);
        }

        var realmConnectionString = HostMode == HnmoHostMode.Realm && !string.IsNullOrWhiteSpace(resolvedConnectionString) ? resolvedConnectionString : null;
        var createTestAccounts = ShouldCreateTestAccounts([], Environment.GetEnvironmentVariable(TestAccountsEnvVar));
        void LogAttemptFailed(int attempt, int maxAttempts, TimeSpan? delay, DatabaseCheckFailedException ex)
        {
            var sqlState = ex.SqlState ?? "none";
            var failureType = ex.InnerException?.GetType().Name ?? ex.GetType().Name;
            if (delay is { } retryDelay)
            {
                this._logger.Warning(
                    "Database initialization check failed (attempt {Attempt}/{MaxAttempts}) for realm {Realm} (database {Database}, SQLSTATE {SqlState}, error {ErrorType}): {Message} Retrying in {DelaySeconds:0.#}s.",
                    attempt,
                    maxAttempts,
                    HnmoSeasonInstance.Current,
                    databaseName ?? "unknown",
                    sqlState,
                    failureType,
                    ex.Message,
                    retryDelay.TotalSeconds);
            }
            else
            {
                this._logger.Error(
                    "Database initialization check failed (attempt {Attempt}/{MaxAttempts}) for realm {Realm} (database {Database}, SQLSTATE {SqlState}, error {ErrorType}): {Message} Aborting startup without dropping or seeding.",
                    attempt,
                    maxAttempts,
                    HnmoSeasonInstance.Current,
                    databaseName ?? "unknown",
                    sqlState,
                    failureType,
                    ex.Message);
            }
        }

        void LogBeforeInitialize(DatabaseInitializationDecision initDecision) => this._logger.Information(assumeExternallyProvisioned
            ? "Building the schema on the externally-provisioned database (no drop/create)..."
            : initDecision.DropDatabase
                ? "The database is getting (re-)initialized..."
                : initDecision.DatabaseExists
                    ? "Populating game configuration on the existing shared database (keeping existing accounts)..."
                    : "Building the schema on the empty existing database (no drop/create)...");

        async Task<bool> InitializeWhenNeededAsync()
        {
            var explicitInit = reinit || explicitInitWorld;
            var isInterrupted = false;
            if (realmConnectionString is not null)
            {
                var state = await PrepareRealmWorldAsync(realmConnectionString, reinit, assumeExternallyProvisioned, databaseName).ConfigureAwait(false);
                isInterrupted = state == RealmWorldState.Interrupted && !reinit;
                explicitInit = ShouldBuildRealmWorld(state, reinit, explicitInitWorld);
            }

            var decision = await ResolveDatabaseInitializationDecisionAsync(
                contextProvider.DatabaseExistsAsync,
                contextProvider.ConfigurationExistsAsync,
                contextProvider.ShouldDropDatabaseForInitializationAsync,
                reinit,
                assumeExternallyProvisioned,
                HnmoSeasonInstance.Current,
                databaseName,
                onAttemptFailed: LogAttemptFailed).ConfigureAwait(false);
            if (isInterrupted)
            {
                // It's gone already. This way, no old copy of a snapshot restore takes its place.
                decision = decision with { DropDatabase = true };
            }

            var seedStatus = decision.ConfigurationExists
                ? WorldDatabaseSeedStatus.Seeded
                : decision.DatabaseExists
                    ? WorldDatabaseSeedStatus.Empty
                    : await contextProvider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false)
                        ? WorldDatabaseSeedStatus.Empty
                        : WorldDatabaseSeedStatus.DatabaseMissing;
            var gateAction = EvaluateRealmStartGate(seedStatus, explicitInit, HostMode);
            if (gateAction == RealmStartGateAction.Refuse && seedStatus == WorldDatabaseSeedStatus.Empty)
            {
                using var probeContext = contextProvider.CreateNewContext();
                var recovery = await DataUpdateService.CheckEmptySchemaRecoveryAsync(probeContext).ConfigureAwait(false);
                if (recovery.ShouldResumeInitialSeeding)
                {
                    this._logger.Warning("{Reason}", recovery.ReasonEn);
                    gateAction = RealmStartGateAction.Initialize;
                }
            }

            if (gateAction == RealmStartGateAction.Refuse)
            {
                throw new StartupCancelledException(
                    $"Standalone realm mode refused to start because the world database status is '{seedStatus}'. " +
                    "Pass '-reinit' or '--init-world' to initialize the realm database explicitly.");
            }

            if (gateAction != RealmStartGateAction.Initialize)
            {
                return false;
            }

            LogBeforeInitialize(decision);
            using var update = await contextProvider.ReCreateDatabaseAsync(decision.DropDatabase).ConfigureAwait(false);
            if (realmConnectionString is not null && !await RealmWorldBuild.MarkAsync(realmConnectionString).ConfigureAwait(false))
            {
                this._logger.Warning("The database user may not mark database {Database}. If this first start is interrupted, HNMO can't repair it on its own.", databaseName);
            }

            await this.InitializeDataAsync(version, loggerFactory, contextProvider, createTestAccounts).ConfigureAwait(false);
            this._testAccountsAreNew = createTestAccounts;
            if (PersistenceContextProvider.ResolveConnectionString() is { } initConnString)
            {
                await PostgresBootstrap.EnsureSharedSchemaAsync(initConnString, loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
                await HNMO.Interfaces.ItemTraceRegistry.LoadAdminMadeFlagsAsync().ConfigureAwait(false);
            }

            if (realmConnectionString is not null)
            {
                await RealmWorldBuild.ClearMarkAsync(realmConnectionString).ConfigureAwait(false);
            }

            this._logger.Information("...initialization finished.");
            return true;
        }

        var isInitialized = false;
        if (realmConnectionString is null)
        {
            isInitialized = await InitializeWhenNeededAsync().ConfigureAwait(false);
        }
        else
        {
            // Two programs of the same season never build at once; the second one then finds the finished world.
            await RealmWorldBuild.WithLockAsync(
                realmConnectionString,
                async () => isInitialized = await InitializeWhenNeededAsync().ConfigureAwait(false)).ConfigureAwait(false);
        }

        if (isInitialized)
        {
            // The data initialization installs the configuration updates itself.
            return contextProvider;
        }

        if (!await contextProvider.IsDatabaseUpToDateAsync().ConfigureAwait(false))
        {
            if (SeasonDatabaseLogins.HasActiveProcessLoginOverride())
            {
                throw new StartupCancelledException(
                    "The database schema must be updated by the owner login before starting with a scoped season database login. Start via the launcher or run '--prepare-db' first.");
            }

            if (await ShouldUpdateAutomaticallyAsync(contextProvider).ConfigureAwait(false))
            {
                Console.WriteLine("The database schema needs to be updated before the server can be started. Updating...");
                await contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
                Console.WriteLine("The database schema has been successfully updated.");
            }
            else
            {
                Console.WriteLine("The database schema needs to be updated before the server can be started. Apply update? (y/n)");
                var key = Console.ReadLine()?.ToLowerInvariant();
                if (key == "y")
                {
                    await contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
                    Console.WriteLine("The database schema has been successfully updated.");
                }
                else
                {
                    throw new StartupCancelledException("Cancelled the schema update process, can't start the server.");
                }
            }
        }

        await this.ApplyMandatoryConfigurationUpdatesAsync(contextProvider, loggerFactory).ConfigureAwait(false);
        if (PersistenceContextProvider.ResolveConnectionString() is { } connString)
        {
            await PostgresBootstrap.EnsureSharedSchemaAsync(connString, loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
            await HNMO.Interfaces.ItemTraceRegistry.LoadAdminMadeFlagsAsync().ConfigureAwait(false); // the trace tables exist now
            await this.BringSharedSettingsBackAsync(connString, loggerFactory).ConfigureAwait(false);
            await HuntingRangeZeroToSixMigration.EnsureAppliedAsync(
                connString,
                HnmoSeasonInstance.Current,
                AppContext.BaseDirectory,
                loggerFactory.CreateLogger(typeof(HuntingRangeZeroToSixMigration))).ConfigureAwait(false);
        }

        return contextProvider;
    }

    /// <summary>
    /// Without a Shared Host, the settings which the host changed on its panel go into the seasons before one reads them:
    /// after a move of the world data which failed, and after a way back while Season 6.3 was off.
    /// </summary>
    private async Task BringSharedSettingsBackAsync(string connectionString, ILoggerFactory loggerFactory)
    {
        if (HostMode != HnmoHostMode.AllInOne || HnmoSeasonInstance.IsSplitSeasonSixEnabled())
        {
            return;
        }

        if (SeasonDatabaseLogins.HasActiveProcessLoginOverride()
            && !string.Equals(HnmoSeasonInstance.Current, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            await SharedSettingsTransfer.BringBackAsync(
                ConnectionConfigurator.SharedDatabaseConnectionString(connectionString, hostSetsPoolSize: true),
                loggerFactory.CreateLogger(typeof(SharedSettingsTransfer))).ConfigureAwait(false);
        }
        catch (Npgsql.NpgsqlException ex)
        {
            this._logger.Warning(ex, "The settings which were changed on the shared admin panel couldn't be read; the next start tries it again.");
        }
    }

    /// <summary>
    /// Applies the pending mandatory configuration updates of an existing database, in the same way as the schema update:
    /// automatically under the same condition, otherwise after asking the user. The game servers may require their data,
    /// and the owner might not apply them on the admin panel before the servers are started.
    /// </summary>
    /// <param name="contextProvider">The context provider of the server.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <exception cref="StartupCancelledException">The user declined the updates.</exception>
    private async Task ApplyMandatoryConfigurationUpdatesAsync(PersistenceContextProvider contextProvider, ILoggerFactory loggerFactory)
    {
        if (!await contextProvider.ConfigurationExistsAsync().ConfigureAwait(false))
        {
            // Without data, there is nothing to update; the data initialization installs the updates itself.
            return;
        }

        // The changes are not published: nothing listens to them yet, and the change listener
        // would require the context provider which is created right now.
        var updateContextProvider = new PersistenceContextProvider(loggerFactory, null);
        using (var probeContext = updateContextProvider.CreateNewContext())
        {
            var recovery = await DataUpdateService.CheckEmptySchemaRecoveryAsync(probeContext).ConfigureAwait(false);
            if (recovery.ShouldResumeInitialSeeding)
            {
                this._logger.Warning(
                    "Empty-Schema Auto-Recovery triggered before updates: {Reason} Skipping mandatory updates on unseeded schema instead of failing with 'No data installed'.",
                    recovery.ReasonEn);
                return;
            }
        }

        var plugInManager = await CreateUpdatePlugInManagerAsync(updateContextProvider, loggerFactory).ConfigureAwait(false);
        var updateService = new DataUpdateService(updateContextProvider, plugInManager);
        var updates = await updateService.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        if (updates.Count == 0)
        {
            return;
        }

        Console.WriteLine("The following mandatory configuration updates need to be applied before the server can be started:");
        foreach (var update in updates)
        {
            Console.WriteLine($"  - {update.Name}");
        }

        if (await ShouldUpdateAutomaticallyAsync(contextProvider).ConfigureAwait(false))
        {
            Console.WriteLine("Updating...");
        }
        else
        {
            Console.WriteLine("Apply updates? (y/n)");
            var key = Console.ReadLine()?.ToLowerInvariant();
            if (key != "y")
            {
                throw new StartupCancelledException("Cancelled the configuration update process, can't start the server.");
            }
        }

        HNMO.Persistence.Initialization.Updates.TestAccountsCleanup.HostLoginNames = await LoadHostAdminLoginNamesAsync().ConfigureAwait(false);
        HNMO.Persistence.Initialization.Updates.TestAccountsCleanup.AuditWriterAsync =
            entries => RecordTestAccountCleanupAuditAsync(entries, this._logger);
        try
        {
            await updateService.ApplyUpdatesAsync(updates, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);
        }
        finally
        {
            HNMO.Persistence.Initialization.Updates.TestAccountsCleanup.AuditWriterAsync = null;
            HNMO.Persistence.Initialization.Updates.TestAccountsCleanup.HostLoginNames = null;
        }

        if (updateService.BlockedUpdates.Count > 0)
        {
            Console.WriteLine("These configuration updates were NOT applied, nothing was changed and they stay pending; resolve what is listed and restart:");
            foreach (var blocked in updateService.BlockedUpdates)
            {
                Console.WriteLine($"  - {blocked.UpdateName}: {blocked.Report}");
            }

            Console.WriteLine("Only the updates which were not blocked have been applied; the blocked ones listed above are still pending.");
        }
        else
        {
            Console.WriteLine("The mandatory configuration updates have been applied.");
        }
    }

    private async Task ReadSystemConfigurationAsync(IPersistenceContextProvider persistenceContextProvider)
    {
        try
        {
            using var context = persistenceContextProvider.CreateNewTypedContext(typeof(SystemConfiguration), false);
            var config = (await context.GetAsync<SystemConfiguration>().ConfigureAwait(false)).FirstOrDefault();
            if (config != null)
            {
                _systemConfiguration = config;
            }
        }
        catch (Exception ex) when (HostMode == HnmoHostMode.Shared)
        {
            this._logger.Warning(ex, "Shared host mode: skipping SystemConfiguration load because no world configuration is seeded.");
        }

        ServerTimeZone = ResolveUnifiedServerTimeZone();
    }

    internal const string TestAccountsEnvVar = "HNMO_TEST_ACCOUNTS";

    internal static bool ShouldCreateTestAccounts(string[] args, string? envValue) =>
        args.Contains("-demo") || string.Equals(envValue, "1", StringComparison.Ordinal);

    internal static async Task RecordTestAccountCleanupAuditAsync(
        IReadOnlyList<HNMO.Persistence.Initialization.Updates.TestAccountsCleanup.DeletedSeededAccount> entries,
        Serilog.ILogger? logger = null,
        HNMO.Persistence.EntityFramework.AdminAuth.AdminPanelContext? explicitAdminContext = null)
    {
        if (entries.Count == 0)
        {
            return;
        }

        foreach (var entry in entries)
        {
            logger?.Warning(
                "Admin audit: removed default-password test account {LoginName} ({CharacterCount} characters).",
                entry.LoginName,
                entry.CharacterCount);
        }

        try
        {
            if (explicitAdminContext is null && PersistenceContextProvider.ResolveConnectionString() is null)
            {
                return;
            }

            await using var ownedContext = explicitAdminContext is null
                ? new HNMO.Persistence.EntityFramework.AdminAuth.AdminPanelContext()
                : null;
            var adminContext = explicitAdminContext ?? ownedContext!;
            var now = DateTime.UtcNow;
            foreach (var entry in entries)
            {
                adminContext.AdminAuditEntries.Add(new HNMO.Persistence.AdminAuth.AdminAuditEntry
                {
                    Id = Guid.NewGuid(),
                    StartedAt = now,
                    CompletedAt = now,
                    PrincipalId = "system",
                    PrincipalName = "System",
                    Frontend = "Startup",
                    Operation = "TestAccountCleanup",
                    ArgumentsJson = System.Text.Json.JsonSerializer.Serialize(new { loginName = entry.LoginName, characterCount = entry.CharacterCount }),
                    ResultJson = """{"deleted":true}""",
                    Outcome = "Succeeded",
                });
            }

            await adminContext.SaveChangesAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "Could not write test account cleanup entries to AdminAuditEntry.");
        }
    }

    /// <summary>
    /// Registers the container hosted services exactly once.
    /// In <see cref="HnmoHostMode.Shared"/> mode, only <see cref="ConnectServerContainer"/> is registered.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The updated service collection.</returns>
    internal static IServiceCollection RegisterHostedServerContainers(IServiceCollection services)
        => RegisterHostedServerContainers(
            services,
            HostMode,
            Environment.GetEnvironmentVariable(GameServerContainer.SharedHostUrlEnvVar),
            Environment.GetEnvironmentVariable(GameServerContainer.HostSetupTokenEnvVar));

    /// <summary>
    /// Validates that when <paramref name="mode"/> is <see cref="HnmoHostMode.Realm"/> and <paramref name="sharedHostUrl"/>
    /// is configured, both the URL (absolute HTTP/HTTPS URI) and <c>HNMO_HOST_SETUP_TOKEN</c> are present and valid.
    /// Fails closed so a realm never drops its own ConnectServer while failing to register with the Shared Host.
    /// </summary>
    /// <param name="mode">The active host mode.</param>
    /// <param name="sharedHostUrl">Optional loopback Shared Host URL (<c>HNMO_SHARED_HOST_URL</c>).</param>
    /// <param name="hostSetupToken">Optional host setup token (<c>HNMO_HOST_SETUP_TOKEN</c>).</param>
    internal static void ValidateRealmSharedHostConfiguration(HnmoHostMode mode, string? sharedHostUrl, string? hostSetupToken)
    {
        if (mode != HnmoHostMode.Realm || string.IsNullOrWhiteSpace(sharedHostUrl))
        {
            return;
        }

        var trimmedUrl = sharedHostUrl.Trim();
        if (!Uri.TryCreate(trimmedUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                $"Invalid {GameServerContainer.SharedHostUrlEnvVar}='{trimmedUrl}' in Realm mode. Expected an absolute http:// or https:// URL.");
        }

        if (string.IsNullOrWhiteSpace(hostSetupToken) || hostSetupToken.Any(char.IsControl))
        {
            throw new InvalidOperationException(
                $"{GameServerContainer.SharedHostUrlEnvVar} is set in Realm mode, but {GameServerContainer.HostSetupTokenEnvVar} is missing, empty, or invalid. Refusing to start without a valid Shared Host token.");
        }
    }

    /// <summary>
    /// Registers the container hosted services for the specified <paramref name="mode"/>.
    /// In <see cref="HnmoHostMode.Shared"/> mode, only <see cref="ConnectServerContainer"/> is registered.
    /// In <see cref="HnmoHostMode.Realm"/> mode with <paramref name="sharedHostUrl"/> configured, validates
    /// <paramref name="hostSetupToken"/> and omits <see cref="ConnectServerContainer"/> so the realm does not collide
    /// with the Shared Host's ConnectServer listener port.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="mode">The active host mode.</param>
    /// <param name="sharedHostUrl">Optional loopback Shared Host URL (<c>HNMO_SHARED_HOST_URL</c>).</param>
    /// <param name="hostSetupToken">Optional host setup token (<c>HNMO_HOST_SETUP_TOKEN</c>).</param>
    /// <returns>The updated service collection.</returns>
    internal static IServiceCollection RegisterHostedServerContainers(IServiceCollection services, HnmoHostMode mode, string? sharedHostUrl = null, string? hostSetupToken = null)
    {
        if (mode == HnmoHostMode.Shared)
        {
            return services
                .AddHostedService(provider => provider.GetRequiredService<ConnectServerContainer>());
        }

        ValidateRealmSharedHostConfiguration(mode, sharedHostUrl, hostSetupToken);

        services
            .AddHostedService<ChatServerContainer>()
            .AddHostedService(provider => provider.GetRequiredService<GameServerContainer>());
        if (!(mode == HnmoHostMode.Realm && !string.IsNullOrWhiteSpace(sharedHostUrl)))
        {
            services.AddHostedService(provider => provider.GetRequiredService<ConnectServerContainer>());
        }

        return services;
    }

    internal sealed class ContainerBackedConnectServerRegistry(ConnectServerContainer container) : IRemoteConnectServerRegistry
    {
        public ConnectServerRegisterResponse Register(ConnectServerRegisterRequest request)
        {
            var targets = container.ResolveRegistries(request.Realm, request.ClientKey);
            if (targets.Count == 0
                && HostMode == HnmoHostMode.Shared
                && container.EnsureSharedHostListenerAsync(
                    request.Realm,
                    request.ClientKey,
                    HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))).GetAwaiter().GetResult())
            {
                targets = container.ResolveRegistries(request.Realm, request.ClientKey);
            }

            if (targets.Count == 0)
            {
                throw new InvalidOperationException(
                    $"No active ConnectServer listener matches realm '{request.Realm ?? "(any)"}' and client '{request.ClientKey ?? "(any)"}'.");
            }

            ConnectServerRegisterResponse? first = null;
            foreach (var target in targets)
            {
                first ??= target.Register(request);
            }

            return first!;
        }

        public bool Heartbeat(ConnectServerHeartbeatRequest request)
        {
            var targets = container.ResolveRegistries(request.Realm, request.ClientKey);
            var updated = false;
            foreach (var target in targets)
            {
                updated |= target.Heartbeat(request);
            }

            return updated;
        }

        public bool Unregister(ConnectServerUnregisterRequest request)
        {
            var targets = container.ResolveRegistries(request.Realm, request.ClientKey);
            var removed = false;
            foreach (var target in targets)
            {
                removed |= target.Unregister(request);
            }

            return removed;
        }
    }

    private static async Task<IReadOnlySet<string>?> LoadHostAdminLoginNamesAsync()
    {
        try
        {
            if (PersistenceContextProvider.ResolveConnectionString() is null)
            {
                return null;
            }

            await using var adminContext = new HNMO.Persistence.EntityFramework.AdminAuth.AdminPanelContext();
            var names = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .ToListAsync(adminContext.AdminUsers.Select(u => u.LoginName))
                .ConfigureAwait(false);
            return names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task InitializeDataAsync(string version, ILoggerFactory loggerFactory, IPersistenceContextProvider contextProvider, bool createTestAccounts)
    {
        var serviceContainer = new ServiceContainer();
        serviceContainer.AddService(typeof(ILoggerFactory), loggerFactory);
        serviceContainer.AddService(typeof(IPersistenceContextProvider), contextProvider);

        // The data doesn't exist yet, so this one is not kept for the start: that one is created with the services of the host.
        var referenceHandler = new ByDataSourceReferenceHandler(
            new GameConfigurationDataSource(loggerFactory.CreateLogger<GameConfigurationDataSource>(), contextProvider));

        var plugInManager = new PlugInManager(null, loggerFactory, serviceContainer, referenceHandler);
        plugInManager.DiscoverAndRegisterPlugInsOf<IDataInitializationPlugIn>();
        var initialization = plugInManager.GetStrategy<IDataInitializationPlugIn>(version) ?? throw new Exception("Data initialization plugin not found");
        await initialization.CreateInitialDataAsync(3, createTestAccounts).ConfigureAwait(false);
    }

    private async Task PrepareDatabaseOnlyAsync(string[] args)
    {
        using var loggerFactory = LoggerFactory.Create(_ => { });
        if (!ConnectionConfigurator.IsInitialized)
        {
            await new ConfigFileDatabaseConnectionStringProvider().InitializeAsync(default).ConfigureAwait(false);
        }

        if (!IsDemoMode(args))
        {
            var poolLogger = loggerFactory.CreateLogger(typeof(ConnectionConfigurator).FullName!);
            await ConnectionConfigurator.DetectServerConnectionsAsync(poolLogger).ConfigureAwait(false);
        }

        try
        {
            await this.DeterminePersistenceContextProviderAsync(
                args,
                loggerFactory,
                new PrepareNoOpChangeListener(),
                IConfigurationChangePublisher.None).ConfigureAwait(false);

            if (HostMode != HnmoHostMode.Shared
                && HnmoSeasonInstance.UsesSeparateSharedDatabase()
                && PersistenceContextProvider.ResolveConnectionString() is { Length: > 0 } connString)
            {
                var sharedConn = ConnectionConfigurator.SharedDatabaseConnectionString(
                    connString,
                    ConnectionConfigurator.HostSetsPoolSize<HNMO.Persistence.EntityFramework.EntityDataContext>());
                await PostgresBootstrap.EnsureSharedSchemaAsync(sharedConn, loggerFactory.CreateLogger(typeof(PostgresBootstrap))).ConfigureAwait(false);
            }
        }
        finally
        {
            if (Interlocked.Exchange(ref this._sharedCoinUpkeep, null) is { } sharedCoinUpkeep)
            {
                await sharedCoinUpkeep.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    internal static async Task MigrateSharedHostDatabaseAsync(
        string sharedConn,
        bool hasProcessLoginOverride,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken = default,
        Func<string, ILoggerFactory, CancellationToken, Task>? recoverOnceAsync = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        var bootstrapLogger = loggerFactory.CreateLogger(typeof(PostgresBootstrap));
        // Wait for PostgreSQL and recover any interrupted snapshot swap before either path opens the DB.
        await RecoverInterruptedRestoreAsync(sharedConn, loggerFactory, recoverOnceAsync, delayAsync).ConfigureAwait(false);
        if (hasProcessLoginOverride)
        {
            await using (var dataContext = new EntityDataContext())
            {
                if ((await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetPendingMigrationsAsync(dataContext.Database, cancellationToken).ConfigureAwait(false)).Any())
                {
                    throw new StartupCancelledException(
                        "The database schema must be updated by the owner login before starting with a scoped season database login. Start via the launcher or run '--prepare-db' first.");
                }
            }

            await using (var adminContext = new HNMO.Persistence.EntityFramework.AdminAuth.AdminPanelContext())
            {
                if ((await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetPendingMigrationsAsync(adminContext.Database, cancellationToken).ConfigureAwait(false)).Any())
                {
                    throw new StartupCancelledException(
                        "The admin database schema must be updated by the owner login before starting with a scoped season database login. Start via the launcher or run '--prepare-db' first.");
                }

                await HNMO.Persistence.EntityFramework.AdminAuth.AdminRbacMigration.EnsureReadyAndMigratedAsync(adminContext, cancellationToken).ConfigureAwait(false);
            }

            await PostgresBootstrap.EnsureSharedSchemaAsync(sharedConn, bootstrapLogger, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Hold the migration advisory lock across EF Core migrations, RBAC setup, and shared schema bootstrap
        // so Shared Host never races with PostgresSharedAccountStore.EnsureSharedSchemaMigratedAsync (pg_namespace 23505).
        await PostgresBootstrap.WithDatabaseBootstrapLockAsync(
            sharedConn,
            async conn =>
            {
                await using (var dataContext = new EntityDataContext())
                {
                    if ((await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetPendingMigrationsAsync(dataContext.Database, cancellationToken).ConfigureAwait(false)).Any())
                    {
                        await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.MigrateAsync(dataContext.Database, cancellationToken).ConfigureAwait(false);
                    }
                }

                await using (var adminContext = new HNMO.Persistence.EntityFramework.AdminAuth.AdminPanelContext())
                {
                    if ((await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetPendingMigrationsAsync(adminContext.Database, cancellationToken).ConfigureAwait(false)).Any())
                    {
                        await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.MigrateAsync(adminContext.Database, cancellationToken).ConfigureAwait(false);
                    }

                    await HNMO.Persistence.EntityFramework.AdminAuth.AdminRbacMigration.EnsureReadyAndMigratedAsync(adminContext, cancellationToken).ConfigureAwait(false);
                }

                await PostgresBootstrap.EnsureSharedSchemaUnlockedAsync(conn, sharedConn, bootstrapLogger, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private sealed class PrepareNoOpChangeListener : HNMO.Persistence.EntityFramework.IConfigurationChangeListener
    {
        public ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration, object? parent)
            => ValueTask.CompletedTask;

        public ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation)
            => ValueTask.CompletedTask;

        public ValueTask ConfigurationRemovedAsync(Type type, Guid id, object? parent, Microsoft.EntityFrameworkCore.Metadata.INavigationBase? parentCollectionNavigation)
            => ValueTask.CompletedTask;
    }
}
