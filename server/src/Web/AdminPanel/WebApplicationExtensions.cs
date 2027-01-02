// <copyright file="WebApplicationExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel;

using System.Globalization;
using System.IO;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Network.Analyzer;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Initialization.Captions;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Telemetry;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.AdminPanel.Services.BotAccounts;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

/// <summary>
/// Extensions for the <see cref="WebApplicationBuilder"/>.
/// </summary>
public static class WebApplicationExtensions
{
    /// <summary>
    /// Adds the map application to the web app.
    /// When using the DaprService, call the BuildAndConfigure-Method with the parameter to add Blazor.
    /// </summary>
    /// <param name="builder">The web application builder which should be configured.</param>
    /// <param name="includeMapApp">If set to <c>true</c>, the map app is included.</param>
    /// <returns>
    /// The web application builder.
    /// </returns>
    public static WebApplicationBuilder AddAdminPanel(this WebApplicationBuilder builder, bool includeMapApp = false)
    {
        // Ensure that DataInitialization plugins will get collected - for the setup functionality.
        _ = DataInitialization.Id;

        var services = builder.Services;
        builder.WebHost.ConfigureAdminPanelKestrel();
        services.ConfigureAdminPanelSecurityServices(builder.Configuration);

        services.AddLocalization()
            .Configure<RequestLocalizationOptions>(ConfigureRequestLocalization);
        services.AddRazorComponents()
            .AddInteractiveServerComponents(AdminPanelEdgeProtection.ConfigureCircuitOptions);

        if (includeMapApp)
        {
            AdminPanelEnvironment.IsHostingEmbedded = true;
            AdminPanelEnvironment.IsGrafanaAvailable = builder.Configuration.IsOtlpExportConfigured();
        }

        AdminPanelEnvironment.AreTestToolsAvailable = services.Any(d => d.ServiceType == typeof(Operations.AdminAuditSettings)
            && d.ImplementationInstance is Operations.AdminAuditSettings { IsDemo: true });
        TestModeSpeedController.Default.ConfigureTestMode(AdminPanelEnvironment.AreTestToolsAvailable);
        services.AddAdminPanelControllers();

        services.AddToasts();
        services.AddResponseCompression(options => options.EnableForHttps = true);

        services.AddMemoryCache();

        services.AddScoped<ModalService>();
        services.AddScoped<IModalService>(sp => sp.GetRequiredService<ModalService>());
        services.AddScoped<ILookupController, PersistentObjectsLookupController>();
        services.AddScoped<CreationPanelService>();
        services.AddScoped<AdminNavigationPreferences>();
        services.TryAddSingleton(_ => AdminUserUiPreferencesService.CreateDefault());
        services.TryAddSingleton(_ => HubCommunityLinksService.CreateDefault());
        services.TryAddSingleton(_ => EngagementAdminSettingsService.CreateDefault());
        services.TryAddSingleton(_ => CrossHostArenaOptInService.CreateDefault());
        services.TryAddSingleton(_ => CustomServerBrandingService.CreateDefault());
        services.TryAddSingleton<IPendingRestartCoordinator>(_ => new PendingRestartCoordinator());

        services.AddAdminPanelAuth(builder.Configuration);

        services.AddSingleton<IDataSource<GameConfiguration>, GameConfigurationDataSource>();
        services.AddSingleton<IDataSource<Account>, AccountDataSource>();
        services.AddSingleton<ConfigurationSearchIndexCache>();
        services.AddScoped<IAdminReadModel, AdminReadModel>();
        services.AddAdminReadOperations();
        services.AddSingleton(new AdminLogAccess { LocalFilesAvailable = includeMapApp });
        services.AddSingleton<SetupService>();
        services.TryAddSingleton<ISharedPersistenceContextProvider>(s => SharedPersistenceResolver.Resolve(s.GetRequiredService<IPersistenceContextProvider>()));
        services.TryAddSingleton<IHostSettingsService, HostSettingsService>();
        services.TryAddSingleton<HostBrandState>();
        services.TryAddScoped<ISetupWizardBrandAdapter, BrandSetupWizardAdapter>();
        services.TryAddSingleton<IHostHubLinkService, HostHubLinkService>();
        services.TryAddSingleton<IHostReferralService>(sp => new HostReferralService(sp.GetService<IHostSettingsService>()));
        services.TryAddSingleton<IVideoGuideCatalogClient, VideoGuideCatalogClient>();
        services.TryAddSingleton<IInternetCheckService, InternetCheckService>();
        services.TryAddSingleton<IControlBridgeClient, ControlBridgeClient>();
        services.TryAddSingleton<IUpnpPortForwardingService, UpnpPortForwardingService>();
        services.TryAddSingleton<IDomainTunnelService, DomainTunnelService>();
        services.TryAddSingleton<ISeasonAdmissionService>(sp =>
        {
            var settings = sp.GetRequiredService<IHostSettingsService>();
            var hubLink = sp.GetRequiredService<IHostHubLinkService>();
            var saveDir = Path.GetDirectoryName(Path.GetFullPath(settings.SettingsFilePath)) ?? ".";
            return new HNMO.Integrity.SeasonAdmissionService(saveDir, linkStatusReader: () => hubLink.GetOfflineStatus());
        });
        services.TryAddSingleton<IServerRestartService, NoOpServerRestartService>();
        services.TryAddSingleton<WorldEditorDataService>();
        services.TryAddSingleton<HostOverviewService>();
        services.TryAddSingleton<BotTestRunService>();
        services.TryAddSingleton<BotAccountTestService>();
        HNMO.Web.Api.PlayerInspectEndpoints.AddPortalQolServices(services);
        HNMO.Web.Api.PublicItemTrailEndpoints.AddPublicItemTrailServices(services);
        HNMO.Web.Api.MapStudioEndpoints.AddMapStudioServices(services);
        services.AddAdminPanel110Services();
        HNMO.Web.Api.MobileAfkCompanionEndpoints.AddMobileAfkCompanionServices(services);
        services.AddHostedService(provider => provider.GetRequiredService<BotAccountTestService>());
        services.TryAddSingleton(_ => WebsiteThemePictures.Resolve());
        services.AddSingleton(new LoggingConfigurationService(Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json")));
        services.TryAddSingleton<IWebhookSecretProtector>(provider =>
        {
            var protector = new WebhookSecretProtector(
                provider.GetRequiredService<IDataProtectionProvider>(),
                provider.GetService<Microsoft.Extensions.Logging.ILogger<WebhookSecretProtector>>());
            WebhookSecretProtection.Configure(protector);
            return protector;
        });
        services.AddSingleton(provider => new DiscordConfigurationService(
            Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json"),
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<IWebhookSecretProtector>()));
        services.TryAddSingleton(provider => new DiscordSecretStartupMigrator(
            provider.GetService<DiscordConfigurationService>(),
            provider.GetService<IWebhookSecretProtector>(),
            provider.GetService<IPersistenceContextProvider>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<DiscordSecretStartupMigrator>>()));
        services.AddHostedService(provider => provider.GetRequiredService<DiscordSecretStartupMigrator>());
        services.AddScoped<DataUpdateService>();
        services.AddScoped<ConfigurationCaptionService>();
        services.AddScoped<AccountService>();
        services.AddScoped<IDataService<Account>>(serviceProvider => serviceProvider.GetService<AccountService>()!);
        services.AddScoped<IGuildMemberEnricher, CharacterGuildMemberEnricher>();
        services.AddScoped<GuildService>();
        services.AddScoped<IGuildService>(serviceProvider => serviceProvider.GetRequiredService<GuildService>());
        services.AddScoped<IDataService<GuildListItem>>(serviceProvider => serviceProvider.GetRequiredService<GuildService>());
        services.AddScoped<PlugInController>();
        services.AddScoped<IDataService<PlugInConfigurationViewItem>>(serviceProvider => serviceProvider.GetService<PlugInController>()!);
        services.AddScoped<ChatCommandController>();
        services.AddScoped<IDataService<ChatCommandViewItem>>(serviceProvider => serviceProvider.GetService<ChatCommandController>()!);
        services.AddScoped<AdminUserManagementService>();
        services.TryAddScoped<ISetupWizardHubLinkAdapter, SetupWizardHubLinkAdapter>();
        services.TryAddScoped<ISetupWizardSeasonsAdapter, SetupWizardSeasonsAdapter>();
        services.TryAddScoped<ISetupWizardService, SetupWizardService>();
        services.AddHostedService<SetupWizardPendingDifficultyHostedService>();
        services.AddScoped<CastleSiegeManagementService>();
        services.AddSingleton<OnlinePlayerHistory>();
        services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<OnlinePlayerHistory>());
        services.AddScoped<IChangeNotificationService, ChangeNotificationService>();

        // The analyzers are only created when the network analyzer page is actually used,
        // which requires an IPacketCaptureService - that's only registered in the all-in-one
        // deployment.
        services.AddSingleton<PacketAnalyzerProvider>();
        services.AddScoped<NavigationHistory>();
        services.AddScoped<LoggedInAccountService>();
        services.AddScoped<LoadingOverlayService>();
        services.AddScoped<IDataService<LoggedInAccount>>(serviceProvider => serviceProvider.GetService<LoggedInAccountService>()!);
        services.AddScoped<OfflineAccountService>();
        services.AddScoped<IDataService<OfflineAccount>>(serviceProvider => serviceProvider.GetService<OfflineAccountService>()!);
        services.AddScoped<BotAccountService>();
        services.AddScoped<IDataService<BotAccount>>(serviceProvider => serviceProvider.GetService<BotAccountService>()!);

        StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);
        return builder;
    }

