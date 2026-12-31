// <copyright file="HostSetupEmbeddedCodeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for the one-time, short-lived, loopback-only sign-in code (<c>/api/host-setup/embedded-code</c>
/// and <c>/api/host-setup/embedded-redeem</c>) used by the launcher's embedded setup view after Google login.
/// </summary>
[TestFixture]
public sealed class HostSetupEmbeddedCodeTests
{
    /// <summary>Verifies issue requires host token, redeem works once on loopback and rejects reuse.</summary>
    [Test]
    public async Task EmbeddedCode_IssuesWithHostTokenAndRedeemsOnceOnlyAsync()
    {
        var prevToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "test-setup-token-123");
        try
        {
            var admin = new AdminUser
            {
                Id = Guid.NewGuid(),
                LoginName = "hostadmin",
                NormalizedLoginName = "HOSTADMIN",
                IsDisabled = false,
                Roles = AdminPolicies.Administrator,
            };

            var users = new Mock<IAdminUserRepository>();
            users.Setup(u => u.EnsureStorageAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            users.Setup(u => u.GetCountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
            users.Setup(u => u.GetByIdAsync(admin.Id, It.IsAny<CancellationToken>())).ReturnsAsync(admin);
            users.Setup(u => u.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<AdminUser> { admin });

            var settingsPath = Path.Combine(Path.GetTempPath(), "hnmo-host-settings-" + Guid.NewGuid().ToString("N")[..8] + ".json");
            HostSettingsStore.Save(settingsPath, new HostSettings { HostAdminUserId = admin.Id.ToString() });
            HostSetupEndpoints.SettingsPathOverrideForTests = () => settingsPath;

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRouting();
            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
            builder.Services.AddAuthorization();
            builder.Services.AddDataProtection();
            builder.Services.AddSingleton(users.Object);
            builder.Services.AddSingleton(new Mock<IApiKeyRepository>().Object);
            builder.Services.AddSingleton(new Mock<Microsoft.AspNetCore.Identity.IPasswordHasher<AdminUser>>().Object);
            builder.Services.AddSingleton<AdminUserSecretProtector>();
            builder.Services.AddSingleton<BootstrapAdminUserProvider>();
            builder.Services.AddSingleton<AdminUserAvailabilityService>();
            builder.Services.AddSingleton<AdminPanelSetupMode>();
            builder.Services.AddSingleton<FirstHostAccountService>();
            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapHostSetupEndpoints();
            await app.StartAsync().ConfigureAwait(false);

            try
            {
                using var handler = new HttpClientHandler { AllowAutoRedirect = false };
                using var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.First()) };

                // Issue without host token is refused (403).
                var unauthIssue = await client.PostAsync(HostSetupEndpoints.EmbeddedCodeIssuePath, null).ConfigureAwait(false);
                Assert.That(unauthIssue.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

                // Issue with host token succeeds and returns a one-time code.
                using var authReq = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.EmbeddedCodeIssuePath);
                authReq.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, "test-setup-token-123");
                var authIssue = await client.SendAsync(authReq).ConfigureAwait(false);
                Assert.That(authIssue.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                using var doc = JsonDocument.Parse(await authIssue.Content.ReadAsStringAsync().ConfigureAwait(false));
                var code = doc.RootElement.GetProperty("code").GetString();
                Assert.That(code, Is.Not.Null.And.Not.Empty);

                // First redeem sets cookie and redirects to /finish-setup.
                var redeem1 = await client.GetAsync($"{HostSetupEndpoints.EmbeddedCodeRedeemPath}?code={Uri.EscapeDataString(code!)}&next=/finish-setup").ConfigureAwait(false);
                Assert.That(redeem1.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(redeem1.Headers.Location?.ToString(), Is.EqualTo("/finish-setup"));
                Assert.That(redeem1.Headers.Contains("Set-Cookie"), Is.True);

                // Second redeem with the same code is rejected (403).
                var redeem2 = await client.GetAsync($"{HostSetupEndpoints.EmbeddedCodeRedeemPath}?code={Uri.EscapeDataString(code!)}&next=/finish-setup").ConfigureAwait(false);
                Assert.That(redeem2.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }
            finally
            {
                HostSetupEndpoints.SettingsPathOverrideForTests = null;
                if (File.Exists(settingsPath))
                {
                    File.Delete(settingsPath);
                }

                await app.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, prevToken);
        }
    }

    /// <summary>Verifies embedded code refuses when HostAdminUserId is missing or has two-factor enabled, and never falls back to another user.</summary>
    [Test]
    public async Task EmbeddedCode_RefusesFallbackAndTwoFactorAccountsAsync()
    {
        var prevToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "test-setup-token-2fa");
        var settingsPath = Path.Combine(Path.GetTempPath(), "hnmo-host-settings-2fa-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        try
        {
            var twoFactorAdmin = new AdminUser
            {
                Id = Guid.NewGuid(),
                LoginName = "hostadmin",
                NormalizedLoginName = "HOSTADMIN",
                IsDisabled = false,
                IsTwoFactorEnabled = true,
                Roles = AdminPolicies.Administrator,
            };
            var otherAdmin = new AdminUser
            {
                Id = Guid.NewGuid(),
                LoginName = "other",
                NormalizedLoginName = "OTHER",
                IsDisabled = false,
                IsTwoFactorEnabled = false,
                Roles = AdminPolicies.Administrator,
            };

            var users = new Mock<IAdminUserRepository>();
            users.Setup(u => u.EnsureStorageAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            users.Setup(u => u.GetCountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(2);
            users.Setup(u => u.GetByIdAsync(twoFactorAdmin.Id, It.IsAny<CancellationToken>())).ReturnsAsync(twoFactorAdmin);
            users.Setup(u => u.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<AdminUser> { twoFactorAdmin, otherAdmin });

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRouting();
            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
            builder.Services.AddAuthorization();
            builder.Services.AddDataProtection();
            builder.Services.AddSingleton(users.Object);
            builder.Services.AddSingleton(new Mock<IApiKeyRepository>().Object);
            builder.Services.AddSingleton(new Mock<Microsoft.AspNetCore.Identity.IPasswordHasher<AdminUser>>().Object);
            builder.Services.AddSingleton<AdminUserSecretProtector>();
            builder.Services.AddSingleton<BootstrapAdminUserProvider>();
            builder.Services.AddSingleton<AdminUserAvailabilityService>();
            builder.Services.AddSingleton<AdminPanelSetupMode>();
            builder.Services.AddSingleton<FirstHostAccountService>();
            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapHostSetupEndpoints();
            await app.StartAsync().ConfigureAwait(false);

            try
            {
                using var handler = new HttpClientHandler { AllowAutoRedirect = false };
                using var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.First()) };

                // Missing HostAdminUserId -> 403 Forbidden (no fallback to otherAdmin).
                HostSettingsStore.Save(settingsPath, new HostSettings { HostAdminUserId = string.Empty });
                HostSetupEndpoints.SettingsPathOverrideForTests = () => settingsPath;
                using var req1 = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.EmbeddedCodeIssuePath);
                req1.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, "test-setup-token-2fa");
                var resp1 = await client.SendAsync(req1).ConfigureAwait(false);
                Assert.That(resp1.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

                // Pinned host admin with 2FA enabled -> 409 Conflict with requiresTwoFactor = true.
                HostSettingsStore.Save(settingsPath, new HostSettings { HostAdminUserId = twoFactorAdmin.Id.ToString() });
                using var req2 = new HttpRequestMessage(HttpMethod.Post, HostSetupEndpoints.EmbeddedCodeIssuePath);
                req2.Headers.TryAddWithoutValidation(HostSetupEndpoints.TokenHeaderName, "test-setup-token-2fa");
                var resp2 = await client.SendAsync(req2).ConfigureAwait(false);
                Assert.That(resp2.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
                var body2 = await resp2.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.That(body2, Does.Contain("requiresTwoFactor"));
            }
            finally
            {
                HostSetupEndpoints.SettingsPathOverrideForTests = null;
                await app.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, prevToken);
            if (File.Exists(settingsPath))
            {
                File.Delete(settingsPath);
            }
        }
    }

    /// <summary>Verifies SetupWizardService.CompleteWizard writes CompletedAtUtc and WizardCompleted into host-setup-checklist.json.</summary>
    [Test]
    public void SetupWizardService_CompleteWizard_WritesCompletedAtUtcForLauncher()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-wiz-done-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var checklistPath = Path.Combine(tempDir, "host-setup-checklist.json");
            var sp = new ServiceCollection().BuildServiceProvider();
            var backend = new Mock<IHnmoPlayerStateRowBackend>();
            backend.Setup(b => b.LoadAll(It.IsAny<string>())).Returns(Array.Empty<HnmoFeatureRow>());
            var svc = new SetupWizardService(sp, checklistBackendOverride: backend.Object, sharedChecklistPath: checklistPath);

            var done = svc.CompleteWizard();
            Assert.That(done.WizardCompleted, Is.True);
            Assert.That(done.CompletedAtUtc, Is.Not.Null);
            Assert.That(File.Exists(checklistPath), Is.True);

            using var doc = JsonDocument.Parse(File.ReadAllBytes(checklistPath));
            Assert.That(doc.RootElement.GetProperty("WizardCompleted").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("CompletedAtUtc").GetString(), Is.Not.Null.And.Not.Empty);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }
}
