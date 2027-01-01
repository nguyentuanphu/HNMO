// <copyright file="WebApplicationExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel;

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Claims;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Mcp;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>Service registration and middleware pipeline for the Admin Panel (§5.6, §6).</summary>
public static class WebApplicationExtensions
{
    /// <summary>Registers Admin Panel authentication, authorization policies, operations, MCP, and Razor components.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddAdminPanel(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(configuration);
        services.TryAddSingleton(_ => new AdminPanelRealmContext(configuration["AdminPanel:Season"] ?? configuration["HNMO_SEASON"] ?? string.Empty));
        services.AddHttpContextAccessor();
        services.AddAdminOperations(configuration);
        services.AddAdminPanelMcp(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ =>
        {
            var opts = new LiveEventsOptions();
            configuration.GetSection(LiveEventsOptions.SectionName).Bind(opts);
            return opts;
        });
        services.TryAddSingleton<SignInTicketService>();
        services.TryAddSingleton<AdminLoginFailureTracker>();
        services.TryAddSingleton<AdminUserSecretProtector>();
        var realmSeason = configuration["AdminPanel:Season"] ?? configuration["HNMO_SEASON"];
        services.TryAddSingleton(_ => new AdminUserStore(ResolveAdminSavePath(configuration["AdminPanel:AdminUsersPath"], realmSeason)));
        services.TryAddSingleton<IAdminUserStore>(sp => sp.GetRequiredService<AdminUserStore>());
        services.TryAddSingleton(sp =>
        {
            var users = sp.GetRequiredService<IAdminUserStore>();
            var bootstrap = sp.GetService<IBootstrapAdminUserProvider>();
            return new AdminPrincipalValidator(
                (id, ct) => BootstrapAdminUserProvider.IsBootstrapUser(id) && bootstrap?.User is { } boot
                    ? Task.FromResult<AdminUser?>(boot)
                    : users.FindByIdAsync(id, ct));
        });
        services.TryAddSingleton(_ => new ApiKeyRegistry(ResolveAdminSavePath(configuration["AdminPanel:ApiKeysPath"], realmSeason)));
        services.TryAddSingleton<IApiKeyRegistry>(sp => sp.GetRequiredService<ApiKeyRegistry>());
        services.TryAddSingleton<OnlinePlayerHistory>();
        services.TryAddSingleton<ConfigurationSearchIndexCache>();
        services.TryAddSingleton<IConfigurationSearchIndexCache>(sp => sp.GetRequiredService<ConfigurationSearchIndexCache>());
        services.TryAddSingleton<BootstrapAdminUserProvider>();
        services.TryAddSingleton<IBootstrapAdminUserProvider>(sp => sp.GetRequiredService<BootstrapAdminUserProvider>());
        services.TryAddSingleton<IAdminAuditRepository, UnconfiguredAdminAuditRepository>();
        services.TryAddSingleton<DiscordConfigurationService>(_ => new DiscordConfigurationService(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));
        services.TryAddSingleton<IDiscordConfigurationService>(sp => sp.GetRequiredService<DiscordConfigurationService>());
        services.TryAddSingleton<IChangeNotificationService, ChangeNotificationService>();
        services.TryAddSingleton<IGuildMemberEnricher, CharacterGuildMemberEnricher>();
        services.TryAddSingleton<IGuildService, GuildService>();
        services.TryAddSingleton(_ => new LoggedInAccountService([]));
        services.TryAddSingleton<ILoggedInAccountService>(sp => sp.GetRequiredService<LoggedInAccountService>());

        services.TryAddScoped<IAdminOperationContext, AdminOperationContext>();
        services.TryAddScoped<AdminLoginService>();
        services.TryAddScoped<AdminLoginWorkflow>();
        services.TryAddScoped<IModalService, ModalService>();
        services.TryAddScoped<LoadingOverlayService>();
        services.TryAddScoped<CreationPanelService>();
        services.TryAddScoped<INavigationHistory, NavigationHistory>();
        services.AddToasts();

