// <copyright file="AdminPanelAuthExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.IO;
using System.Security.Claims;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

/// <summary>
/// Extensions which add the authentication of the admin panel.
/// </summary>
public static class AdminPanelAuthExtensions
{
    /// <summary>
    /// Gets the environment variable which defines the login name of the bootstrap user.
    /// </summary>
    public static string BootstrapUserVariableName => "HNMO_ADMIN_USER";

    /// <summary>
    /// Gets the environment variable which defines the password of the bootstrap user.
    /// </summary>
    public static string BootstrapPasswordVariableName => "HNMO_ADMIN_PASSWORD";

    /// <summary>
    /// Gets the environment variable which defines the base32 authenticator key of the bootstrap user.
    /// </summary>
    public static string BootstrapAuthenticatorKeyVariableName => "HNMO_ADMIN_TOTP_SECRET";

    /// <summary>
    /// Adds the authentication of the admin panel to the service collection.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The same instance, to allow chaining of further calls.</returns>
    public static IServiceCollection AddAdminPanelAuth(this IServiceCollection services, IConfiguration configuration)
    {
        var authOptions = new AdminPanelAuthOptions();
        configuration.GetSection(AdminPanelAuthOptions.SectionName).Bind(authOptions);
        ApplyEnvironmentVariables(authOptions);
        services.Configure<AdminPanelAuthOptions>(options =>
        {
            options.RequireTwoFactor = authOptions.RequireTwoFactor;
            options.SessionTimeout = authOptions.SessionTimeout;
            options.MaxFailedAccessAttempts = authOptions.MaxFailedAccessAttempts;
            options.LockoutDuration = authOptions.LockoutDuration;
            options.BootstrapUser = authOptions.BootstrapUser;
            options.Google = authOptions.Google;
        });

        services.AddHttpClient();
        services.AddSingleton<ApiKeyRegistry>();
        services.AddScoped<ApiKeyManagementService>();

        services.AddSingleton(ConfigureDataProtection(services, configuration));

        // The hosting application registers the real storage; this is just a fallback which lets
        // the panel start in its initial setup mode instead of failing to resolve its services.
        services.TryAddSingleton<IAdminUserRepository, UnavailableAdminUserRepository>();
        services.TryAddSingleton<IAdminUserExternalLoginRepository, UnavailableAdminUserExternalLoginRepository>();
        services.TryAddSingleton<IApiKeyRepository, UnavailableApiKeyRepository>();

        services.AddSingleton<AdminUserSecretProtector>();
        services.AddSingleton<IPasswordHasher<AdminUser>, BCryptPasswordHasher>();
        services.AddSingleton<BootstrapAdminUserProvider>();
        services.AddSingleton<SignInTicketService>();
        services.AddSingleton<TrustedBrowserService>();
        services.AddSingleton<AdminGoogleAuthStateStore>();
        services.AddSingleton<AdminUserAvailabilityService>();
        services.AddSingleton<AdminPanelSetupMode>();
        services.AddSingleton<FirstHostAccountService>();
        services.AddSingleton<AdminPrincipalValidator>();
        services.AddSingleton<ReverseProxyAuthenticationService>();
        services.AddScoped<AdminUserStore>();
        services.AddScoped<IUserStore<AdminUser>>(provider => provider.GetRequiredService<AdminUserStore>());
        services.AddScoped<AdminLoginService>();
        services.AddScoped<AdminGoogleAuthService>();
        services.AddScoped<AuthenticatorSetupService>();
        services.AddScoped<CurrentAdminUserService>();
        services.AddScoped<AdminPolicyGuard>();

        services.AddIdentityCore<AdminUser>(options =>
            {
                options.User.RequireUniqueEmail = false;
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = authOptions.MaxFailedAccessAttempts;
                options.Lockout.DefaultLockoutTimeSpan = authOptions.LockoutDuration;
            })
            .AddDefaultTokenProviders();

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = AdminAuthenticationDefaults.CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;

                // The panel is usually run behind a reverse proxy which terminates TLS.
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = authOptions.SessionTimeout;
                options.SlidingExpiration = true;
                options.LoginPath = AdminAuthenticationDefaults.LoginPath;
                options.LogoutPath = AdminAuthenticationDefaults.SignOutEndpointPath;
                options.AccessDeniedPath = AdminAuthenticationDefaults.AccessDeniedPath;

                // An API client can't do anything with the login page, so it gets a status code
                // instead of a redirect to it.
                options.Events.OnRedirectToLogin = context => RespondWithStatusCodeOnApiPathAsync(context, StatusCodes.Status401Unauthorized);
                options.Events.OnRedirectToAccessDenied = context => RespondWithStatusCodeOnApiPathAsync(context, StatusCodes.Status403Forbidden);

                // The cookie carries the roles of the login. Without this check, a demoted or disabled user
                // would keep its rights until the cookie expires.
                options.Events.OnValidatePrincipal = ValidateCookiePrincipalAsync;
                options.Events.OnSigningIn = context =>
                {
                    if (AdminRequestOrigin.IsEffectiveHttps(context.HttpContext))
                    {
                        context.CookieOptions.Secure = true;
                    }

                    return Task.CompletedTask;
                };
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
                ApiKeyAuthenticationDefaults.AuthenticationScheme,
                configureOptions: null);

