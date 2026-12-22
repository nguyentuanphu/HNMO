// <copyright file="DeepLinkReturnUrlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Net;
using System.Net.Http;
using System.Reflection;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// Verifies deep-link routes for the Hub link page (<c>/host-profile</c>, D6) and the event timetable
/// (<c>/timetable</c>, D7): unauthenticated requests redirect to <c>/login?returnUrl=...</c>, and
/// signing in returns the user to the requested route.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DeepLinkReturnUrlTests
{
    private string? _previousHubEnv;

    /// <summary>Sets up host environment before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>Restores host environment after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHubEnv);
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>
    /// Both <see cref="HostProfile"/> (<c>/host-profile</c>) and <see cref="Timetable"/> (<c>/timetable</c>)
    /// declare their routes, require <see cref="AdminPolicies.Administrator"/>, and redirect unauthenticated
    /// visitors to <c>login?returnUrl=...</c>.
    /// </summary>
    /// <param name="pageType">The Razor page component type.</param>
    /// <param name="expectedRoute">The expected relative route.</param>
    [TestCase(typeof(HostProfile), "host-profile")]
    [TestCase(typeof(Timetable), "timetable")]
    public void UnauthenticatedDeepLinkRedirectsToLoginWithReturnUrl(Type pageType, string expectedRoute)
    {
        var routeAttr = pageType.GetCustomAttribute<RouteAttribute>();
        Assert.That(routeAttr, Is.Not.Null);
        Assert.That(routeAttr!.Template, Is.EqualTo($"/{expectedRoute}"));

        var authAttrs = pageType.GetCustomAttributes<AuthorizeAttribute>(inherit: false).ToArray();
        Assert.That(authAttrs.Any(a => a.Policy == AdminPolicies.Administrator), Is.True);

        using var ctx = new BunitContext();
        var nav = ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"http://127.0.0.1:8095/{expectedRoute}");

        ctx.Render<RedirectToLogin>();

        Assert.That(nav.Uri, Is.EqualTo($"http://127.0.0.1:8095/login?returnUrl={expectedRoute}"));
        Assert.That(ReturnUrlValidator.GetSafeReturnUrl(expectedRoute, "http://127.0.0.1:8095/"), Is.EqualTo(expectedRoute));
    }

    /// <summary>
    /// Signing in via password on <see cref="Login"/> with <c>?returnUrl=host-profile</c> or <c>?returnUrl=timetable</c>
    /// preserves the Google sign-in <c>returnUrl</c> link and navigates back to the requested deep-link route.
    /// </summary>
    /// <param name="expectedRoute">The requested deep-link relative route.</param>
    /// <returns>The async test task.</returns>
    [TestCase("host-profile")]
    [TestCase("timetable")]
    public async Task LoginPreservesReturnUrlAcrossPasswordAndGoogleLinksAsync(string expectedRoute)
    {
        var users = new InMemoryAdminUserRepository();
        var hasher = new BCryptPasswordHasher();
        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "admin",
            NormalizedLoginName = "ADMIN",
            Roles = AdminRoles.Administrator,
            SecurityStamp = "stamp-1",
        };
        user.PasswordHash = hasher.HashPassword(user, "correct-horse-battery-staple");
        await users.AddAsync(user).ConfigureAwait(false);

        using var ctx = CreateLoginContext(users, hasher);
        var authModule = ctx.JSInterop.SetupModule(AdminAuthenticationDefaults.AuthScriptPath);
        authModule.Setup<bool>("signIn", _ => true).SetResult(true);

        var nav = ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"http://127.0.0.1:8095/login?returnUrl={expectedRoute}");

        var cut = ctx.Render<Login>();
        var googleHref = cut.Find("#google-signin-btn").GetAttribute("href");
        Assert.That(googleHref, Is.EqualTo($"auth/google/start?returnUrl={expectedRoute}"));

        cut.Find("#login-name").Change("admin");
        cut.Find("#login-password").Change("correct-horse-battery-staple");
        await cut.Find("form").SubmitAsync().ConfigureAwait(false);

        cut.WaitForState(() => nav.Uri == $"http://127.0.0.1:8095/{expectedRoute}", TimeSpan.FromSeconds(5));
        Assert.That(nav.Uri, Is.EqualTo($"http://127.0.0.1:8095/{expectedRoute}"));
    }

    private static BunitContext CreateLoginContext(InMemoryAdminUserRepository users, BCryptPasswordHasher hasher)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.ComponentFactories.AddStub<PageHelp>();
        var dp = new EphemeralDataProtectionProvider();
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var options = Options.Create(new AdminPanelAuthOptions
        {
            Google = new AdminGoogleAuthOptions
            {
                Mode = AdminGoogleSignInMode.Direct,
                ClientId = "cid.apps.googleusercontent.com",
                ClientSecret = "csecret",
            },
        });
        var bootstrap = new BootstrapAdminUserProvider(options, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance);
        var availability = new AdminUserAvailabilityService(users, bootstrap);
        var stateStore = new AdminGoogleAuthStateStore(dp);
        var ext = new InMemoryAdminUserExternalLoginRepository(users);

        var defaultHttp = new DefaultHttpContext();
        defaultHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
        defaultHttp.Request.Host = new HostString("127.0.0.1", 8095);

        ctx.Services.AddSingleton<IDataProtectionProvider>(dp);
        ctx.Services.AddSingleton<IAdminUserRepository>(users);
        ctx.Services.AddSingleton<IAdminUserExternalLoginRepository>(ext);
        ctx.Services.AddSingleton(options);
        ctx.Services.AddSingleton(protector);
        ctx.Services.AddSingleton<IPasswordHasher<AdminUser>>(hasher);
        ctx.Services.AddSingleton(bootstrap);
        ctx.Services.AddSingleton(availability);
        ctx.Services.AddSingleton<SignInTicketService>();
        ctx.Services.AddSingleton<TrustedBrowserService>();
        ctx.Services.AddSingleton(stateStore);
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = defaultHttp });
        ctx.Services.AddScoped<AdminUserStore>();
        ctx.Services.AddScoped<IUserStore<AdminUser>>(sp => sp.GetRequiredService<AdminUserStore>());
        ctx.Services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        ctx.Services.AddScoped<AdminLoginService>();
        ctx.Services.AddSingleton<AdminPrincipalValidator>();
        ctx.Services.AddSingleton(new AdminAuditSettings());
        ctx.Services.AddScoped<AdminAuthenticationStateProvider>();
        ctx.Services.AddSingleton<IHttpClientFactory>(Mock.Of<IHttpClientFactory>());
        ctx.Services.AddScoped<AdminGoogleAuthService>();
        return ctx;
    }
}