        services.AddAuthentication(AdminAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(AdminAuthenticationDefaults.AuthenticationScheme, options =>
            {
                options.Cookie.Path = "/";
                options.LoginPath = "/login";
                options.AccessDeniedPath = "/access-denied";
                options.Events.OnValidatePrincipal = async ctx =>
                {
                    var validator = ctx.HttpContext.RequestServices.GetRequiredService<AdminPrincipalValidator>();
                    var status = await validator.ValidateAsync(ctx.Principal, ctx.HttpContext.RequestAborted).ConfigureAwait(false);
                    if (status != AdminPrincipalStatus.Valid)
                    {
                        ctx.RejectPrincipal();
                        await ctx.HttpContext.SignOutAsync(AdminAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                    }
                };
                options.Events.OnRedirectToLogin = ctx =>
                {
                    if (IsApiOrAdminEndpoint(ctx.Request.Path))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    }

                    ctx.Response.Redirect(ctx.RedirectUri);
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = ctx =>
                {
                    if (IsApiOrAdminEndpoint(ctx.Request.Path))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    }

                    ctx.Response.Redirect(ctx.RedirectUri);
                    return Task.CompletedTask;
                };
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
                ApiKeyAuthenticationDefaults.AuthenticationScheme,
                _ => { });

        services.AddSingleton<IAuthorizationHandler>(sp =>
        {
            var settings = sp.GetRequiredService<AdminAuditSettings>();
            var users = sp.GetRequiredService<IAdminUserStore>();
            return new AdminAccessRequirementHandler(settings, () => users.AnyExistsAsync());
        });

        services.AddAuthorization(options =>
        {
            options.AddPolicy(AdminPolicies.Viewer, p => p.AddRequirements(new AdminAccessRequirement(nameof(AdminRole.Viewer))));
            options.AddPolicy(AdminPolicies.Operator, p => p.AddRequirements(new AdminAccessRequirement(nameof(AdminRole.Operator))));
            options.AddPolicy(AdminPolicies.Administrator, p => p.AddRequirements(new AdminAccessRequirement(nameof(AdminRole.Administrator))));
            options.AddPolicy(AdminPolicies.CashShop, p => p.AddRequirements(new AdminAccessRequirement(AdminRoles.CashShop)));
            options.AddPolicy(AdminPolicies.McpAccess, p => p.AddRequirements(new AdminAccessRequirement(nameof(AdminRole.Viewer))));
            options.AddPolicy(AdminPolicies.AuthenticatedOperator, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => HasRole(ctx.User, nameof(AdminRole.Operator))));
            options.AddPolicy(AdminPolicies.AuthenticatedCashShop, p => p.RequireAuthenticatedUser().RequireAssertion(ctx => HasRole(ctx.User, AdminRoles.CashShop)));
            options.AddPolicy(AdminPolicies.ApiKeyViewer, p => p.AddAuthenticationSchemes(ApiKeyAuthenticationDefaults.AuthenticationScheme).RequireAuthenticatedUser().RequireAssertion(ctx => HasRole(ctx.User, nameof(AdminRole.Viewer))));
        });

        services.AddControllers(options => options.Filters.Add<AdminOperationExceptionFilter>())
            .AddApplicationPart(typeof(WebApplicationExtensions).Assembly);
        services.AddRazorComponents().AddInteractiveServerComponents();
        return services;
    }

    /// <summary>Configures Admin Panel middleware, localization (EN+VI), auth endpoints, and Blazor components.</summary>
    /// <param name="app">The web application.</param>
    /// <returns>The web application.</returns>
    public static WebApplication MapAdminPanel(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var supportedCultures = new[] { new CultureInfo("en"), new CultureInfo("vi") };
        app.UseRequestLocalization(new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture("en"),
            SupportedCultures = supportedCultures,
            SupportedUICultures = supportedCultures,
        });

        var userStore = app.Services.GetRequiredService<IAdminUserStore>();
        app.UseMiddleware<WebsitePrefixMiddleware>(() => userStore.AnyExistsAsync());
        app.UseRouting();
        app.UseAdminPanelMcpSecurity();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/setup", StringComparison.OrdinalIgnoreCase)
                && await userStore.AnyExistsAsync(ctx.RequestAborted).ConfigureAwait(false))
            {
                if (ctx.User.Identity?.IsAuthenticated is not true)
                {
                    ctx.Response.Redirect(ctx.Request.PathBase.Add("/login"));
                    return;
                }

                if (!HasRole(ctx.User, nameof(AdminRole.Administrator)))
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }

            await next().ConfigureAwait(false);
        });
        app.UseAntiforgery();

        var entryAssemblyName = Assembly.GetEntryAssembly()?.GetName().Name ?? app.Environment.ApplicationName;
        var staticAssetsManifest = Path.Combine(AppContext.BaseDirectory, $"{entryAssemblyName}.staticwebassets.endpoints.json");
        if (File.Exists(staticAssetsManifest))
        {
            app.MapStaticAssets();
        }
        else
        {
            app.UseStaticFiles();
        }

        app.MapAdminAuthEndpoints();
        app.MapItemIconEndpoints();
        app.MapPublicItemTrailEndpoints();
        app.MapPublicLeaderboardEndpoints();
        app.MapPublicAuctionEndpoints();
        app.MapEscrowEndpoints();
        app.MapCustomModulesEndpoints();
        app.MapActivityLogAdminEndpoints();
        app.MapLiveEventViewEndpoints();
        app.MapHostSettingsEndpoints();
        app.MapAccountWatchEndpoints();
        app.MapAdminPanelMcp();
        app.MapControllers().RequireAuthorization();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        return app;
    }

    /// <summary>Resolves a configured Admin Panel backing file path relative to the per-realm <c>save/</c> directory, preserving rooted paths.</summary>
    /// <param name="configuredPath">The configured file path; when <c>null</c> or blank, returns <c>null</c> (in-memory mode).</param>
    /// <param name="season">Optional realm/season identifier.</param>
    /// <param name="packageRootDirectory">Optional package root directory containing <c>save/</c>.</param>
    /// <returns>The resolved absolute path, or <c>null</c> when unconfigured.</returns>
    public static string? ResolveAdminSavePath(string? configuredPath, string? season = null, string? packageRootDirectory = null)
        => string.IsNullOrWhiteSpace(configuredPath)
            ? null
            : HnmoSaveFolder.ResolveStatePath(configuredPath, season, packageRootDirectory);

    private static bool IsApiOrAdminEndpoint(PathString path)
        => path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase);

    private static bool HasRole(ClaimsPrincipal user, string requiredRole)
        => user.FindAll(ClaimTypes.Role)
            .SelectMany(c => AdminRoles.GetEffectiveRoles(c.Value))
            .Contains(requiredRole, StringComparer.OrdinalIgnoreCase);
}