    private sealed class SetupWizardPendingDifficultyHostedService(
        IServiceScopeFactory scopeFactory,
        Microsoft.Extensions.Logging.ILogger<SetupWizardPendingDifficultyHostedService> logger) : IHostedService
    {
        public async System.Threading.Tasks.Task StartAsync(System.Threading.CancellationToken cancellationToken)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                if (scope.ServiceProvider.GetService<ISetupWizardService>() is { } wizard)
                {
                    await wizard.ApplyPendingDifficultyForCurrentSeasonAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Microsoft.Extensions.Logging.LoggerExtensions.LogDebug(logger, ex, "Skipped pending setup difficulty check on startup.");
            }
        }

        public System.Threading.Tasks.Task StopAsync(System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
    }

    /// <summary>
    /// Configures the admin panel.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <returns>The configured web application.</returns>
    public static WebApplication ConfigureAdminPanel(this WebApplication app)
    {
        // Eagerly register the webhook secret protector so background/non-DI callers never see an uninitialized Current protector.
        if (app.Services.GetService<IWebhookSecretProtector>() is { } webhookProtector)
        {
            WebhookSecretProtection.Configure(webhookProtector);
        }

        if (app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }
        else
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
            app.UseBadRequestStatus();
        }

        // Through the public website: the admin path as the path base, closed while no admin user exists.
        // Run before forwarded headers so the loopback check verifies the local website proxy peer, not X-Forwarded-For.
        app.UseWebsitePrefix();

