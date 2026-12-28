// <copyright file="AdminGoogleUiTests.cs" company="HNMO">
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
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authentication.Cookies;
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
/// bUnit UI tests for AdminPanel Google Sign-In on <see cref="Login"/>, <see cref="AccountSecurity"/>,
/// <see cref="AdminUsers"/>, <see cref="TeamPermissions"/>, and <see cref="HostSettingsPage"/> (EN/VI + K3 + fallback).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminGoogleUiTests
{
    private const string AdminPath = "/admin-secret01";
    private string? _previousHubEnv;

    /// <summary>Saves hub environment before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>Restores hub environment after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHubEnv);
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>
    /// <see cref="Login"/> renders both "Continue with Google" and the local username/password form when enabled,
    /// renders EN/VI errors safely, and keeps the local form ready when Google/Hub is disabled.
    /// </summary>
    [Test]
    public async Task LoginRendersGoogleAndFallbackFormInEnglishAndVietnameseAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, PasswordHash = "x", SecurityStamp = "s" }).ConfigureAwait(false);

        using var ctx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Direct, errorCode: "google-not-linked");
        var cut = ctx.Render<Login>();
        Assert.That(cut.FindAll("#google-signin-btn"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#google-signin-btn").GetAttribute("href"), Does.Contain("auth/google/start"));
        Assert.That(cut.FindAll("#login-name"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#login-password"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#google-login-error").TextContent, Does.Contain("not linked").IgnoreCase);

        // Vietnamese alert & CTA
        var prevUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var viCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Direct, errorCode: "google-unavailable");
            var viCut = viCtx.Render<Login>();
            Assert.That(viCut.Find("#google-signin-btn").TextContent, Does.Contain("Google"));
            Assert.That(viCut.Find("#google-login-error").TextContent, Does.Contain("Google"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUi;
        }

        // Offline / Off mode keeps password form primary and removes Google CTA
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        using var offCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Disabled, errorCode: null);
        var offCut = offCtx.Render<Login>();
        Assert.That(offCut.FindAll("#google-signin-btn"), Is.Empty);
        Assert.That(offCut.FindAll("#login-name"), Has.Count.EqualTo(1));
        Assert.That(offCut.FindAll("#login-password"), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Verifies that all new Google callback error codes render clear English and Vietnamese messages inside
    /// <c>#google-login-error</c>, along with a visible <c>Try again</c> / <c>Thử lại</c> button preserving
    /// <c>returnUrl</c> when Google Sign-In is available.
    /// </summary>
    [Test]
    public async Task LoginRendersAllGoogleCallbackErrorsAndTryAgainButtonInEnAndViAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, PasswordHash = "x", SecurityStamp = "s" }).ConfigureAwait(false);

        var codes = new[]
        {
            "google-cookie-missing",
            "google-session-expired",
            "google-state-mismatch",
            "google-origin-mismatch",
            "google-missing-code",
            "google-exchange-failed",
        };

        var prevUi = CultureInfo.CurrentUICulture;
        try
        {
            var enMessages = new HashSet<string>(StringComparer.Ordinal);
            foreach (var code in codes)
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                using var enCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Direct, errorCode: code);
                enCtx.Services.GetRequiredService<NavigationManager>().NavigateTo($"http://127.0.0.1/login?error={Uri.EscapeDataString(code)}&returnUrl=users");
                var enCut = enCtx.Render<Login>();
                var enAlert = enCut.Find("#google-login-error");
                var enRetry = enAlert.QuerySelector("#google-retry-btn");
                Assert.That(enRetry, Is.Not.Null, $"Expected #google-retry-btn for {code} in EN.");
                Assert.That(enRetry!.TextContent.Trim(), Is.EqualTo("Try again"));
                Assert.That(enRetry.GetAttribute("href"), Is.EqualTo("auth/google/start?returnUrl=users"));
                enMessages.Add(enAlert.TextContent.Trim());
            }

            Assert.That(enMessages, Has.Count.EqualTo(codes.Length), "Each Google error code must map to a distinct EN message.");

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var viMessages = new HashSet<string>(StringComparer.Ordinal);
            foreach (var code in codes)
            {
                using var viCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Direct, errorCode: code);
                viCtx.Services.GetRequiredService<NavigationManager>().NavigateTo($"http://127.0.0.1/login?error={Uri.EscapeDataString(code)}&returnUrl=users");
                var viCut = viCtx.Render<Login>();
                var viAlert = viCut.Find("#google-login-error");
                var viRetry = viAlert.QuerySelector("#google-retry-btn");
                Assert.That(viRetry, Is.Not.Null, $"Expected #google-retry-btn for {code} in VI.");
                Assert.That(viRetry!.TextContent.Trim(), Is.EqualTo("Thử lại"));
                Assert.That(viRetry.GetAttribute("href"), Is.EqualTo("auth/google/start?returnUrl=users"));
                viMessages.Add(viAlert.TextContent.Trim());
            }

            Assert.That(viMessages, Has.Count.EqualTo(codes.Length), "Each Google error code must map to a distinct VI message.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUi;
        }

        // Disabled mode keeps error alert visible without rendering retry button
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        using var offCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Disabled, errorCode: "google-unavailable");
        var offCut = offCtx.Render<Login>();
        Assert.That(offCut.FindAll("#google-login-error"), Has.Count.EqualTo(1));
        Assert.That(offCut.FindAll("#google-retry-btn"), Is.Empty);
    }

    /// <summary>
    /// Stage 2 (1.0.8): Default <see cref="AdminGoogleSignInMode.Auto"/> with live HTTPS Hub renders the primary
    /// Hub relay CTA (<c>"Sign in with Google (HNMO Hub)"</c> / <c>"Đăng nhập Google (HNMO Hub)"</c>) plus the
    /// EN/VI offline password fallback note, and hides them cleanly when <c>HNMO_DEVELOPER_HUB=off</c>.
    /// </summary>
    [Test]
    public async Task LoginShowsDefaultSignInWithGoogleHubButtonInEnglishAndVietnameseAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hnmo.au");
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, PasswordHash = "x", SecurityStamp = "s" }).ConfigureAwait(false);

        using var enCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Auto, errorCode: null);
        var enCut = enCtx.Render<Login>();
        Assert.That(enCut.Find("#google-signin-btn").TextContent, Does.Contain("Sign in with Google (HNMO Hub)"));
        Assert.That(enCut.Find("#hub-offline-fallback-note").TextContent, Does.Contain("HNMO Hub").And.Contain("username and password"));

        var prevUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var viCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Auto, errorCode: null);
            var viCut = viCtx.Render<Login>();
            Assert.That(viCut.Find("#google-signin-btn").TextContent, Does.Contain("Đăng nhập Google (HNMO Hub)"));
            Assert.That(viCut.Find("#hub-offline-fallback-note").TextContent, Does.Contain("HNMO Hub").And.Contain("mật khẩu"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUi;
        }

        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        using var offCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Auto, errorCode: null);
        var offCut = offCtx.Render<Login>();
        Assert.That(offCut.FindAll("#google-signin-btn"), Is.Empty);
        Assert.That(offCut.FindAll("#hub-offline-fallback-note"), Is.Empty);
    }

    /// <summary>
    /// Upgrade UI verification: a pre-1.0.8 host whose <c>HostSettings</c> omits <c>AdminGoogleSignInMode</c>
    /// keeps <c>Auto</c>, renders both the Hub Google button and the EN/VI Hub-offline fallback note, and keeps
    /// the local password login inputs accessible.
    /// </summary>
    [Test]
    public async Task UpgradeHostWithoutAdminGoogleSettingShowsHubCtaAndOfflineFallbackNoteInEnAndViAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hnmo.au");
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, PasswordHash = "x", SecurityStamp = "s" }).ConfigureAwait(false);
        var upgradedHostSettings = new FakeHostSettingsService { SettingsToReturn = new HostSettings { AdminGoogleSignInMode = string.Empty } };

        using var enCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Auto, errorCode: null, hostSettingsOverride: upgradedHostSettings);
        var enCut = enCtx.Render<Login>();
        Assert.That(enCut.FindAll("#google-signin-btn"), Has.Count.EqualTo(1));
        Assert.That(enCut.Find("#hub-offline-fallback-note").TextContent, Does.Contain("HNMO Hub"));
        Assert.That(enCut.FindAll("#login-name"), Has.Count.EqualTo(1));
        Assert.That(enCut.FindAll("#login-password"), Has.Count.EqualTo(1));

        var prevUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var viCtx = CreateLoginContext(users, mode: AdminGoogleSignInMode.Auto, errorCode: null, hostSettingsOverride: upgradedHostSettings);
            var viCut = viCtx.Render<Login>();
            Assert.That(viCut.Find("#hub-offline-fallback-note").TextContent, Does.Contain("HNMO Hub").And.Contain("mật khẩu"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUi;
        }
    }

    /// <summary>
    /// <see cref="AccountSecurity"/> requires current password or 6-digit TOTP before linking or unlinking Google,
    /// displays masked linked email, and rotates security stamp on unlink.
    /// </summary>
    [Test]
    public async Task AccountSecurityRequiresReauthBeforeLinkOrUnlinkAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ctx.ComponentFactories.AddStub<PageHelp>();

        var dp = new EphemeralDataProtectionProvider();
        var hasher = new BCryptPasswordHasher();
        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "alice",
            NormalizedLoginName = "ALICE",
            Roles = AdminRoles.Operator,
            SecurityStamp = "stamp-1",
        };
        user.PasswordHash = hasher.HashPassword(user, "a-very-long-test-password");
        await users.AddAsync(user).ConfigureAwait(false);
        await ext.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-alice", "alice@example.com", user.Id).ConfigureAwait(false);

        RegisterSecurityServices(ctx, users, ext, dp, hasher, user);

        var cut = ctx.Render<AccountSecurity>();
        Assert.That(cut.FindAll("#google-security-card"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#google-linked-email").TextContent, Does.Contain("***@example.com"));

        // Unlink without re-auth is refused
        cut.Find("#google-unlink-btn").Click();
        cut.Find("#google-unlink-confirm-btn").Click();
        Assert.That(await ext.GetByUserIdAsync(user.Id).ConfigureAwait(false), Is.Not.Null, "Unlink must require password or TOTP.");

        // Unlink with valid password succeeds and rotates SecurityStamp
        cut.Find("#google-reauth-secret").Change("a-very-long-test-password");
        cut.Find("#google-unlink-btn").Click();
        cut.Find("#google-unlink-confirm-btn").Click();
        Assert.That(await ext.GetByUserIdAsync(user.Id).ConfigureAwait(false), Is.Null);
        var refreshed = await users.GetByIdAsync(user.Id).ConfigureAwait(false);
        Assert.That(refreshed!.SecurityStamp, Is.Not.EqualTo("stamp-1"));
    }

    /// <summary>L3: <see cref="Login"/> renders distinct EN/VI messages for Hub <c>account-disabled</c> and <c>machine-owned</c> errors.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task LoginRendersHubAccountDisabledAndMachineOwnedMessagesInEnAndViAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hnmo.au");
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, PasswordHash = "x", SecurityStamp = "s" }).ConfigureAwait(false);

        var prevUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var disabledCtx = CreateLoginContext(users, AdminGoogleSignInMode.HubRelay, errorCode: "google-hub-account-disabled"))
            {
                var msg = disabledCtx.Render<Login>().Find("#google-login-error").TextContent;
                Assert.That(msg, Does.Contain("This HNMO Hub / Google account is disabled"));
                Assert.That(msg, Does.Not.Contain("google-hub-account-disabled"));
            }

            using (var ownedCtx = CreateLoginContext(users, AdminGoogleSignInMode.HubRelay, errorCode: "google-machine-owned"))
            {
                var msg = ownedCtx.Render<Login>().Find("#google-login-error").TextContent;
                Assert.That(msg, Does.Contain("This machine is already linked to a different HNMO Hub account"));
                Assert.That(msg, Does.Not.Contain("google-machine-owned"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var viDisabledCtx = CreateLoginContext(users, AdminGoogleSignInMode.HubRelay, errorCode: "google-hub-account-disabled"))
            {
                Assert.That(viDisabledCtx.Render<Login>().Find("#google-login-error").TextContent, Does.Contain("Tài khoản HNMO Hub / Google này đã bị vô hiệu hóa"));
            }

            using (var viOwnedCtx = CreateLoginContext(users, AdminGoogleSignInMode.HubRelay, errorCode: "google-machine-owned"))
            {
                Assert.That(viOwnedCtx.Render<Login>().Find("#google-login-error").TextContent, Does.Contain("Máy này đã được liên kết với một tài khoản HNMO Hub khác"));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUi;
        }
    }

    /// <summary>Security review MEDIUM #2: <see cref="AccountSecurity"/> maps Hub refusal codes in EN and VI.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AccountSecurityRendersHubRefusalMessagesInEnAndViAsync()
    {
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);
        var dp = new EphemeralDataProtectionProvider();
        var hasher = new BCryptPasswordHasher();
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "linkhost", NormalizedLoginName = "LINKHOST", Roles = AdminRoles.Administrator, SecurityStamp = "s1" };
        user.PasswordHash = hasher.HashPassword(user, "a-very-long-test-password");
        await users.AddAsync(user).ConfigureAwait(false);

        var prevUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var enCtx = new BunitContext())
            {
                enCtx.JSInterop.Mode = JSRuntimeMode.Loose;
                enCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
                enCtx.ComponentFactories.AddStub<PageHelp>();
                RegisterSecurityServices(enCtx, users, ext, dp, hasher, user);
                enCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://127.0.0.1/account/security?error=google-hub-account-disabled");
                Assert.That(enCtx.Render<AccountSecurity>().Find("#google-security-error").TextContent, Does.Contain("This HNMO Hub / Google account is disabled"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var viCtx = new BunitContext())
            {
                viCtx.JSInterop.Mode = JSRuntimeMode.Loose;
                viCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
                viCtx.ComponentFactories.AddStub<PageHelp>();
                RegisterSecurityServices(viCtx, users, ext, dp, hasher, user);
                viCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://127.0.0.1/account/security?error=google-machine-owned");
                Assert.That(viCtx.Render<AccountSecurity>().Find("#google-security-error").TextContent, Does.Contain("Máy này đã được liên kết với một tài khoản HNMO Hub khác"));
            }

            // i522: Login, AccountSecurity, and FormatMachineOwnedMessage show maskedEmail + signInMethods in EN/VI, falling back when absent.
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            using (var enLoginOwned = CreateLoginContext(users, AdminGoogleSignInMode.HubRelay, errorCode: null))
            {
                enLoginOwned.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1/login?error=google-machine-owned&owner=h***%40gmail.com&methods=google");
                var msg = enLoginOwned.Render<Login>().Find("#google-login-error").TextContent;
                Assert.That(msg, Does.Contain("h***@gmail.com").And.Contain("Google sign-in"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using (var viSecOwned = new BunitContext())
            {
                viSecOwned.JSInterop.Mode = JSRuntimeMode.Loose;
                viSecOwned.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
                viSecOwned.ComponentFactories.AddStub<PageHelp>();
                RegisterSecurityServices(viSecOwned, users, ext, dp, hasher, user);
                viSecOwned.Services.GetRequiredService<NavigationManager>()
                    .NavigateTo("http://127.0.0.1/account/security?error=google-machine-owned&owner=h***%40gmail.com&methods=password");
                var msg = viSecOwned.Render<AccountSecurity>().Find("#google-security-error").TextContent;
                Assert.That(msg, Does.Contain("h***@gmail.com").And.Contain("e-mail và mật khẩu"));
            }

            Assert.That(
                AdminGoogleAuthService.FormatMachineOwnedMessage(isVi: false, "h***@gmail.com", ["password"]),
                Does.Contain("h***@gmail.com").And.Contain("e-mail and password"));
            Assert.That(
                AdminGoogleAuthService.FormatMachineOwnedMessage(isVi: false, "plain@gmail.com", ["google"]),
                Does.Contain("This machine is already linked to a different HNMO Hub account"),
                "Unmasked emails must never be rendered.");
            Assert.That(
                await AdminGoogleAuthService.IsOfflineHostAccountAsync(users, ext, CancellationToken.None).ConfigureAwait(false),
                Is.True);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUi;
        }
    }

    /// <summary>A4: a passwordless Google-first user cannot unlink Google until a password is set.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AccountSecurityRefusesGoogleUnlinkWhenUserHasNoPasswordAsync()
    {
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ctx.ComponentFactories.AddStub<PageHelp>();

        var dp = new EphemeralDataProtectionProvider();
        var hasher = new BCryptPasswordHasher();
        var user = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "googlehost",
            NormalizedLoginName = "GOOGLEHOST",
            Roles = AdminRoles.Administrator,
            PasswordHash = string.Empty,
            SecurityStamp = "stamp-nopw",
        };
        await users.AddAsync(user).ConfigureAwait(false);
        await ext.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-googlehost", "host@example.com", user.Id).ConfigureAwait(false);

        RegisterSecurityServices(ctx, users, ext, dp, hasher, user);

        var cut = ctx.Render<AccountSecurity>();
        cut.Find("#google-unlink-btn").Click();
        cut.Find("#google-unlink-confirm-btn").Click();

        Assert.That(await ext.GetByUserIdAsync(user.Id).ConfigureAwait(false), Is.Not.Null, "Passwordless host must not be able to unlink Google.");
        Assert.That(cut.Markup, Does.Contain("Set a password before unlinking Google"));
    }

    /// <summary>
    /// <see cref="HostSettingsPage"/> renders Google Sign-In settings only on the host computer, encrypts client secret,
    /// and hides all Google OAuth configuration when accessed remotely through the website.
    /// </summary>
    [Test]
    public async Task HostSettingsPageHidesGoogleSettingsRemotelyAndProtectsSecretLocallyAsync()
    {
        var dp = new EphemeralDataProtectionProvider();
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);

        // Remote request hides Google config
        using (var remoteCtx = new BunitContext())
        {
            var fakeSettings = new FakeHostSettingsService();
            remoteCtx.Services.AddSingleton<IHostSettingsService>(fakeSettings);
            remoteCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            remoteCtx.Services.AddSingleton(protector);
            remoteCtx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: true));

            var remoteCut = remoteCtx.Render<HostSettingsPage>();
            Assert.That(remoteCut.FindAll("#host-settings-google-auth"), Is.Empty);
            Assert.That(remoteCut.FindAll("#admin-google-mode"), Is.Empty);
            Assert.That(remoteCut.FindAll("#admin-google-client-secret"), Is.Empty);
        }

        // Host computer request saves mode, allowed origin, client id, protects secret, shows redirect URIs, and clears secret with re-auth
        var audits = new InMemoryAdminAuditRepository();
        var users = new InMemoryAdminUserRepository();
        var hostUser = new AdminUser { Id = Guid.NewGuid(), LoginName = "host", NormalizedLoginName = "HOST", Roles = AdminRoles.Administrator, SecurityStamp = "s-h" };
        var hasher = new BCryptPasswordHasher();
        hostUser.PasswordHash = hasher.HashPassword(hostUser, "a-very-long-test-password");
        await users.AddAsync(hostUser).ConfigureAwait(false);

        using (var localCtx = new BunitContext())
        {
            var ext = new InMemoryAdminUserExternalLoginRepository(users);
            RegisterSecurityServices(localCtx, users, ext, dp, hasher, hostUser);
            var fakeSettings = new FakeHostSettingsService();
            localCtx.Services.AddSingleton<IHostSettingsService>(fakeSettings);
            localCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            localCtx.Services.AddSingleton<IAdminAuditRepository>(audits);
            localCtx.Services.AddSingleton<IHttpContextAccessor>(HostRequestWithUser(forwarded: false, hostUser));

            var localCut = localCtx.Render<HostSettingsPage>();
            Assert.That(localCut.FindAll("#host-settings-google-auth"), Has.Count.EqualTo(1));
            Assert.That(localCut.FindAll("#admin-google-allow-without-totp"), Is.Empty);
            Assert.That(localCut.Find("#admin-google-mode").InnerHtml, Does.Contain("hub_relay"));

            localCut.Find("#admin-google-mode").Change("direct");
            localCut.Find("#admin-google-allowed-origin").Change("https://mu.example.com");
            localCut.Find("#admin-google-client-id").Change("my-admin-client.apps.googleusercontent.com");
            localCut.Find("#admin-google-client-secret").Change("super-secret-oauth-value");
            localCut.Find("#save-host-settings-btn").Click();

            Assert.That(fakeSettings.SavedSettings, Is.Not.Null);
            Assert.That(fakeSettings.SavedSettings!.AdminGoogleSignInMode, Is.EqualTo("direct"));
            Assert.That(fakeSettings.SavedSettings.AdminGoogleAllowedOrigin, Is.EqualTo("https://mu.example.com"));
            Assert.That(fakeSettings.SavedSettings.AdminGoogleClientId, Is.EqualTo("my-admin-client.apps.googleusercontent.com"));
            Assert.That(fakeSettings.SavedSettings.AdminGoogleProtectedClientSecret, Is.Not.Empty.And.Not.EqualTo("super-secret-oauth-value"));
            Assert.That(protector.Unprotect(fakeSettings.SavedSettings.AdminGoogleProtectedClientSecret), Is.EqualTo("super-secret-oauth-value"));

            // Redirect URIs card renders classic, /s9, and /arena callback URIs
            var redirectText = localCut.Find("#admin-google-redirect-uris").TextContent;
            Assert.That(redirectText, Does.Contain("https://mu.example.com/adminpanel/auth/google/callback"));
            Assert.That(redirectText, Does.Contain("/s9/auth/google/callback"));
            Assert.That(redirectText, Does.Contain("/arena/auth/google/callback"));
            Assert.That(redirectText, Does.Contain("/classic/auth/google/callback"));

            // Clearing secret requires re-auth and audits admin_host_google_secret_cleared
            localCut.Find("#admin-google-clear-secret-btn").Click();
            Assert.That(fakeSettings.SavedSettings.AdminGoogleProtectedClientSecret, Is.Not.Empty, "Must require password or 2FA before clearing.");
            fakeSettings.SettingsToReturn = new HostSettings { AdminGoogleProtectedClientSecret = fakeSettings.SavedSettings.AdminGoogleProtectedClientSecret, WebPort = 8088 };
            localCut.Find("#admin-google-client-id").Change("typed-but-not-saved");
            localCut.Find("#admin-google-clear-secret-reauth").Change("a-very-long-test-password");
            localCut.Find("#admin-google-clear-secret-btn").Click();
            Assert.That((fakeSettings.SavedSettings.WebPort, fakeSettings.SavedSettings.AdminGoogleClientId), Is.EqualTo((8088, string.Empty)), "clearing the secret saves nothing else");
            Assert.That(fakeSettings.SavedSettings.AdminGoogleProtectedClientSecret, Is.Empty);
            var (auditItems, _) = await audits.ReadAsync(0, 50).ConfigureAwait(false);
            Assert.That(auditItems.Any(a => a.Operation == "admin_host_google_secret_cleared" && a.Outcome == "Succeeded"), Is.True);
        }
    }

    /// <summary>
    /// Batch 4 Nit 1: <see cref="HostSettingsPage"/> builds authorized Google redirect URIs dynamically from
    /// <see cref="WebsiteConfiguration.AdminPath"/> (including random paths) across classic, <c>/s9</c>, and <c>/arena</c>.
    /// </summary>
    [Test]
    public async Task HostSettingsPageUsesDynamicWebsiteAdminPathInRedirectUrisAsync()
    {
        var dp = new EphemeralDataProtectionProvider();
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);
        var hasher = new BCryptPasswordHasher();
        var hostUser = new AdminUser { Id = Guid.NewGuid(), LoginName = "host", NormalizedLoginName = "HOST", Roles = AdminRoles.Administrator, SecurityStamp = "s-h" };
        await users.AddAsync(hostUser).ConfigureAwait(false);

        var randomAdminPath = WebsiteConfiguration.NewRandomAdminPath();
        var persistence = new InMemoryPersistenceContextProvider();
        using (var setup = persistence.CreateNewContext())
        {
            var gameConfig = setup.CreateNew<GameConfiguration>();
            var plugin = setup.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(WebsitePlugIn).GUID;
            plugin.IsActive = true;
            plugin.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration { AdminPath = randomAdminPath });
            gameConfig.PlugInConfigurations.Add(plugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var localCtx = new BunitContext();
        RegisterSecurityServices(localCtx, users, ext, dp, hasher, hostUser);
        localCtx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
        localCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        localCtx.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        localCtx.Services.AddSingleton<IHttpContextAccessor>(HostRequestWithUser(forwarded: false, hostUser));

        var localCut = localCtx.Render<HostSettingsPage>();
        localCut.Find("#admin-google-allowed-origin").Change("https://mu.example.com");

        var redirectText = localCut.Find("#admin-google-redirect-uris").TextContent;
        Assert.That(redirectText, Does.Not.Contain("/adminpanel/"));
        Assert.That(redirectText, Does.Contain($"https://mu.example.com/{randomAdminPath}/auth/google/callback"));
        Assert.That(redirectText, Does.Contain($"https://mu.example.com/{randomAdminPath}/classic/auth/google/callback"));
        Assert.That(redirectText, Does.Contain($"https://mu.example.com/{randomAdminPath}/s9/auth/google/callback"));
        Assert.That(redirectText, Does.Contain($"https://mu.example.com/{randomAdminPath}/arena/auth/google/callback"));
        Assert.That(redirectText, Does.Contain($"http://127.0.0.1:8080/{randomAdminPath}/auth/google/callback"));
    }

    /// <summary>
    /// Should-Fix 7: <see cref="Login"/> preserves pending external 2FA state across SignalR circuit transitions
    /// where <see cref="IHttpContextAccessor.HttpContext"/> becomes <see langword="null"/>.
    /// </summary>
    [Test]
    public async Task LoginPersistsExternalTwoFactorAcrossNullHttpContextInteractiveRerenderAsync()
    {
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);
        var dp = new EphemeralDataProtectionProvider();
        var stateStore = new AdminGoogleAuthStateStore(dp);
        var hasher = new BCryptPasswordHasher();
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var options = Options.Create(new AdminPanelAuthOptions
        {
            Google = new AdminGoogleAuthOptions { Mode = AdminGoogleSignInMode.Direct, ClientId = "cid", ClientSecret = "sec" },
        });
        var bootstrap = new BootstrapAdminUserProvider(options, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance);
        var store = new AdminUserStore(users, bootstrap, protector);
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "circuit2fa", NormalizedLoginName = "CIRCUIT2FA", Roles = AdminRoles.Operator, IsTwoFactorEnabled = true, SecurityStamp = "s1" };
        user.PasswordHash = hasher.HashPassword(user, "a-very-long-test-password");
        await users.AddAsync(user).ConfigureAwait(false);
        await ext.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-circuit", "circuit2fa@example.com", user.Id).ConfigureAwait(false);
        var setupService = new AuthenticatorSetupService(CreateUserManager(store, options, hasher, dp));
        var setup = await setupService.BeginSetupAsync(user).ConfigureAwait(false);
        var totpKey = setup.SharedKey.Replace(" ", string.Empty);
        await setupService.ConfirmSetupAsync(user, TestTotpGenerator.Generate(totpKey)).ConfigureAwait(false);

        var ext2faCookie = stateStore.CreatePendingExternalTwoFactor(user.Id, ExternalLoginProviders.Google, "sub-circuit", "servers");
        var trustedCookieSecret = new TrustedBrowserService(dp).Issue(user);
        var ssrHttp = new DefaultHttpContext();
        ssrHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
        ssrHttp.Request.Host = new HostString("127.0.0.1", 8095);
        ssrHttp.Request.Headers.Cookie = $"{AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName}={ext2faCookie}; {TrustedBrowserService.CookieName}={trustedCookieSecret}";

        // Prerender captures ONLY an opaque short-lived handoff ID in PersistentComponentState (never raw cookies!)
        string persistedToken;
        using (var ssrCtx = CreateLoginContext(users, AdminGoogleSignInMode.Direct, errorCode: null, httpContextOverride: ssrHttp, stateStoreOverride: stateStore, externalLoginsOverride: ext, dataProtectionProviderOverride: dp))
        {
            var persistence = ssrCtx.AddBunitPersistentComponentState();
            ssrCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://127.0.0.1/login?step=2fa");
            var cut = ssrCtx.Render<Login>();
            Assert.That(cut.FindAll("#login-code"), Has.Count.EqualTo(1));
            persistence.TriggerOnPersisting();
            Assert.That(persistence.TryTake<string>(Login.ExternalTwoFactorStateKey, out var captured), Is.True);
            persistedToken = captured ?? string.Empty;
            Assert.That(persistedToken, Is.Not.Empty);
            Assert.That(persistedToken, Does.Not.Contain(trustedCookieSecret), "PersistentComponentState must never serialize raw trusted-browser cookie secret.");
            Assert.That(persistedToken, Does.Not.Contain(ext2faCookie), "PersistentComponentState must never serialize raw pending 2FA cookie secret.");
            Assert.That(persistedToken, Does.Not.Contain("TrustedBrowser"), "PersistentComponentState must contain only an opaque ID.");
        }

        // Interactive SignalR circuit: HttpContextAccessor.HttpContext is NULL, restored ONLY via server-side handoff lookup!
        using (var circuitCtx = CreateLoginContext(users, AdminGoogleSignInMode.Direct, errorCode: null, httpContextOverride: null, stateStoreOverride: stateStore, allowNullHttpContext: true, externalLoginsOverride: ext, dataProtectionProviderOverride: dp))
        {
            var persistence = circuitCtx.AddBunitPersistentComponentState();
            persistence.Persist(Login.ExternalTwoFactorStateKey, persistedToken);
            circuitCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("http://127.0.0.1/login?step=2fa");

            var circuitCut = circuitCtx.Render<Login>();
            Assert.That(circuitCut.FindAll("#login-code"), Has.Count.EqualTo(1), "Interactive re-render with null HttpContext must stay on step=2fa.");
            Assert.That(circuitCut.FindAll("#login-name"), Is.Empty);
        }
    }

    /// <summary>
    /// Clears unbounded-growth risk on plain anonymous <c>GET /login</c>: no server-side handoff entry is allocated
    /// when neither pending external 2FA nor trusted-browser cookies exist, while non-secret LAN/HTTPS button
    /// visibility still survives interactive rerenders.
    /// </summary>
    [Test]
    public async Task AnonymousLoginDoesNotAllocateCircuitHandoffAndPreservesGoogleAvailabilityAsync()
    {
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "admin",
            NormalizedLoginName = "ADMIN",
            Roles = AdminRoles.Administrator,
            PasswordHash = "x",
            SecurityStamp = "s",
        }).ConfigureAwait(false);

        var dp = new EphemeralDataProtectionProvider();
        var stateStore = new AdminGoogleAuthStateStore(dp);

        // 1) Plain anonymous HTTPS /login must NOT insert any entry into _loginCircuitHandoffs
        var httpsRemote = new DefaultHttpContext();
        httpsRemote.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.55");
        httpsRemote.Request.Scheme = Uri.UriSchemeHttps;
        httpsRemote.Request.Host = new HostString("play.example.test");

        using (var ssrCtx = CreateLoginContext(users, AdminGoogleSignInMode.Direct, errorCode: null, httpContextOverride: httpsRemote, stateStoreOverride: stateStore))
        {
            var persistence = ssrCtx.AddBunitPersistentComponentState();
            var cut = ssrCtx.Render<Login>();
            Assert.That(cut.FindAll("#google-signin-btn"), Has.Count.EqualTo(1));
            persistence.TriggerOnPersisting();
            Assert.That(persistence.TryTake<string>(Login.ExternalTwoFactorStateKey, out _), Is.False, "Plain anonymous /login must not emit an external-2FA handoff key.");
        }

        Assert.That(stateStore.LoginCircuitHandoffCount, Is.EqualTo(0), "Plain anonymous GET /login must not allocate server-side _loginCircuitHandoffs entries.");

        // 2) Plain anonymous HTTP LAN /login also allocates 0 entries and still hides Google button on interactive rerender
        var lanHttp = new DefaultHttpContext();
        lanHttp.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
        lanHttp.Request.Scheme = Uri.UriSchemeHttp;
        lanHttp.Request.Host = new HostString("192.168.1.50", 8080);
        bool? persistedGoogleAvail = null;

        using (var lanSsrCtx = CreateLoginContext(users, AdminGoogleSignInMode.Direct, errorCode: null, httpContextOverride: lanHttp, stateStoreOverride: stateStore))
        {
            var persistence = lanSsrCtx.AddBunitPersistentComponentState();
            var cut = lanSsrCtx.Render<Login>();
            Assert.That(cut.FindAll("#google-signin-btn"), Is.Empty);
            persistence.TriggerOnPersisting();
            if (persistence.TryTake<bool>(Login.GoogleAvailableStateKey, out var avail))
            {
                persistedGoogleAvail = avail;
            }
        }

        Assert.That(stateStore.LoginCircuitHandoffCount, Is.EqualTo(0));

        using (var circuitCtx = CreateLoginContext(users, AdminGoogleSignInMode.Direct, errorCode: null, httpContextOverride: null, stateStoreOverride: stateStore, allowNullHttpContext: true))
        {
            var persistence = circuitCtx.AddBunitPersistentComponentState();
            if (persistedGoogleAvail.HasValue)
            {
                persistence.Persist(Login.GoogleAvailableStateKey, persistedGoogleAvail.Value);
            }

            var circuitCut = circuitCtx.Render<Login>();
            Assert.That(circuitCut.FindAll("#google-signin-btn"), Is.Empty, "Plain-HTTP LAN must keep Google button hidden across SSR -> SignalR rerender without server handoff state.");
        }

        // 3) Malformed trusted-browser and external-2FA cookie headers must also allocate 0 server-side handoffs
        var spoofedHttp = new DefaultHttpContext();
        spoofedHttp.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.55");
        spoofedHttp.Request.Scheme = Uri.UriSchemeHttps;
        spoofedHttp.Request.Host = new HostString("play.example.test");
        spoofedHttp.Request.Headers.Cookie = $"{TrustedBrowserService.CookieName}=malformed-trusted-value; {AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName}=malformed-ext2fa-value";

        using (var spoofCtx = CreateLoginContext(users, AdminGoogleSignInMode.Direct, errorCode: null, httpContextOverride: spoofedHttp, stateStoreOverride: stateStore, dataProtectionProviderOverride: dp))
        {
            var persistence = spoofCtx.AddBunitPersistentComponentState();
            var cut = spoofCtx.Render<Login>();
            Assert.That(cut.FindAll("#google-signin-btn"), Has.Count.EqualTo(1));
            persistence.TriggerOnPersisting();
            Assert.That(persistence.TryTake<string>(Login.ExternalTwoFactorStateKey, out _), Is.False, "Malformed cookies must not emit an external-2FA handoff key.");
        }

        Assert.That(stateStore.LoginCircuitHandoffCount, Is.EqualTo(0), "Malformed cookie headers must not allocate server-side _loginCircuitHandoffs entries.");
    }

    /// <summary>
    /// Should-Fix 8: <see cref="Login"/> hides the Google button on plain-HTTP non-loopback LAN requests.
    /// </summary>
    [Test]
    public async Task LoginHidesGoogleButtonOnPlainHttpLanAsync()
    {
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, PasswordHash = "x", SecurityStamp = "s" }).ConfigureAwait(false);

        var lanHttp = new DefaultHttpContext();
        lanHttp.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
        lanHttp.Request.Scheme = Uri.UriSchemeHttp;
        lanHttp.Request.Host = new HostString("192.168.1.50", 8080);

        using var lanCtx = CreateLoginContext(users, AdminGoogleSignInMode.Direct, errorCode: null, httpContextOverride: lanHttp);
        var lanCut = lanCtx.Render<Login>();
        Assert.That(lanCut.FindAll("#google-signin-btn"), Is.Empty, "Google button must be hidden on insecure plain-HTTP LAN.");
        Assert.That(lanCut.FindAll("#login-name"), Has.Count.EqualTo(1));

        var httpsRemote = new DefaultHttpContext();
        httpsRemote.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.55");
        httpsRemote.Request.Scheme = Uri.UriSchemeHttps;
        httpsRemote.Request.Host = new HostString("play.example.test");
        using var httpsCtx = CreateLoginContext(users, AdminGoogleSignInMode.Direct, errorCode: null, httpContextOverride: httpsRemote);
        var httpsCut = httpsCtx.Render<Login>();
        Assert.That(httpsCut.FindAll("#google-signin-btn"), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Should-Fix 5: Target user receives a banner notification on next login when an external invite or unlink applies.
    /// </summary>
    [Test]
    public async Task MainLayoutShowsAndDismissesGoogleNoticeBannerForTargetUserAsync()
    {
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);
        var dp = new EphemeralDataProtectionProvider();
        var hasher = new BCryptPasswordHasher();
        var target = new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "targetop",
            NormalizedLoginName = "TARGETOP",
            Roles = AdminRoles.Operator,
            SecurityStamp = "s-t",
            ExternalLoginNotice = $"unlinked|t***@example.com|host|{DateTime.UtcNow:O}",
        };
        await users.AddAsync(target).ConfigureAwait(false);

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        RegisterSecurityServices(ctx, users, ext, dp, hasher, target);
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton<IServiceProvider>(sp => sp);
        ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());

        // Standalone shared banner (also placed inside MainLayout.razor) renders invited/unlinked events & dismisses cleanly
        var bannerCut = ctx.Render<GoogleNoticeBanner>();
        Assert.That(bannerCut.FindAll("#google-security-notice-banner"), Has.Count.EqualTo(1));

        var cut = ctx.Render<AccountSecurity>();
        Assert.That(cut.FindAll("#google-security-notice-banner"), Has.Count.EqualTo(1));
        cut.Find("#dismiss-google-security-notice-btn").Click();
        var reloaded = await users.GetByIdAsync(target.Id).ConfigureAwait(false);
        Assert.That(reloaded!.ExternalLoginNotice, Is.Null);
    }

    /// <summary>
    /// <see cref="AdminUsers"/> and <see cref="TeamPermissions"/> expose Google invite/unlink status and enforce K3 protection on host accounts.
    /// </summary>
    [Test]
    public async Task AdminUsersAndTeamPermissionsEnforceGoogleInviteUnlinkAndK3Async()
    {
        var users = new InMemoryAdminUserRepository();
        var ext = new InMemoryAdminUserExternalLoginRepository(users);
        var audits = new InMemoryAdminAuditRepository();
        var dp = new EphemeralDataProtectionProvider();
        var hasher = new BCryptPasswordHasher();

        var host = new AdminUser { Id = Guid.NewGuid(), LoginName = "host", NormalizedLoginName = "HOST", Roles = AdminRoles.Administrator, SecurityStamp = "s-host" };
        host.PasswordHash = hasher.HashPassword(host, "a-very-long-test-password");
        var secondary = new AdminUser { Id = Guid.NewGuid(), LoginName = "second", NormalizedLoginName = "SECOND", Roles = AdminRoles.Administrator, SecurityStamp = "s-sec" };
        secondary.PasswordHash = hasher.HashPassword(secondary, "a-very-long-test-password");
        var op = new AdminUser { Id = Guid.NewGuid(), LoginName = "op1", NormalizedLoginName = "OP1", Roles = AdminRoles.Operator, SecurityStamp = "s-op" };
        op.PasswordHash = hasher.HashPassword(op, "a-very-long-test-password");

        await users.AddAsync(host).ConfigureAwait(false);
        await users.AddAsync(secondary).ConfigureAwait(false);
        await users.AddAsync(op).ConfigureAwait(false);
        K3TestHostSetup.UseHost(host.LoginName, host.Id.ToString());

        var setupMode = AdminPanelSetupModeTests.CreateSetupMode(users, new InMemoryApiKeyRepository());

        // AdminUsers: host invites op1 to Google Sign-In, then unlinks it
        using (var adminUsersCtx = new BunitContext())
        {
            adminUsersCtx.JSInterop.Mode = JSRuntimeMode.Loose;
            adminUsersCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            adminUsersCtx.ComponentFactories.AddStub<PageHelp>();
            RegisterSecurityServices(adminUsersCtx, users, ext, dp, hasher, host);
            adminUsersCtx.Services.AddSingleton<IAdminAuditRepository>(audits);
            adminUsersCtx.Services.AddSingleton<AdminUserAvailabilityService>();
            adminUsersCtx.Services.AddSingleton(setupMode);
            adminUsersCtx.Services.AddSingleton<IModalService>(Mock.Of<IModalService>());
            adminUsersCtx.Services.AddScoped<AdminUserManagementService>();

            var cut = adminUsersCtx.Render<AdminUsers>();
            cut.Find("#google-invite-toggle-op1").Click();
            cut.Find("#google-invite-email-op1").Change("op1@gmail.com");
            cut.Find("#google-invite-submit-op1").Click();
            Assert.That(await ext.GetByUserIdAsync(op.Id).ConfigureAwait(false), Is.Null, "Invite on Operator must still require actor password or TOTP.");

            cut.Find("#admin-users-reauth-secret").Change("a-very-long-test-password");
            cut.Find("#google-invite-submit-op1").Click();

            var invited = await ext.GetByUserIdAsync(op.Id).ConfigureAwait(false);
            Assert.That(invited, Is.Not.Null);
            Assert.That(invited!.InvitePending, Is.True);
            Assert.That(invited.VerifiedEmail, Is.Null);
            Assert.That(invited.NormalizedEmail, Is.EqualTo("op1@gmail.com"));

            cut.Find("#google-unlink-op1").Click();
            Assert.That(await ext.GetByUserIdAsync(op.Id).ConfigureAwait(false), Is.Not.Null, "Unlink on Operator must still require actor password or TOTP.");
            cut.Find("#admin-users-reauth-secret").Change("a-very-long-test-password");
            cut.Find("#google-unlink-op1").Click();
            Assert.That(await ext.GetByUserIdAsync(op.Id).ConfigureAwait(false), Is.Null);
        }

        // TeamPermissions: secondary administrator cannot invite/unlink Google on host account (K3)
        using (var teamCtx = new BunitContext())
        {
            teamCtx.JSInterop.Mode = JSRuntimeMode.Loose;
            teamCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            teamCtx.ComponentFactories.AddStub<PageHelp>();
            RegisterSecurityServices(teamCtx, users, ext, dp, hasher, secondary);
            var rbac = new Mock<IAdminRbacService>();
            rbac.Setup(r => r.GetRolesAsync(default)).ReturnsAsync([]);
            rbac.Setup(r => r.GetUserRolesAsync(default)).ReturnsAsync([]);
            var keys = new InMemoryApiKeyRepository();
            teamCtx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
            teamCtx.Services.AddSingleton<IAdminAuditRepository>(audits);
            teamCtx.Services.AddSingleton<IAdminRbacService>(rbac.Object);
            teamCtx.Services.AddSingleton<AdminUserAvailabilityService>();
            teamCtx.Services.AddSingleton(setupMode);
            teamCtx.Services.AddSingleton<IModalService>(Mock.Of<IModalService>());
            teamCtx.Services.AddScoped<AdminUserManagementService>();
            teamCtx.Services.AddSingleton(new ApiKeyManagementService(keys, Mock.Of<IModalService>(), Mock.Of<IToastService>(), setupMode));

            var cut = teamCtx.Render<TeamPermissions>();
            cut.Find("#team-google-invite-toggle-host").Click();
            cut.Find("#team-google-invite-email-host").Change("hijack@gmail.com");
            cut.Find("#team-google-invite-submit-host").Click();
            Assert.That(await ext.GetByUserIdAsync(host.Id).ConfigureAwait(false), Is.Null);
        }
    }

    private static BunitContext CreateLoginContext(
        InMemoryAdminUserRepository users,
        AdminGoogleSignInMode mode,
        string? errorCode,
        HttpContext? httpContextOverride = null,
        AdminGoogleAuthStateStore? stateStoreOverride = null,
        bool allowNullHttpContext = false,
        InMemoryAdminUserExternalLoginRepository? externalLoginsOverride = null,
        IDataProtectionProvider? dataProtectionProviderOverride = null,
        IHostSettingsService? hostSettingsOverride = null)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.ComponentFactories.AddStub<PageHelp>();
        var dp = dataProtectionProviderOverride ?? new EphemeralDataProtectionProvider();
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var hasher = new BCryptPasswordHasher();
        var options = Options.Create(new AdminPanelAuthOptions
        {
            Google = new AdminGoogleAuthOptions
            {
                Mode = mode,
                ClientId = mode == AdminGoogleSignInMode.Direct ? "cid.apps.googleusercontent.com" : null,
                ClientSecret = mode == AdminGoogleSignInMode.Direct ? "csecret" : null,
            },
        });
        var bootstrap = new BootstrapAdminUserProvider(options, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance);
        var availability = new AdminUserAvailabilityService(users, bootstrap);
        var stateStore = stateStoreOverride ?? new AdminGoogleAuthStateStore(dp);
        var ext = externalLoginsOverride ?? new InMemoryAdminUserExternalLoginRepository(users);

        if (httpContextOverride is null && !allowNullHttpContext)
        {
            var defaultHttp = new DefaultHttpContext();
            defaultHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
            defaultHttp.Request.Host = new HostString("127.0.0.1", 8095);
            httpContextOverride = defaultHttp;
        }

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
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContextOverride });
        ctx.Services.AddScoped<AdminUserStore>();
        ctx.Services.AddScoped<IUserStore<AdminUser>>(sp => sp.GetRequiredService<AdminUserStore>());
        ctx.Services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        ctx.Services.AddScoped<AdminLoginService>();
        ctx.Services.AddSingleton<AdminPrincipalValidator>();
        ctx.Services.AddSingleton(new AdminAuditSettings());
        ctx.Services.AddScoped<AdminAuthenticationStateProvider>();
        ctx.Services.AddSingleton<IHttpClientFactory>(Mock.Of<IHttpClientFactory>());
        if (hostSettingsOverride is not null)
        {
            ctx.Services.AddSingleton<IHostSettingsService>(hostSettingsOverride);
        }

        ctx.Services.AddScoped<AdminGoogleAuthService>();

        if (!string.IsNullOrEmpty(errorCode))
        {
            var nav = ctx.Services.GetRequiredService<NavigationManager>();
            nav.NavigateTo($"http://127.0.0.1/login?error={Uri.EscapeDataString(errorCode)}");
        }

        return ctx;
    }

    private static UserManager<AdminUser> CreateUserManager(
        AdminUserStore store,
        IOptions<AdminPanelAuthOptions> options,
        IPasswordHasher<AdminUser> hasher,
        IDataProtectionProvider dp)
    {
        var services = new ServiceCollection();
        services.AddSingleton(dp);
        services.AddLogging();
        services.AddSingleton<IUserStore<AdminUser>>(store);
        services.AddSingleton(hasher);
        services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        var sp = services.BuildServiceProvider();
        return sp.GetRequiredService<UserManager<AdminUser>>();
    }

    private static IHttpContextAccessor HostRequestWithUser(bool forwarded, AdminUser user)
    {
        var inner = HostRequest(forwarded);
        inner.HttpContext!.User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.LoginName),
                new Claim(ClaimTypes.Role, AdminRoles.Administrator),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme));
        return inner;
    }

    private static void RegisterSecurityServices(
        BunitContext ctx,
        InMemoryAdminUserRepository users,
        InMemoryAdminUserExternalLoginRepository ext,
        IDataProtectionProvider dp,
        IPasswordHasher<AdminUser> hasher,
        AdminUser user)
    {
        var options = Options.Create(new AdminPanelAuthOptions
        {
            Google = new AdminGoogleAuthOptions { Mode = AdminGoogleSignInMode.Direct, ClientId = "cid", ClientSecret = "sec" },
        });
        var protector = new AdminUserSecretProtector(dp, NullLogger<AdminUserSecretProtector>.Instance);
        var bootstrap = new BootstrapAdminUserProvider(options, hasher, protector, NullLogger<BootstrapAdminUserProvider>.Instance);
        var stateStore = new AdminGoogleAuthStateStore(dp);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.LoginName),
                new Claim(AdminAuthenticationDefaults.SecurityStampClaimType, user.SecurityStamp),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme));
        var authProvider = new Mock<AuthenticationStateProvider>();
        authProvider.Setup(a => a.GetAuthenticationStateAsync()).ReturnsAsync(new AuthenticationState(principal));

        ctx.Services.AddSingleton<IDataProtectionProvider>(dp);
        ctx.Services.AddSingleton<IAdminUserRepository>(users);
        ctx.Services.AddSingleton<IAdminUserExternalLoginRepository>(ext);
        ctx.Services.AddSingleton(options);
        ctx.Services.AddSingleton(protector);
        ctx.Services.AddSingleton<IPasswordHasher<AdminUser>>(hasher);
        ctx.Services.AddSingleton(bootstrap);
        ctx.Services.AddSingleton<SignInTicketService>();
        ctx.Services.AddSingleton<TrustedBrowserService>();
        ctx.Services.AddSingleton(stateStore);
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } });
        ctx.Services.AddSingleton(authProvider.Object);
        ctx.Services.AddSingleton<IToastService>(Mock.Of<IToastService>());
        ctx.Services.AddSingleton<IHttpClientFactory>(Mock.Of<IHttpClientFactory>());
        ctx.Services.AddScoped<AdminUserStore>();
        ctx.Services.AddScoped<IUserStore<AdminUser>>(sp => sp.GetRequiredService<AdminUserStore>());
        ctx.Services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        ctx.Services.AddScoped<CurrentAdminUserService>();
        ctx.Services.AddScoped<AuthenticatorSetupService>();
        ctx.Services.AddScoped<AdminLoginService>();
        ctx.Services.AddSingleton<AdminPrincipalValidator>();
        ctx.Services.AddSingleton(new AdminAuditSettings());
        ctx.Services.AddScoped<AdminAuthenticationStateProvider>();
        ctx.Services.AddScoped<AdminGoogleAuthService>();
    }

    private static IHttpContextAccessor HostRequest(bool forwarded)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        context.Request.Host = new HostString("127.0.0.1", 8095);
        if (forwarded)
        {
            context.Request.Headers[WebsitePrefixMiddleware.HeaderName] = AdminPath;
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.55";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
        }

        return new HttpContextAccessor { HttpContext = context };
    }

    private sealed class FakeHostSettingsService : IHostSettingsService
    {
        public string SettingsFilePath => "fake-settings.json";

        public HostSettings? SavedSettings { get; private set; }

        public HostSettings SettingsToReturn { get; set; } = new();

        public HostSettings Load() => this.SettingsToReturn;

        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) => [];

        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default)
        {
            this.SavedSettings = settings;
            return Task.CompletedTask;
        }

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "Free", "TEST-MACHINE", string.Empty, false);

        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeRestartService : IServerRestartService
    {
        public bool IsSupported => false;

        public Task RequestRestartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
