// <copyright file="GoogleLinkInOneGoTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// Verifies N89 one-go Google linking on login, 10-minute session password proof on Security,
/// distinct empty vs wrong password error texts, machine-owned choose-another-account UI,
/// and forgot-password reset commands (EN + VI).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class GoogleLinkInOneGoTests
{
    private string? _previousHubEnv;

    /// <summary>Saves hub environment before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>Restores hub environment after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHubEnv);
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>Pending Google link proof is single-use, expires after 10 minutes, and rejects stolen/tampered cookies.</summary>
    [Test]
    public void PendingGoogleLinkProofIsSingleUseExpiresAndRejectsTamperedProof()
    {
        var store = new AdminGoogleAuthStateStore(DataProtectionProvider.Create("test-n89"));
        var now = DateTimeOffset.UtcNow;
        var cookie = store.CreatePendingGoogleLink("sub-123", "host@example.com", emailVerified: true, nowUtc: now);

        Assert.That(store.TryPeekPendingGoogleLink(cookie, out var peeked, now), Is.True);
        Assert.That(peeked!.Subject, Is.EqualTo("sub-123"));

        // Expired proof is rejected.
        Assert.That(store.TryPeekPendingGoogleLink(cookie, out _, now + TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1)), Is.False);

        // Tampered / stolen proof from another protector fails.
        var otherStore = new AdminGoogleAuthStateStore(DataProtectionProvider.Create("other-key"));
        var foreignCookie = otherStore.CreatePendingGoogleLink("sub-123", "host@example.com", emailVerified: true, nowUtc: now);
        Assert.That(store.TryConsumePendingGoogleLink(foreignCookie, out _, now), Is.False);

        // Valid proof succeeds once, then cannot be replayed.
        Assert.That(store.TryConsumePendingGoogleLink(cookie, out var consumed, now), Is.True);
        Assert.That(consumed!.Subject, Is.EqualTo("sub-123"));
        Assert.That(store.TryConsumePendingGoogleLink(cookie, out _, now), Is.False);
    }

    /// <summary>One-go link binds only the authenticated admin, writes an audit entry, and never overwrites an existing link.</summary>
    [Test]
    public async Task CompleteLoginPageGoogleLinkBindsSafelyAndNeverReplacesExistingLinkAsync()
    {
        var users = new InMemoryAdminUserRepository();
        var externalLogins = new InMemoryAdminUserExternalLoginRepository(users);
        var audit = new RecordingAuditRepository();
        var store = new AdminGoogleAuthStateStore(DataProtectionProvider.Create("test-n89-bind"));

        var alice = new AdminUser { Id = Guid.NewGuid(), LoginName = "alice", NormalizedLoginName = "ALICE", Roles = AdminRoles.Administrator, PasswordHash = "h", SecurityStamp = "s1" };
        var bob = new AdminUser { Id = Guid.NewGuid(), LoginName = "bob", NormalizedLoginName = "BOB", Roles = AdminRoles.Administrator, PasswordHash = "h", SecurityStamp = "s2" };
        await users.AddAsync(alice).ConfigureAwait(false);
        await users.AddAsync(bob).ConfigureAwait(false);

        var service = CreateGoogleAuthService(users, externalLogins, store, audit);
        var proof = store.CreatePendingGoogleLink("sub-alice", "alice@example.com", emailVerified: true);

        var first = await service.CompleteLoginPageGoogleLinkAsync(alice.Id, proof).ConfigureAwait(false);
        Assert.That(first.Succeeded, Is.True);
        Assert.That(first.StatusCode, Is.EqualTo("linked"));
        Assert.That((await externalLogins.GetByUserIdAsync(alice.Id, ExternalLoginProviders.Google).ConfigureAwait(false))?.ProviderSubject, Is.EqualTo("sub-alice"));
        Assert.That(audit.Entries.Any(e => e.Operation == "admin_auth_google_linked" && e.Outcome == "Succeeded" && e.PrincipalId == alice.Id.ToString()), Is.True);

        // Used-up proof cannot link Bob.
        var replay = await service.CompleteLoginPageGoogleLinkAsync(bob.Id, proof).ConfigureAwait(false);
        Assert.That(replay.Succeeded, Is.False);
        Assert.That(replay.StatusCode, Is.EqualTo("invalid_or_expired_proof"));

        // Alice already has a link: a new proof must NOT silently replace it, AND must cancel the pending link.
        var secondProof = store.CreatePendingGoogleLink("sub-other", "other@example.com", emailVerified: true);
        var replaceAttempt = await service.CompleteLoginPageGoogleLinkAsync(alice.Id, secondProof).ConfigureAwait(false);
        Assert.That(replaceAttempt.Succeeded, Is.False);
        Assert.That(replaceAttempt.StatusCode, Is.EqualTo("already_linked"));
        Assert.That((await externalLogins.GetByUserIdAsync(alice.Id, ExternalLoginProviders.Google).ConfigureAwait(false))?.ProviderSubject, Is.EqualTo("sub-alice"));
        Assert.That(store.TryPeekPendingGoogleLink(secondProof, out _), Is.False);
    }

    /// <summary>Two admins in one browser: when admin 1 fails with already_linked or ineligible, pending link is cancelled and cookie is deleted so admin 2 cannot be linked.</summary>
    [Test]
    public async Task TwoAdminsInOneBrowser_IneligibleOrAlreadyLinkedCancelsPendingLinkAndClearsCookieAsync()
    {
        var users = new InMemoryAdminUserRepository();
        var externalLogins = new InMemoryAdminUserExternalLoginRepository(users);
        var audit = new RecordingAuditRepository();
        var store = new AdminGoogleAuthStateStore(DataProtectionProvider.Create("test-n89-two-admins"));

        var admin1 = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin1", NormalizedLoginName = "ADMIN1", Roles = AdminRoles.Administrator, PasswordHash = "h", SecurityStamp = "s1" };
        var disabledAdmin = new AdminUser { Id = Guid.NewGuid(), LoginName = "disabled", NormalizedLoginName = "DISABLED", Roles = AdminRoles.Administrator, IsDisabled = true, PasswordHash = "h", SecurityStamp = "s2" };
        var admin2 = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin2", NormalizedLoginName = "ADMIN2", Roles = AdminRoles.Administrator, PasswordHash = "h", SecurityStamp = "s3" };
        await users.AddAsync(admin1).ConfigureAwait(false);
        await users.AddAsync(disabledAdmin).ConfigureAwait(false);
        await users.AddAsync(admin2).ConfigureAwait(false);
        await externalLogins.BindDirectAsync(admin1.Id, ExternalLoginProviders.Google, "sub-existing", "existing@example.com", admin1.Id).ConfigureAwait(false);

        var http1 = new DefaultHttpContext();
        http1.Request.Scheme = "http";
        http1.Request.Host = new HostString("127.0.0.1", 8095);
        var service1 = CreateGoogleAuthService(users, externalLogins, store, audit);
        var proof1 = store.CreatePendingGoogleLink("sub-1", "one@example.com", emailVerified: true);

        var res1 = await service1.CompleteLoginPageGoogleLinkAsync(admin1.Id, proof1, http1).ConfigureAwait(false);
        Assert.That(res1.Succeeded, Is.False);
        Assert.That(res1.StatusCode, Is.EqualTo("already_linked"));
        Assert.That(http1.Response.Headers.SetCookie.ToString(), Does.Contain(AdminAuthenticationDefaults.PendingGoogleLinkCookieName + "=;"));
        Assert.That(store.TryPeekPendingGoogleLink(proof1, out _), Is.False);

        // Second admin signing in later in the same browser cannot inherit the cancelled proof.
        var res2 = await service1.CompleteLoginPageGoogleLinkAsync(admin2.Id, proof1, http1).ConfigureAwait(false);
        Assert.That(res2.Succeeded, Is.False);
        Assert.That(res2.StatusCode, Is.EqualTo("invalid_or_expired_proof"));
        Assert.That(await externalLogins.GetByUserIdAsync(admin2.Id, ExternalLoginProviders.Google).ConfigureAwait(false), Is.Null);

        // Ineligible (disabled) admin also cancels pending link and deletes the cookie.
        var http2 = new DefaultHttpContext();
        http2.Request.Scheme = "http";
        http2.Request.Host = new HostString("127.0.0.1", 8095);
        var service2 = CreateGoogleAuthService(users, externalLogins, store, audit);
        var proof2 = store.CreatePendingGoogleLink("sub-2", "two@example.com", emailVerified: true);

        var resDisabled = await service2.CompleteLoginPageGoogleLinkAsync(disabledAdmin.Id, proof2, http2).ConfigureAwait(false);
        Assert.That(resDisabled.Succeeded, Is.False);
        Assert.That(resDisabled.StatusCode, Is.EqualTo("ineligible"));
        Assert.That(http2.Response.Headers.SetCookie.ToString(), Does.Contain(AdminAuthenticationDefaults.PendingGoogleLinkCookieName + "=;"));
        Assert.That(store.TryPeekPendingGoogleLink(proof2, out _), Is.False);

        var res2AfterDisabled = await service2.CompleteLoginPageGoogleLinkAsync(admin2.Id, proof2, http2).ConfigureAwait(false);
        Assert.That(res2AfterDisabled.Succeeded, Is.False);
        Assert.That(res2AfterDisabled.StatusCode, Is.EqualTo("invalid_or_expired_proof"));
        Assert.That(await externalLogins.GetByUserIdAsync(admin2.Id, ExternalLoginProviders.Google).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Choose another Google account over HubRelay forwards chooseAccount=true and prompt=select_account to /api/admin-auth/start.</summary>
    [Test]
    public async Task HubRelayStartAsync_ForwardsChooseAccountAndSelectAccountPromptAsync()
    {
        var users = new InMemoryAdminUserRepository();
        var externalLogins = new InMemoryAdminUserExternalLoginRepository(users);
        var audit = new RecordingAuditRepository();
        var store = new AdminGoogleAuthStateStore(DataProtectionProvider.Create("test-n89-hub-choose"));

        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async req =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync().ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"relayStartUrl":"https://hub.example.test/auth/start/123"}""", System.Text.Encoding.UTF8, "application/json"),
            };
        });
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(new HttpClient(handler));

        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("127.0.0.1", 8095);
        httpContext.Request.QueryString = new QueryString("?chooseAccount=1");

        var service = CreateGoogleAuthService(
            users,
            externalLogins,
            store,
            audit,
            mode: AdminGoogleSignInMode.HubRelay,
            hubOrigin: "https://hub.example.test",
            httpContext: httpContext,
            httpClientFactory: factory.Object);

        await service.StartAsync(httpContext, CancellationToken.None).ConfigureAwait(false);
        Assert.That(capturedBody, Is.Not.Null);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.That(doc.RootElement.GetProperty("chooseAccount").GetBoolean(), Is.True);
        Assert.That(doc.RootElement.GetProperty("prompt").GetString(), Is.EqualTo("select_account"));
    }

    /// <summary>10-minute session password proof expires after 10 minutes and rejects Google-only or Remember-Me-only sessions.</summary>
    [Test]
    public void SessionPasswordProofRequiresPasswordWithinTenMinutesAndRejectsRememberMeAlone()
    {
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", Roles = AdminRoles.Administrator, SecurityStamp = "s" };
        var pwdClaims = AdminLoginService.CreateClaims(user, usedSecondFactor: false, usedGoogle: false);
        var pwdPrincipal = new ClaimsPrincipal(new ClaimsIdentity(pwdClaims, "Cookies"));

        Assert.That(AdminLoginService.HasRecentPasswordProof(pwdPrincipal, DateTimeOffset.UtcNow), Is.True);
        Assert.That(AdminLoginService.HasRecentPasswordProof(pwdPrincipal, DateTimeOffset.UtcNow + TimeSpan.FromMinutes(11)), Is.False);

        var googleClaims = AdminLoginService.CreateClaims(user, usedSecondFactor: false, usedGoogle: true);
        var googlePrincipal = new ClaimsPrincipal(new ClaimsIdentity(googleClaims, "Cookies"));
        Assert.That(AdminLoginService.HasRecentPasswordProof(googlePrincipal, DateTimeOffset.UtcNow), Is.False);

        // Remember-Me session without fresh password timestamp is no proof.
        var legacyRememberMe = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.LoginName),
            new Claim(AdminAuthenticationDefaults.AuthenticationMethodClaimType, AdminAuthenticationDefaults.PasswordAuthenticationMethod),
        ], "Cookies"));
        Assert.That(AdminLoginService.HasRecentPasswordProof(legacyRememberMe, DateTimeOffset.UtcNow), Is.False);
    }

    /// <summary>Login page renders one-go link banner, machine-owned choose-another-account button, and forgot-password commands in EN and VI.</summary>
    [TestCase("en", "This Google account isn't linked yet.", "Choose another Google account", "Forgot your password?")]
    [TestCase("vi", "Tài khoản Google này chưa được liên kết.", "Chọn tài khoản Google khác", "Quên mật khẩu?")]
    public async Task LoginRendersPendingLinkBannerMachineOwnedChooseButtonAndForgotPasswordAsync(
        string lang,
        string expectedPendingText,
        string expectedChooseButton,
        string expectedForgotText)
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
        try
        {
            var users = new InMemoryAdminUserRepository();
            var admin = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, PasswordHash = "h", SecurityStamp = "s" };
            await users.AddAsync(admin).ConfigureAwait(false);
            var externalLogins = new InMemoryAdminUserExternalLoginRepository(users);
            var store = new AdminGoogleAuthStateStore(DataProtectionProvider.Create("test-n89-ui"));
            var pendingCookie = store.CreatePendingGoogleLink("sub-1", "test@example.com", emailVerified: true);

            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.ComponentFactories.AddStub<PageHelp>();
            RegisterLoginServices(ctx.Services, users, externalLogins, store, pendingCookie);
            ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://127.0.0.1:8095/login?error=google-not-linked");

            var cut = ctx.Render<Login>();
            Assert.That(cut.Find("#google-pending-link-note").TextContent, Does.Contain(expectedPendingText));
            var forgot = cut.Find("#forgot-password-help").TextContent;
            Assert.That(forgot, Does.Contain(expectedForgotText));
            Assert.That(forgot, Does.Contain("\"Start HNMO.bat\" --reset-admin-password"));
            Assert.That(forgot, Does.Contain("./start-hnmo.sh --reset-admin-password"));

            // Machine-owned refusal shows masked email + choose another Google account button.
            ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://127.0.0.1:8095/login?error=google-machine-owned&owner=o***%40g***.com");
            var machineCut = ctx.Render<Login>();
            Assert.That(machineCut.Find("#google-login-error").TextContent, Does.Contain("o***@g***.com"));
            var retryBtn = machineCut.Find("#google-retry-btn");
            Assert.That(retryBtn.TextContent.Trim(), Is.EqualTo(expectedChooseButton));
            Assert.That(retryBtn.GetAttribute("href"), Does.Contain("chooseAccount=1"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
        }
    }

    /// <summary>Security page skips password for linking within 10 minutes, keeps asking for unlink, and distinguishes empty vs wrong password.</summary>
    [Test]
    public async Task SecurityPageSkipsPasswordWithinTenMinutesForLinkAndDistinguishesEmptyVsWrongPasswordAsync()
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try
        {
            var users = new InMemoryAdminUserRepository();
            var hasher = new BCryptPasswordHasher();
            var admin = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, SecurityStamp = "s" };
            admin.PasswordHash = hasher.HashPassword(admin, "CorrectPassword123!");
            await users.AddAsync(admin).ConfigureAwait(false);
            var externalLogins = new InMemoryAdminUserExternalLoginRepository(users);
            var store = new AdminGoogleAuthStateStore(DataProtectionProvider.Create("test-n89-sec"));

            // 1. No recent password proof: empty vs wrong produce distinct messages.
            using (var ctx = new BunitContext())
            {
                ctx.JSInterop.Mode = JSRuntimeMode.Loose;
                ctx.ComponentFactories.AddStub<PageHelp>();
                RegisterSecurityServices(ctx.Services, users, externalLogins, store, admin, recentPasswordProof: false);
                var cut = ctx.Render<AccountSecurity>();
                Assert.That(cut.FindAll("#google-reauth-secret"), Has.Count.EqualTo(1));

                await cut.InvokeAsync(() => cut.Find("#google-link-btn").Click());
                var emptyMsg = cut.Find("#google-security-error").TextContent.Trim();
                Assert.That(emptyMsg, Is.EqualTo("Type the password you sign in to this panel with."));

                cut.Find("#google-reauth-secret").Change("WrongPassword!");
                await cut.InvokeAsync(() => cut.Find("#google-link-btn").Click());
                var wrongMsg = cut.Find("#google-security-error").TextContent.Trim();
                Assert.That(wrongMsg, Is.EqualTo("Incorrect password. Type the password you sign in to this panel with."));
                Assert.That(wrongMsg, Is.Not.EqualTo(emptyMsg));
            }

            // 2. Recent password proof (within 10 minutes): password box hidden for linking, and link button starts OAuth directly.
            using (var ctx = new BunitContext())
            {
                ctx.JSInterop.Mode = JSRuntimeMode.Loose;
                ctx.ComponentFactories.AddStub<PageHelp>();
                RegisterSecurityServices(ctx.Services, users, externalLogins, store, admin, recentPasswordProof: true);
                var cut = ctx.Render<AccountSecurity>();
                Assert.That(cut.FindAll("#google-reauth-secret"), Has.Count.EqualTo(0));
                Assert.That(cut.FindAll("#google-recent-proof-note"), Has.Count.EqualTo(1));
            }

            // 3. Linked account: unlink STILL shows password box even with recent password proof.
            await externalLogins.BindDirectAsync(admin.Id, ExternalLoginProviders.Google, "sub-1", "a@b.com", admin.Id).ConfigureAwait(false);
            using (var ctx = new BunitContext())
            {
                ctx.JSInterop.Mode = JSRuntimeMode.Loose;
                ctx.ComponentFactories.AddStub<PageHelp>();
                RegisterSecurityServices(ctx.Services, users, externalLogins, store, admin, recentPasswordProof: true);
                var cut = ctx.Render<AccountSecurity>();
                Assert.That(cut.FindAll("#google-reauth-secret"), Has.Count.EqualTo(1));
                Assert.That(cut.FindAll("#google-unlink-btn"), Has.Count.EqualTo(1));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
        }
    }

    private static AdminGoogleAuthService CreateGoogleAuthService(
        IAdminUserRepository users,
        IAdminUserExternalLoginRepository externalLogins,
        AdminGoogleAuthStateStore store,
        IAdminAuditRepository audit,
        AdminGoogleSignInMode mode = AdminGoogleSignInMode.Direct,
        string? hubOrigin = null,
        HttpContext? httpContext = null,
        IHttpClientFactory? httpClientFactory = null)
    {
        var services = new ServiceCollection();
        var dp = DataProtectionProvider.Create("test-n89-svc");
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var hasher = new BCryptPasswordHasher();
        var options = Options.Create(new AdminPanelAuthOptions
        {
            Google = new AdminGoogleAuthOptions
            {
                Mode = mode,
                HubBaseUrlOverride = hubOrigin,
                AllowTestOverrides = hubOrigin is not null,
                ClientId = "cid.apps.googleusercontent.com",
                ClientSecret = "csecret",
            },
        });
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(dp);
        services.AddSingleton(protector);
        services.AddSingleton<IPasswordHasher<AdminUser>>(hasher);
        services.AddSingleton(options);
        services.AddSingleton(users);
        services.AddSingleton(externalLogins);
        services.AddSingleton(audit);
        services.AddSingleton(store);
        services.AddSingleton(new BootstrapAdminUserProvider(options, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance));
        services.AddSingleton<SignInTicketService>();
        services.AddSingleton<TrustedBrowserService>();
        services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContext });
        services.AddSingleton<IHttpClientFactory>(httpClientFactory ?? Mock.Of<IHttpClientFactory>());
        services.AddScoped<AdminUserStore>();
        services.AddScoped<IUserStore<AdminUser>>(sp => sp.GetRequiredService<AdminUserStore>());
        services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        services.AddScoped<AdminLoginService>();
        services.AddScoped<AdminGoogleAuthService>();
        return services.BuildServiceProvider().GetRequiredService<AdminGoogleAuthService>();
    }

    private static void RegisterLoginServices(
        IServiceCollection services,
        IAdminUserRepository users,
        IAdminUserExternalLoginRepository externalLogins,
        AdminGoogleAuthStateStore store,
        string pendingGoogleLinkCookie)
    {
        var audit = new RecordingAuditRepository();
        var dp = DataProtectionProvider.Create("t-login");
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var hasher = new BCryptPasswordHasher();
        var options = Options.Create(new AdminPanelAuthOptions
        {
            Google = new AdminGoogleAuthOptions
            {
                Mode = AdminGoogleSignInMode.Direct,
                ClientId = "cid.apps.googleusercontent.com",
                ClientSecret = "csecret",
            },
        });

        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("127.0.0.1", 8095);
        httpContext.Request.Headers.Cookie = $"{AdminAuthenticationDefaults.PendingGoogleLinkCookieName}={pendingGoogleLinkCookie}";

        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(dp);
        services.AddSingleton(protector);
        services.AddSingleton<IPasswordHasher<AdminUser>>(hasher);
        services.AddSingleton(options);
        services.AddSingleton(users);
        services.AddSingleton(externalLogins);
        services.AddSingleton<IAdminAuditRepository>(audit);
        services.AddSingleton(store);
        services.AddSingleton(new BootstrapAdminUserProvider(options, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance));
        services.AddSingleton<AdminUserAvailabilityService>();
        services.AddSingleton<SignInTicketService>();
        services.AddSingleton<TrustedBrowserService>();
        services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContext });
        services.AddSingleton<IHttpClientFactory>(Mock.Of<IHttpClientFactory>());
        services.AddScoped<AdminUserStore>();
        services.AddScoped<IUserStore<AdminUser>>(sp => sp.GetRequiredService<AdminUserStore>());
        services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        services.AddScoped<AdminLoginService>();
        services.AddScoped<AdminGoogleAuthService>();
        services.AddSingleton<AdminPrincipalValidator>();
        services.AddSingleton(new AdminAuditSettings());
        services.AddScoped<AdminAuthenticationStateProvider>();
        services.AddSingleton<AuthenticationStateProvider>(new StubAuthStateProvider(new ClaimsPrincipal(new ClaimsIdentity())));
        services.AddSingleton<IToastService>(Mock.Of<IToastService>());
        services.AddSingleton<IModalService>(Mock.Of<IModalService>());
    }

    private static void RegisterSecurityServices(
        IServiceCollection services,
        IAdminUserRepository users,
        IAdminUserExternalLoginRepository externalLogins,
        AdminGoogleAuthStateStore store,
        AdminUser user,
        bool recentPasswordProof)
    {
        var audit = new RecordingAuditRepository();
        var dp = DataProtectionProvider.Create("t-sec");
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var hasher = new BCryptPasswordHasher();
        var options = Options.Create(new AdminPanelAuthOptions
        {
            Google = new AdminGoogleAuthOptions
            {
                Mode = AdminGoogleSignInMode.Direct,
                ClientId = "cid.apps.googleusercontent.com",
                ClientSecret = "csecret",
            },
        });

        var claims = AdminLoginService.CreateClaims(user, usedSecondFactor: false, usedGoogle: !recentPasswordProof);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies"));

        var httpContext = new DefaultHttpContext { User = principal };
        httpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("127.0.0.1", 8095);

        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(dp);
        services.AddSingleton(protector);
        services.AddSingleton<IPasswordHasher<AdminUser>>(hasher);
        services.AddSingleton(options);
        services.AddSingleton(users);
        services.AddSingleton(externalLogins);
        services.AddSingleton<IAdminAuditRepository>(audit);
        services.AddSingleton(store);
        services.AddSingleton(new BootstrapAdminUserProvider(options, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance));
        services.AddSingleton<AdminUserAvailabilityService>();
        services.AddSingleton<SignInTicketService>();
        services.AddSingleton<TrustedBrowserService>();
        services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContext });
        services.AddSingleton<IHttpClientFactory>(Mock.Of<IHttpClientFactory>());
        services.AddScoped<AdminUserStore>();
        services.AddScoped<IUserStore<AdminUser>>(sp => sp.GetRequiredService<AdminUserStore>());
        services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        services.AddScoped<AdminLoginService>();
        services.AddScoped<AdminGoogleAuthService>();
        services.AddSingleton<AdminPrincipalValidator>();
        services.AddSingleton(new AdminAuditSettings());
        services.AddScoped<AdminAuthenticationStateProvider>();
        services.AddScoped<AuthenticationStateProvider>(_ => new StubAuthStateProvider(principal));
        services.AddScoped<CurrentAdminUserService>();
        services.AddScoped<AuthenticatorSetupService>();
        services.AddScoped<NavigationHistory>();
        services.AddSingleton<IToastService>(Mock.Of<IToastService>());
        services.AddSingleton<IModalService>(Mock.Of<IModalService>());
    }

    private sealed class StubAuthStateProvider(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
            => Task.FromResult(new AuthenticationState(user));
    }

    private sealed class RecordingAuditRepository : IAdminAuditRepository
    {
        public List<AdminAuditEntry> Entries { get; } = [];

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
        {
            this.Entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        public ValueTask CompleteAsync(Guid id, string outcome, string? detailsJson = null, CancellationToken cancellationToken = default)
        {
            var entry = this.Entries.FirstOrDefault(e => e.Id == id);
            if (entry is not null)
            {
                entry.Outcome = outcome;
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this.Entries.FirstOrDefault(e => e.Id == id));

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int skip = 0, int take = 100, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<AdminAuditEntry> items = this.Entries.Skip(skip).Take(take).ToList();
            return ValueTask.FromResult((items, this.Entries.Count));
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request);
    }
}