        services.AddSingleton<IAuthorizationHandler, AdminAccessRequirementHandler>();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(new AuthorizationPolicyBuilder().AddRequirements(new AdminAccessRequirement()).Build())
            .AddPolicy(AdminPolicies.AuthenticatedOperator, policy => policy.RequireAuthenticatedUser().RequireRole(AdminRoles.Operator))
            .AddPolicy(AdminPolicies.AuthenticatedCashShop, policy => policy.RequireAuthenticatedUser().RequireRole(AdminRoles.CashShop))
            .AddPolicy(AdminPolicies.Viewer, policy => policy.AddRequirements(new AdminAccessRequirement(AdminRoles.Viewer)))
            .AddPolicy(AdminPolicies.Operator, policy => policy.AddRequirements(new AdminAccessRequirement(AdminRoles.Operator)))
            .AddPolicy(AdminPolicies.Administrator, policy => policy.AddRequirements(new AdminAccessRequirement(AdminRoles.Administrator)))
            .AddPolicy(AdminPolicies.CashShop, policy => policy.AddRequirements(new AdminAccessRequirement(AdminRoles.CashShop)))
            .AddPolicy(AdminPolicies.ApiKeyViewer, policy => policy
                .AddAuthenticationSchemes(ApiKeyAuthenticationDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireRole(AdminRoles.Viewer));
        services.AddHttpContextAccessor();
        services.AddScoped<AdminOperationCircuitState>();
        services.AddScoped<CircuitHandler>(sp => sp.GetRequiredService<AdminOperationCircuitState>());
        services.AddScoped<IAdminOperationContext, AdminOperationContext>();
        services.AddCascadingAuthenticationState();
        services.AddScoped<AdminAuthenticationStateProvider>();
        services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<AdminAuthenticationStateProvider>());
        services.AddScoped<IHostEnvironmentAuthenticationStateProvider>(sp => sp.GetRequiredService<AdminAuthenticationStateProvider>());