        app.UseAdminPanelForwardedHeaders();
        app.UseHnmoAntiScrapeHeaders();

        app.UseResponseCompression();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                if (IsImmutableStaticAssetRequest(ctx.Context.Request.Path.Value, ctx.Context.Request.Query.ContainsKey("v")))
                {
                    ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                }
            },
        });
        app.UseWebsiteThemePictures();

        app.UseRouting();
        app.UseWebsiteApiErrorLogging();
        app.UseAdminPanelEdgeProtection();
        app.UseAdminPanelAuth();

        // The log files may contain sensitive information, so they are only served to authorized users.
        app.UseAuthorizedPath("/logs", AdminPolicies.Administrator);
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(Path.Combine(Directory.GetCurrentDirectory(), "logs")),
            RequestPath = "/logs",
        });

        if (ResolveClientDataDirectory() is { } dataDirectory)
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(dataDirectory),
                RequestPath = "/data",
                ServeUnknownFileTypes = true,
            });
        }

        app.UseAntiforgery();

        app.MapStaticAssets();

        app.UseAdminPanelRequestLocalization();

        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        app.MapControllers().RequireAuthorization();
        app.MapAdminPanelAuthEndpoints();
        app.MapHnmoRobotsTxt();
        app.MapItemIconEndpoints();
        HNMO.Web.Api.PlayerInspectEndpoints.MapPlayerInspectEndpoints(app);
        HNMO.Web.Api.EventsTimetableEndpoints.MapEventsTimetableEndpoints(app);
        HNMO.Web.Api.PublicItemTrailEndpoints.MapPublicItemTrailEndpoints(app);
        HNMO.Web.Api.DevQaBotStudioEndpoints.MapDevQaBotStudioEndpoints(app);
        HNMO.Web.Api.MapStudioEndpoints.MapMapStudioEndpoints(app);
        HNMO.Web.Api.MobileAfkCompanionEndpoints.MapMobileAfkCompanionEndpoints(app);
        HNMO.Web.Api.LiveEventStreamEndpoints.MapLiveEventStreamEndpoints(app);

        AdminPanelEnvironment.IsHostingEmbedded = true;

        return app;
    }

    /// <summary>
    /// Registers all 1.1.0 AdminPanel, Quirks/Fun, Launchpad, and Dev/QA Bot Studio services in live DI.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddAdminPanel110Services(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<HNMO.GameLogic.IHubFeatureGate>(_ => HNMO.GameLogic.HubFeatureGate.Default);
        services.TryAddSingleton(_ => HNMO.GameLogic.CustomModules.CustomModulesPackStore.SharedDefault);
        services.TryAddSingleton(_ => HNMO.GameLogic.FunMode.FunLuckyModeService.Default);
        services.TryAddSingleton<HNMO.GameLogic.FunMode.FunClonePurgeService>();
        services.TryAddSingleton(sp =>
        {
            var saveDir = ResolveSaveDirectory(sp);
            return new QuirksAndFunAdminService(
                Path.Combine(saveDir, HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.DefaultFileName),
                () => HNMO.GameLogic.DeveloperHub.EvaluateFeaturePolicy(),
                publicItemTrailStore: sp.GetService<HNMO.GameLogic.ItemTrail.IPublicItemTrailConfigStore>(),
                purgeService: sp.GetService<HNMO.GameLogic.FunMode.FunClonePurgeService>());
        });
        services.TryAddSingleton(sp =>
        {
            var saveDir = ResolveSaveDirectory(sp);
            var studioPacksDir = Path.Combine(saveDir, "studio-packs");
            var verifier = new HNMO.GameLogic.MapStudio.SignedMapPackVerifier();
            return new MapStudioLaunchpadService(
                MapStudioLaunchpadService.ResolveSeasonStatusPath(saveDir, HNMO.Interfaces.HnmoSeasonInstance.Current),
                () => HNMO.GameLogic.DeveloperHub.EvaluateFeaturePolicy(),
                defaultAsyncPullCallback: (isVi, ct) => MapStudioLaunchpadService.FetchSignedMapPackFromHubAsync(
                    studioPacksDir,
                    HNMO.GameLogic.DeveloperHub.MachineId,
                    HNMO.Interfaces.HnmoSeasonInstance.Current,
                    HNMO.GameLogic.DeveloperHub.Url,
                    HNMO.GameLogic.DeveloperHub.ReadState().HostAccountToken,
                    HNMO.GameLogic.DeveloperHub.EvaluateFeaturePolicy(),
                    DateTimeOffset.UtcNow,
                    isVi,
                    verifier: verifier,
                    cancellationToken: ct),
                studioPacksDirectory: studioPacksDir,
                realmKey: HNMO.Interfaces.HnmoSeasonInstance.Current);
        });
        services.TryAddSingleton(sp =>
        {
            var saveDir = ResolveSaveDirectory(sp);
            return new HubBrainLaunchpadService(Path.Combine(saveDir, "hub-brain-settings.json"));
        });
        services.TryAddSingleton(sp => new HostHealthDiagnosticsService(
            sp.GetService<HostOverviewService>(),
            () => ResolveSaveDirectory(sp),
            () => sp.GetServices<HNMO.Interfaces.IManageableServer>().ToList(),
            () => sp.GetService<IHostSettingsService>()?.Load().TimeZoneId));
        services.TryAddSingleton(_ => new HubBrainSyncClient(
            policyProvider: () => HNMO.GameLogic.DeveloperHub.EvaluateFeaturePolicy(),
            hubBaseUrlProvider: () => HNMO.GameLogic.DeveloperHub.Url));
        HNMO.Web.Api.DevQaBotStudioEndpoints.AddDevQaBotStudioServices(services);
        return services;
    }

    private static string ResolveSaveDirectory(IServiceProvider sp)
    {
        var settings = sp.GetService<IHostSettingsService>();
        if (settings is not null && !string.IsNullOrWhiteSpace(settings.SettingsFilePath))
        {
            return Path.GetDirectoryName(Path.GetFullPath(settings.SettingsFilePath))
                ?? Path.Combine(AppContext.BaseDirectory, "save");
        }

        return Path.GetDirectoryName(Path.GetFullPath(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)))
            ?? Path.Combine(AppContext.BaseDirectory, "save");
    }

    /// <summary>
    /// Logs unhandled exceptions in <c>/api/website/*</c> endpoints without account names or request bodies and returns JSON <c>500</c>.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The same builder for chaining.</returns>
    internal static IApplicationBuilder UseWebsiteApiErrorLogging(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api/website", StringComparison.OrdinalIgnoreCase))
            {
                await next().ConfigureAwait(false);
                return;
            }

            try
            {
                await next().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var logger = context.RequestServices.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().CreateLogger("HNMO.Web.AdminPanel.WebsiteApi");
                Microsoft.Extensions.Logging.LoggerExtensions.LogError(logger, ex, "Website API request {Method} {Path} failed.", context.Request.Method, context.Request.Path.Value);
                if (!context.Response.HasStarted)
                {
                    context.Response.Clear();
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    context.Response.Headers.CacheControl = "no-store";
                    await context.Response.WriteAsJsonAsync(new { error = "server" }).ConfigureAwait(false);
                }
            }
        });

    /// <summary>
    /// Returns the exact allow-listed culture (<c>en</c> or <c>vi</c>) from the <c>?lang=</c> query parameter, or <see langword="null"/>.
    /// </summary>
    /// <param name="context">The HTTP context to inspect.</param>
    /// <returns><c>"vi"</c>, <c>"en"</c>, or <see langword="null"/>.</returns>
    internal static string? ResolveLangQueryCulture(HttpContext context)
    {
        var lang = context.Request.Query["lang"].FirstOrDefault();
        if (string.Equals(lang, "vi", StringComparison.OrdinalIgnoreCase))
        {
            return "vi";
        }

        if (string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        return null;
    }

    /// <summary>
    /// Configures the admin panel's supported cultures (English and Vietnamese) and <c>?lang=en|vi</c> SSR query support.
    /// </summary>
    /// <param name="options">The request localization options to configure.</param>
    internal static void ConfigureRequestLocalization(RequestLocalizationOptions options)
    {
        string[] supportedCultures = ["en", "vi"];
        options.SetDefaultCulture("en");
        options.SupportedCultures = supportedCultures.Select(CultureInfo.GetCultureInfo).ToList();
        options.SupportedUICultures = supportedCultures.Select(CultureInfo.GetCultureInfo).ToList();
        if (!options.RequestCultureProviders.OfType<LangQueryRequestCultureProvider>().Any())
        {
            options.RequestCultureProviders.Insert(1, new LangQueryRequestCultureProvider());
        }
    }

    /// <summary>
    /// Runs request localization and persists an explicit <c>GET ?lang=en|vi</c> choice to the standard culture cookie
    /// (matching <see cref="CultureController"/>) when <c>?lang=</c> determined the resolved culture on a successful page response,
    /// so the subsequent Blazor Interactive Server circuit attach stays in the same culture instead of reverting.
    /// </summary>
    /// <param name="app">The application pipeline builder.</param>
    internal static void UseAdminPanelRequestLocalization(this IApplicationBuilder app)
    {
        app.UseRequestLocalization();

        app.Use(async (context, next) =>
        {
            if (HttpMethods.IsGet(context.Request.Method) && !IsNonPageLocalizationPath(context.Request.Path))
            {
                var appended = false;
                void TryAppendLangCookie()
                {
                    if (appended || context.Response.HasStarted || context.Response.StatusCode is < 200 or >= 300)
                    {
                        return;
                    }

                    if (ResolveWinningLangQueryCulture(context) is not { } langCulture)
                    {
                        return;
                    }

                    appended = true;
                    LanguageCookie.Append(context, langCulture);
                }

                context.Response.OnStarting(() =>
                {
                    TryAppendLangCookie();
                    return Task.CompletedTask;
                });

                await next().ConfigureAwait(false);
                TryAppendLangCookie();
                return;
            }

            await next().ConfigureAwait(false);
        });
    }

    private static string? ResolveWinningLangQueryCulture(HttpContext context)
    {
        var feature = context.Features.Get<IRequestCultureFeature>();
        if (feature?.Provider is not LangQueryRequestCultureProvider)
        {
            return null;
        }

        var uiLanguage = feature.RequestCulture.UICulture.TwoLetterISOLanguageName;
        if (string.Equals(uiLanguage, "vi", StringComparison.OrdinalIgnoreCase))
        {
            return "vi";
        }

        if (string.Equals(uiLanguage, "en", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        return null;
    }

    private static bool IsNonPageLocalizationPath(PathString path)
    {
        return path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/_blazor", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/item-icons", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/logs", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/data", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/Culture", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/_content", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class LangQueryRequestCultureProvider()
        : CustomRequestCultureProvider(ctx =>
        {
            var lang = ResolveLangQueryCulture(ctx);
            return Task.FromResult<ProviderCultureResult?>(lang is null ? null : new ProviderCultureResult(lang, lang));
        });

    private static string? ResolveClientDataDirectory()
    {
        var baseDir = Directory.GetCurrentDirectory();
        var hostSettings = HNMO.Interfaces.HostSettingsStore.TryLoad(HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        if (!string.IsNullOrWhiteSpace(hostSettings?.DataPath))
        {
            var configured = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, hostSettings.DataPath));
            if (Directory.Exists(configured))
            {
                return configured;
            }
        }

        string[] candidates =
        [
            Path.GetFullPath(Path.Combine(baseDir, "..", "Data")),
            Path.GetFullPath(Path.Combine(baseDir, "Data")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "client", "web", "public", "data")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Data")),
        ];
        return candidates.FirstOrDefault(Directory.Exists);
    }

    /// <summary>
    /// Adds the controllers of the admin panel, e.g. its API and the downloads, with their conventions.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The builder of the controllers.</returns>
    internal static IMvcBuilder AddAdminPanelControllers(this IServiceCollection services)
    {
        services.AddWebsiteAccountMail();
        services.AddHttpClient();
        services.TryAddSingleton(provider => new MoneyGateSettingsStore(
            HnmoStateStore.Open(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName))!));
        services.TryAddSingleton(provider => new WebsiteStripeTestSettings(
            HnmoStateStore.Open(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName))!,
            provider.GetRequiredService<IDataProtectionProvider>()));
        services.TryAddSingleton<WebsiteStripeTestCheckout>();
        services.TryAddSingleton(provider => new WebsiteTestTopUpStore(
            HnmoStateStore.Open(Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName))!,
            provider.GetService<AdminAuditSettings>(),
            provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(provider =>
        {
            var persistence = provider.GetRequiredService<IPersistenceContextProvider>();
            var configurations = provider.GetRequiredService<IDataSource<GameConfiguration>>();
            var sharedPersistence = provider.GetService<ISharedPersistenceContextProvider>();
            return new WebsiteTestBankConfirmation(provider.GetRequiredService<WebsiteTestTopUpStore>(),
                persistence, configurations, new CashShopCoinService(persistence, configurations, sharedPersistence), sharedPersistence);
        });
        return services.AddControllers(options =>
            {
                options.Filters.Add<HNMO.Web.AdminPanel.API.AdminOperationExceptionFilter>();
                options.Filters.Add<HNMO.Web.AdminPanel.API.AccountDownloadAuditFilter>();
                options.Conventions.Add(new HNMO.Web.AdminPanel.API.AccountDownloadAuthorizationConvention());
            })
            .ConfigureApplicationPartManager(setup =>
                setup.FeatureProviders.Add(new GenericControllerFeatureProvider()));
    }

    /// <summary>
    /// Returns <c>true</c> only for static requests with a <c>?v=</c> query string or a dot-separated build hash
    /// containing at least one digit.
    /// </summary>
    /// <param name="path">The request path.</param>
    /// <param name="hasVersionQuery">Whether the request has a <c>v</c> query parameter.</param>
    /// <returns><c>true</c> when the response may be cached as immutable.</returns>
    internal static bool IsImmutableStaticAssetRequest(string? path, bool hasVersionQuery)
    {
        if (hasVersionQuery)
        {
            return true;
        }

        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return System.Text.RegularExpressions.Regex.IsMatch(
            path,
            @"\.(?=[A-Za-z0-9_-]*\d)[A-Za-z0-9_-]{8,}\.(js|css|wasm|woff2?|png|webp|jpg|svg)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
