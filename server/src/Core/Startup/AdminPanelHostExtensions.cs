// <copyright file="AdminPanelHostExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Collections.Concurrent;
using System.Net;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.AccountWatch;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.Dismantle;
using HNMO.GameLogic.EventBag;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Parties;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

/// <summary>
/// Opt-in <see cref="HostExtensions"/> implementation that embeds <c>HNMO.Core.Web.AdminPanel</c>
/// in the same <see cref="WebApplication"/> host as the realm servers.
/// </summary>
public class AdminPanelHostExtensions : HostExtensions
{
    /// <summary>The anonymous health probe endpoint mapped alongside the Admin Panel.</summary>
    public const string HealthEndpointPath = "/healthz";

    /// <summary>The command-line flag that opts <see cref="Program.Main"/> into the embedded Admin Panel.</summary>
    public const string CommandLineFlag = "--with-admin-panel";

    private readonly string? _listenUrl;
    private readonly int? _basePort;
    private readonly Action<IServiceCollection>? _configureOverrides;

    /// <summary>Initializes a new instance of the <see cref="AdminPanelHostExtensions"/> class.</summary>
    /// <param name="listenUrl">Optional explicit Kestrel URL (for example, <c>http://127.0.0.1:0</c> for an ephemeral port).</param>
    /// <param name="basePort">Optional base port; when <paramref name="listenUrl"/> is unset and this is positive, binds <c>basePort + realm.AdminPortOffset</c> on loopback.</param>
    /// <param name="configureOverrides">Optional callback invoked before <c>AddAdminPanel</c> so callers can override services such as <c>IAdminAuditRepository</c> or <c>ILoggedInAccountService</c>.</param>
    public AdminPanelHostExtensions(
        string? listenUrl = null,
        int? basePort = null,
        Action<IServiceCollection>? configureOverrides = null)
    {
        this._listenUrl = listenUrl;
        this._basePort = basePort;
        this._configureOverrides = configureOverrides;
    }

    /// <summary>Resolves the loopback bind port for a realm when an explicit base port is configured.</summary>
    /// <param name="basePort">The configured base port.</param>
    /// <param name="realm">The realm profile supplying <see cref="RealmProfile.AdminPortOffset"/>.</param>
    /// <returns>The resolved port number, or <c>null</c> if <paramref name="basePort"/> is not positive.</returns>
    public static int? ResolveAdminPort(int basePort, RealmProfile realm)
    {
        ArgumentNullException.ThrowIfNull(realm);
        return basePort > 0 ? basePort + realm.AdminPortOffset : null;
    }

    /// <inheritdoc />
    public override IHostApplicationBuilder? CreateBuilder(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        if (!string.IsNullOrWhiteSpace(this._listenUrl))
        {
            builder.WebHost.UseUrls(this._listenUrl);
        }

        return builder;
    }

    /// <inheritdoc />
    public override IHost BuildHost(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder is WebApplicationBuilder webBuilder ? webBuilder.Build() : base.BuildHost(builder);
    }

    /// <inheritdoc />
    public override void AddServicesAfterContainers(
        IServiceCollection services,
        IConfiguration configuration,
        RealmProfile realm,
        StartupOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(realm);

        // Overrides run before AddAdminPanel because AddAdminPanel registers defaults with TryAddSingleton.
        this._configureOverrides?.Invoke(services);
        services.TryAddSingleton(new AdminPanelRealmContext(realm.Season));
        RegisterLiveRealmServices(services);
        services.AddAdminPanel(configuration);

        if (string.IsNullOrWhiteSpace(this._listenUrl) && string.IsNullOrWhiteSpace(configuration["ASPNETCORE_URLS"]))
        {
            var configuredBasePort = this._basePort ?? configuration.GetValue<int>("AdminPanel:BasePort");
            if (ResolveAdminPort(configuredBasePort, realm) is { } port)
            {
                services.Configure<KestrelServerOptions>(kestrel => kestrel.Listen(IPAddress.Loopback, port));
            }
        }
    }

    /// <inheritdoc />
    public override void ConfigureHost(IHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host is WebApplication app)
        {
            app.MapAdminPanel();
            app.MapGet(HealthEndpointPath, () => Results.Ok(new { status = "ok" })).AllowAnonymous();
        }
    }

    private static void RegisterLiveRealmServices(IServiceCollection services)
    {
        static GameContext? FindFirstGameContext(IServiceProvider sp)
        {
            var servers = sp.GetService<ConcurrentDictionary<int, IGameServer>>();
            return servers?.OrderBy(x => x.Key).Select(x => (x.Value as HNMO.GameServer.GameServer)?.Context as GameContext).FirstOrDefault(c => c is not null);
        }

        services.TryAddSingleton<GameContext>(sp => FindFirstGameContext(sp)!);
        services.TryAddSingleton<IReadOnlyList<GameContext>>(sp =>
        {
            var servers = sp.GetService<ConcurrentDictionary<int, IGameServer>>();
            return servers is null
                ? []
                : servers.OrderBy(x => x.Key)
                    .Select(x => (x.Value as HNMO.GameServer.GameServer)?.Context as GameContext)
                    .Where(c => c is not null)
                    .Cast<GameContext>()
                    .ToList();
        });
        services.TryAddSingleton<EngagementPlugIn>(sp => FindFirstGameContext(sp) is { } ctx ? EngagementPlugIn.Find(ctx)! : null!);
        services.TryAddSingleton<ItemAuctionService>(sp => FindFirstGameContext(sp) is { } ctx ? ItemAuctionService.ForContext(ctx)! : null!);
        services.TryAddSingleton<IReadOnlyCollection<ItemDefinition>>(sp => FindFirstGameContext(sp) is { } ctx ? ctx.Configuration.Items.ToList() : []);
        services.TryAddSingleton<EscrowContractsPlugIn>(sp => FindFirstGameContext(sp) is { } ctx ? EscrowContractsPlugIn.Find(ctx)! : null!);
        services.TryAddSingleton<ActivityLogAdminService>(sp => FindFirstGameContext(sp)?.ActivityLogAdmin!);
        services.TryAddSingleton<ActivityLogArchiveCleanupState>();
        services.TryAddSingleton<CustomModuleBundleManager>(sp => FindFirstGameContext(sp)?.CustomModules!);
        services.TryAddSingleton<LiveEventViewService>();
        services.TryAddSingleton<HostRestartTracker>();
        services.TryAddSingleton<BotStoreService>();
        services.TryAddSingleton<DismantleService>(sp => new DismantleService(botStoreService: sp.GetService<BotStoreService>()));
        services.TryAddSingleton<AccountWatchService>();
        services.TryAddSingleton<EventBagService>();
        services.TryAddSingleton(sp =>
        {
            var voice = new PartyVoiceRelayService();
            var eventBag = sp.GetRequiredService<EventBagService>();
            var servers = sp.GetService<ConcurrentDictionary<int, IGameServer>>();
            if (servers is not null)
            {
                foreach (var entry in servers.OrderBy(x => x.Key))
                {
                    if ((entry.Value as HNMO.GameServer.GameServer)?.Context is GameContext ctx)
                    {
                        if (PartyVoiceRelayService.ForContext(ctx) is null)
                        {
                            PartyVoiceRelayService.ConfigureForContext(ctx, voice);
                        }

                        if (EventBagService.ForContext(ctx) is null)
                        {
                            EventBagService.ConfigureForContext(ctx, eventBag);
                        }

                        CastleSiegeSkillSwitch.ConfigurePersistence(ctx, FileHnmoStateStore.Instance);
                    }
                }
            }

            return voice;
        });
    }
}