        return services;
    }

    /// <summary>
    /// Adds the authentication middlewares to the request pipeline.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The same instance, to allow chaining of further calls.</returns>
    public static IApplicationBuilder UseAdminPanelAuth(this IApplicationBuilder app)
    {
        var keyStatus = app.ApplicationServices.GetService<DataProtectionKeyStorageStatus>();
        if (keyStatus?.MigrationLog is { Count: > 0 } migrationLog)
        {
            var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AdminPanelAuthExtensions));
            foreach (var line in migrationLog)
            {
                logger.LogInformation("Admin panel key ring: {Line}", line);
            }
        }

        if (keyStatus is { Error: { } error } status)
        {
            const string keysOnlyInMemoryMessage =
                "The data protection keys can't be stored at '{Path}', so they are only kept in memory: "
                + "everybody is signed out when the application restarts, and stored authenticator keys "
                + "become unreadable. Make sure the directory exists and is writable by the user which runs the application.";

            app.ApplicationServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(AdminPanelAuthExtensions))
                .LogWarning(error, keysOnlyInMemoryMessage, status.Path);
        }

        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }

    /// <summary>
    /// Requires an authorization policy for all requests below the specified path.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <param name="path">The path, e.g. <c>/logs</c>.</param>
    /// <param name="policyName">The name of the required policy, see <see cref="AdminPolicies"/>.</param>
    /// <returns>The same instance, to allow chaining of further calls.</returns>
    /// <remarks>
    /// Static files are served by a middleware and not by an endpoint, so they are not covered by
    /// the authorization of the endpoint routing. The log files must not be readable by anyone.
    /// </remarks>
    public static IApplicationBuilder UseAuthorizedPath(this IApplicationBuilder app, string path, string policyName)
    {
        return app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            var policyProvider = context.RequestServices.GetRequiredService<IAuthorizationPolicyProvider>();
            var authorizationService = context.RequestServices.GetRequiredService<IAuthorizationService>();
            var policy = await policyProvider.GetPolicyAsync(policyName).ConfigureAwait(false)
                         ?? throw new InvalidOperationException($"The authorization policy '{policyName}' is not defined.");
            var result = await authorizationService.AuthorizeAsync(context.User, null, policy).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                if (context.User.Identity?.IsAuthenticated is true)
                {
                    await context.ForbidAsync().ConfigureAwait(false);
                }
                else
                {
                    await context.ChallengeAsync().ConfigureAwait(false);
                }

                return;
            }

            await next(context).ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Finds the folder of the data protection key ring. A configured <c>AdminPanel:Auth:DataProtectionKeyPath</c>
    /// (relative to the working folder) is used as it is: the docker images set it to their mounted volume. Otherwise
    /// it's the save folder's <c>keys/data-protection</c>, so the keys go into the save backups and come back with a
    /// restore; the key files older versions kept in <c>data-protection-keys</c> beside the server are copied there first
    /// (<see cref="DataProtectionKeyFolder.Migrate"/>). When that copy isn't complete, the old folder is used for this run,
    /// so no key is ever missing.
    /// </summary>
    /// <param name="configuredPath">The configured path; <c>null</c> or empty for the default.</param>
    /// <param name="saveDirectory">The HNMO folder's save folder.</param>
    /// <param name="oldDirectories">The folders older versions kept the keys in.</param>
    /// <param name="log">What was done, for the log.</param>
    /// <returns>The folder to keep the key ring in.</returns>
    public static string ResolveDataProtectionKeyDirectory(string? configuredPath, string saveDirectory, IEnumerable<string> oldDirectories, out IReadOnlyList<string> log)
    {
        var path = ResolveDataProtectionKeyDirectoryWithMigration(configuredPath, saveDirectory, oldDirectories, out var migration);
        log = migration.Log;
        return path;
    }

    /// <summary>
    /// Finds the folder of the data protection key ring and returns the full migration outcome.
    /// </summary>
    /// <param name="configuredPath">The configured path; <c>null</c> or empty for the default.</param>
    /// <param name="saveDirectory">The HNMO folder's save folder.</param>
    /// <param name="oldDirectories">The folders older versions kept the keys in.</param>
    /// <param name="migration">The migration outcome.</param>
    /// <returns>The folder to keep the key ring in.</returns>
    internal static string ResolveDataProtectionKeyDirectoryWithMigration(string? configuredPath, string saveDirectory, IEnumerable<string> oldDirectories, out DataProtectionKeyFolder.MigrationResult migration)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            migration = new DataProtectionKeyFolder.MigrationResult(true, null, []);
            return Path.Combine(Directory.GetCurrentDirectory(), configuredPath);
        }

        var target = DataProtectionKeyFolder.PathIn(saveDirectory);
        migration = DataProtectionKeyFolder.Migrate(oldDirectories, target);
        return migration.Complete || migration.FallbackDirectory is null ? target : migration.FallbackDirectory;
    }

    /// <summary>
    /// Checks the principal of the authentication cookie against the current state of its user.
    /// </summary>
    /// <param name="context">The context of the cookie validation.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// A disabled or deleted user, or one with another security stamp, is signed out. When only the roles
    /// changed, the principal is replaced by one with the current roles, so a demotion (and a promotion)
    /// applies to the next request.
    /// </remarks>
    internal static async Task ValidateCookiePrincipalAsync(CookieValidatePrincipalContext context)
    {
        if (context.Principal is not { } principal)
        {
            return;
        }

        var validator = context.HttpContext.RequestServices.GetRequiredService<AdminPrincipalValidator>();
        var (status, user, rbacState) = await validator.ValidateWithStateAsync(principal, context.HttpContext.RequestAborted).ConfigureAwait(false);
        switch (status)
        {
            case AdminPrincipalStatus.Invalid:
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                break;
            case AdminPrincipalStatus.RolesChanged when user is not null:
                var usedSecondFactor = principal.HasClaim(c => c.Type == AdminAuthenticationDefaults.AuthenticationMethodClaimType && c.Value == AdminAuthenticationDefaults.MultiFactorAuthenticationMethod);
                var usedGoogle = principal.HasClaim(c => c.Type == AdminAuthenticationDefaults.AuthenticationMethodClaimType && c.Value == AdminAuthenticationDefaults.GoogleAuthenticationMethod);
                var identity = new ClaimsIdentity(
                    AdminLoginService.CreateClaims(user, usedSecondFactor, rbacState, usedGoogle),
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    ClaimTypes.Name,
                    ClaimTypes.Role);
                context.ReplacePrincipal(new ClaimsPrincipal(identity));
                context.ShouldRenew = true;
                break;
            default:
                break;
        }
    }

    private static Task RespondWithStatusCodeOnApiPathAsync(RedirectContext<CookieAuthenticationOptions> context, int statusCode)
    {
        if (context.Request.Path.StartsWithSegments(ApiKeyAuthenticationDefaults.ApiPathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = statusCode;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Sets the storage of the data protection key ring up.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The result, which is logged when the request pipeline is built.</returns>
    /// <remarks>
    /// The key ring protects the authentication cookies, the authenticator keys, the e-mail password and the other
    /// protected settings, so it has to be persisted - otherwise a restart invalidates all sessions and makes all stored
    /// authenticator keys unreadable. In docker, the directory should be a mounted volume.
    /// It's deliberately not fatal when the directory can't be used: the containers run as a
    /// non-root user, so a directory which wasn't prepared in the image would otherwise make every
    /// page of the panel fail with an error as soon as a key is needed.
    /// </remarks>
    private static DataProtectionKeyStorageStatus ConfigureDataProtection(IServiceCollection services, IConfiguration configuration)
    {
        var dataProtection = services.AddDataProtection().SetApplicationName("HNMO.AdminPanel");
        var hostSettings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        if (DataProtectionKeyStoreRegistry.ShouldStoreKeysInDatabase(
                hostSettings?.DatabaseMode,
                Environment.GetEnvironmentVariable(DataProtectionKeyStoreRegistry.StoreInDatabaseEnvVar))
            && DataProtectionKeyStoreRegistry.Current is { } dpStore)
        {
            services.AddSingleton<Microsoft.Extensions.Options.IConfigureOptions<KeyManagementOptions>>(sp =>
                new Microsoft.Extensions.Options.ConfigureOptions<KeyManagementOptions>(opts =>
                    opts.XmlRepository = new SharedDataProtectionXmlRepository(
                        dpStore,
                        sp.GetService<ILoggerFactory>()?.CreateLogger(typeof(AdminPanelAuthExtensions)))));
            return new DataProtectionKeyStorageStatus($"postgresql:{DataProtectionKeyStoreRegistry.StoreInDatabaseEnvVar}", null);
        }

        DataProtectionKeyFolder.MigrationResult migration = new(true, null, []);
        DirectoryInfo? directory = null;
        try
        {
            var keyPath = ResolveDataProtectionKeyDirectoryWithMigration(
                configuration["AdminPanel:Auth:DataProtectionKeyPath"],
                HnmoSaveFolder.Default.Directory,
                [Path.Combine(Directory.GetCurrentDirectory(), DataProtectionKeyFolder.OldFolderName), Path.Combine(AppContext.BaseDirectory, DataProtectionKeyFolder.OldFolderName)],
                out migration);
            directory = new DirectoryInfo(keyPath);
            directory.Create();

            // Creating an existing directory succeeds even without write access to it, so the
            // access is checked explicitly - a mounted volume may belong to another user.
            var probeFilePath = Path.Combine(directory.FullName, ".write-probe");
            File.WriteAllBytes(probeFilePath, Array.Empty<byte>());
            File.Delete(probeFilePath);

            dataProtection.PersistKeysToFileSystem(directory);
            return new DataProtectionKeyStorageStatus(directory.FullName, null)
            {
                MigrationLog = migration.Log,
                MigrationIncomplete = !migration.Complete,
                MissingLegacyKeys = migration.MissingLegacyKeys,
            };
        }
        catch (Exception ex)
        {
            return new DataProtectionKeyStorageStatus(directory?.FullName ?? configuration["AdminPanel:Auth:DataProtectionKeyPath"] ?? DataProtectionKeyFolder.RelativePath, ex)
            {
                MigrationLog = migration.Log,
                MigrationIncomplete = !migration.Complete,
                MissingLegacyKeys = migration.MissingLegacyKeys,
            };
        }
    }

    private static void ApplyEnvironmentVariables(AdminPanelAuthOptions options)
    {
        var loginName = Environment.GetEnvironmentVariable(BootstrapUserVariableName);
        var password = Environment.GetEnvironmentVariable(BootstrapPasswordVariableName);
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        options.BootstrapUser = new BootstrapAdminUserOptions
        {
            LoginName = loginName,
            Password = password,
            AuthenticatorKey = Environment.GetEnvironmentVariable(BootstrapAuthenticatorKeyVariableName),
        };
    }

    /// <summary>
    /// Parses stored DataProtection XML elements, skipping empty or malformed entries so a single corrupted row
    /// cannot prevent the rest of the key ring from loading.
    /// </summary>
    /// <param name="rawElements">Serialized XML strings from storage.</param>
    /// <param name="logger">Optional logger notified when an entry is skipped.</param>
    /// <returns>The parsed valid <see cref="System.Xml.Linq.XElement"/> instances.</returns>
    public static IReadOnlyCollection<System.Xml.Linq.XElement> ParseDataProtectionXmlElements(IEnumerable<string> rawElements, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(rawElements);
        var elements = new List<System.Xml.Linq.XElement>();
        foreach (var raw in rawElements)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            try
            {
                elements.Add(System.Xml.Linq.XElement.Parse(raw, System.Xml.Linq.LoadOptions.None));
            }
            catch (System.Xml.XmlException ex)
            {
                logger?.LogWarning(ex, "Skipping malformed DataProtection XML key entry from shared database store.");
            }
        }

        return elements;
    }

    /// <summary>
    /// Thin <see cref="IXmlRepository"/> adapter storing DataProtection keys via <see cref="IDataProtectionKeyStore"/>
    /// so active/standby nodes sharing PostgreSQL share a key ring.
    /// </summary>
    private sealed class SharedDataProtectionXmlRepository(IDataProtectionKeyStore store, ILogger? logger = null) : IXmlRepository
    {
        public IReadOnlyCollection<System.Xml.Linq.XElement> GetAllElements()
            => ParseDataProtectionXmlElements(store.GetAllXmlElements(), logger);

        public void StoreElement(System.Xml.Linq.XElement element, string friendlyName)
        {
            ArgumentNullException.ThrowIfNull(element);
            store.StoreXmlElement(element.ToString(System.Xml.Linq.SaveOptions.DisableFormatting), friendlyName);
        }
    }
}
