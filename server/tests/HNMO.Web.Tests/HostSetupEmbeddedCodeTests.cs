// <copyright file="HostSetupEmbeddedCodeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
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
                IsActive = true,
                Roles = AdminPolicies.Administrator,
            };

            var users = new Mock<IAdminUserRepository>();
            users.Setup(u => u.EnsureStorageAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            users.Setup(u => u.GetCountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
            users.Setup(u => u.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<AdminUser> { admin });

            var firstHost = new FirstHostAccountService(
                users.Object,
                new Mock<IAdminExternalLoginRepository>().Object,
                new Mock<IAdminSessionRepository>().Object,
                new Mock<IPasswordHasher>().Object,
                new Mock<IAdminAuditLogRepository>().Object);

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddRouting();
            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
            builder.Services.AddAuthorization();
            builder.Services.AddSingleton(users.Object);
            builder.Services.AddSingleton(firstHost);
            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapHostSetupEndpoints();
            await app.StartAsync().ConfigureAwait(false);

            try
            {
                var client = app.GetTestClient();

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
                await app.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, prevToken);
        }
    }
}
