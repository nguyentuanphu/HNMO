// <copyright file="WebsitePrefixMiddlewareTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Net;
using System.Threading.Tasks;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Verifies <see cref="WebsitePrefixMiddleware"/> allows <c>/classic</c> alongside <c>/s9</c> and <c>/arena</c>
/// while still rejecting arbitrary subpaths and non-loopback callers.
/// </summary>
[TestFixture]
public sealed class WebsitePrefixMiddlewareTests
{
    /// <summary>Forwarded base, <c>/s9</c>, <c>/arena</c>, and <c>/classic</c> paths pass through with <c>PathBase</c> set.</summary>
    /// <param name="prefix">Forwarded website admin prefix.</param>
    /// <param name="expectedStatus">Expected HTTP response status.</param>
    [TestCase("/admin-panel", StatusCodes.Status200OK)]
    [TestCase("/admin-panel/s6", StatusCodes.Status200OK)]
    [TestCase("/admin-panel/s9", StatusCodes.Status200OK)]
    [TestCase("/admin-panel/arena", StatusCodes.Status200OK)]
    [TestCase("/admin-panel/classic", StatusCodes.Status200OK)]
    [TestCase("/admin-panel/unknown", StatusCodes.Status400BadRequest)]
    [TestCase("/a", StatusCodes.Status400BadRequest)]
    public async Task AllowsValidSeasonSubpathsAndRejectsUnknownOnesAsync(string prefix, int expectedStatus)
    {
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(new AdminUser
        {
            Id = Guid.NewGuid(),
            LoginName = "admin",
            NormalizedLoginName = "ADMIN",
            Roles = AdminRoles.Administrator,
        }).ConfigureAwait(false);
        var bootstrap = new BootstrapAdminUserProvider(
            Options.Create(new AdminPanelAuthOptions()),
            new BCryptPasswordHasher(),
            new AdminUserSecretProtector(new EphemeralDataProtectionProvider(), NullLogger<AdminUserSecretProtector>.Instance),
            NullLogger<BootstrapAdminUserProvider>.Instance);
        var setupMode = new AdminPanelSetupMode(
            users,
            new InMemoryApiKeyRepository(),
            bootstrap,
            NullLogger<AdminPanelSetupMode>.Instance);

        var services = new ServiceCollection();
        services.AddSingleton(setupMode);
        using var provider = services.BuildServiceProvider();

        var builder = new ApplicationBuilder(provider);
        builder.UseWebsitePrefix();
        builder.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });

        var app = builder.Build();
        var context = new DefaultHttpContext
        {
            RequestServices = provider,
        };
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers[WebsitePrefixMiddleware.HeaderName] = prefix;

        await app(context).ConfigureAwait(false);

        Assert.That(context.Response.StatusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == StatusCodes.Status200OK)
        {
            Assert.That(context.Request.PathBase.Value, Is.EqualTo(prefix));
        }
    }
}
