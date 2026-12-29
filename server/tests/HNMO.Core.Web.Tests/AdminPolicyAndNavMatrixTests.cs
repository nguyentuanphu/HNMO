// <copyright file="AdminPolicyAndNavMatrixTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Mcp;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Verifies all 8 Admin Panel authorization policies, MCP registration, and the realm navigation access matrix.</summary>
[TestFixture]
internal sealed class AdminPolicyAndNavMatrixTests
{
    private static readonly string[] AllEightPolicies =
    [
        AdminPolicies.Viewer,
        AdminPolicies.Operator,
        AdminPolicies.Administrator,
        AdminPolicies.CashShop,
        AdminPolicies.McpAccess,
        AdminPolicies.AuthenticatedOperator,
        AdminPolicies.AuthenticatedCashShop,
        AdminPolicies.ApiKeyViewer,
    ];

    /// <summary>Verifies <see cref="WebApplicationExtensions.AddAdminPanel"/> and <see cref="AdminMcpExtensions.AddAdminPanelMcp"/> register all 8 authorization policies and MCP services.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AddAdminPanelAndMcpRegisterAllEightPoliciesAsync()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{AdminMcpOptions.SectionName}:Enabled"] = "true",
                [$"{AdminMcpOptions.SectionName}:RequestsPerMinute"] = "30",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAdminPanel(config);

        await using var sp = services.BuildServiceProvider();
        var policyProvider = sp.GetRequiredService<IAuthorizationPolicyProvider>();

        foreach (var policyName in AllEightPolicies)
        {
            var policy = await policyProvider.GetPolicyAsync(policyName).ConfigureAwait(false);
            Assert.That(policy, Is.Not.Null, $"Expected authorization policy '{policyName}' to be registered.");
        }

        var apiKeyViewer = await policyProvider.GetPolicyAsync(AdminPolicies.ApiKeyViewer).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(apiKeyViewer!.AuthenticationSchemes, Does.Contain(ApiKeyAuthenticationDefaults.AuthenticationScheme));
            Assert.That(sp.GetRequiredService<AdminMcpOptions>().Enabled, Is.True);
            Assert.That(sp.GetRequiredService<McpFailedAuthTracker>(), Is.Not.Null);
        });
    }

    /// <summary>Verifies <see cref="AdminNavAccess"/>, <see cref="AdminNavEntry"/>, and <see cref="AdminNavScopeBadge"/> across <c>s6</c>, <c>s9</c>, <c>arena</c>, and <c>classic</c> for Viewer, Operator, and Administrator.</summary>
    [Test]
    public void AdminNavAccessAndRealmMatrixAcrossAllRealmsAndRoles()
    {
        var unauthenticated = new ClaimsPrincipal(new ClaimsIdentity());
        var roles = new (string Role, bool CanSeeCashShop)[]
        {
            (nameof(AdminRole.Viewer), false),
            (nameof(AdminRole.Operator), false),
            (nameof(AdminRole.Administrator), true),
        };

        var s6OnlyHidden = new AdminNavEntry("/s6-feature", OnlySeasons: ["s6"], HiddenOutsideSeason: true);
        var classicOnlyBadged = new AdminNavEntry("/classic-feature", OnlySeasons: ["classic"], HiddenOutsideSeason: false);
        var excludedInArena = new AdminNavEntry("/no-arena", ExcludedSeasons: ["arena"]);

        Assert.That(AdminNavEntry.AllRealms, Is.EquivalentTo(new[] { "s6", "s9", "arena", "classic" }));

        foreach (var realm in AdminNavEntry.AllRealms)
        {
            Assert.Multiple(() =>
            {
                Assert.That(s6OnlyHidden.IsVisible(realm), Is.EqualTo(realm == "s6"), $"s6OnlyHidden visibility in {realm}");
                Assert.That(classicOnlyBadged.IsVisible(realm), Is.True, $"classicOnlyBadged visibility in {realm}");
                Assert.That(classicOnlyBadged.GetBadgeSeason(realm), Is.EqualTo(realm == "classic" ? null : "classic"), $"classicOnlyBadged badge in {realm}");
                Assert.That(excludedInArena.IsVisible(realm), Is.EqualTo(realm != "arena"), $"excludedInArena visibility in {realm}");
                Assert.That(AdminNavScopeBadge.GetLabel(realm, CultureInfo.GetCultureInfo("en")), Is.Not.EqualTo(realm));
                Assert.That(AdminNavScopeBadge.GetLabel(realm, CultureInfo.GetCultureInfo("vi")), Is.Not.EqualTo(realm));
                Assert.That(AdminNavAccess.CanAccess("/accounts", unauthenticated, hasPacketCaptureService: true), Is.False);
            });

            foreach (var (role, canSeeCashShop) in roles)
            {
                var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, role), new Claim(ClaimTypes.Role, role)], "Test"));
                Assert.Multiple(() =>
                {
                    Assert.That(AdminNavAccess.CanAccess("/accounts", principal, hasPacketCaptureService: true), Is.True, $"{role} /accounts in {realm}");
                    Assert.That(AdminNavAccess.CanAccess("/network-analyzer", principal, hasPacketCaptureService: false), Is.False, $"{role} /network-analyzer without capture in {realm}");
                    Assert.That(AdminNavAccess.CanAccess("/network-analyzer", principal, hasPacketCaptureService: true), Is.True, $"{role} /network-analyzer with capture in {realm}");
                    Assert.That(AdminNavAccess.CanAccess("/cash-shop-catalog", principal, hasPacketCaptureService: true), Is.EqualTo(canSeeCashShop), $"{role} /cash-shop-catalog in {realm}");
                });
            }
        }
    }

    /// <summary>Verifies <see cref="WebsitePrefixMiddleware"/> leaves <c>/mcp</c> paths untouched even when a trusted prefix header is present.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebsitePrefixMiddlewarePreservesMcpPathEvenWithPrefixHeaderAsync()
    {
        string? observedPath = null;
        string? observedPathBase = null;
        var middleware = new WebsitePrefixMiddleware(
            ctx =>
            {
                observedPath = ctx.Request.Path.Value;
                observedPathBase = ctx.Request.PathBase.Value;
                return Task.CompletedTask;
            },
            anyAdminUserExists: () => Task.FromResult(false));

        foreach (var header in new[] { "/myadmin", "/mcp" })
        {
            var http = new DefaultHttpContext();
            http.Request.Path = "/mcp/messages";
            http.Request.Headers[WebsitePrefixMiddleware.TrustedPrefixHeaderName] = header;

            await middleware.InvokeAsync(http).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(observedPath, Is.EqualTo("/mcp/messages"), $"prefix={header}");
                Assert.That(observedPathBase, Is.Empty, $"prefix={header}");
                Assert.That(http.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK), $"prefix={header}");
            });
        }
    }

    /// <summary>Verifies sensitive Admin Panel pages and the network-archive download endpoint require <see cref="AdminPolicies.Administrator"/>.</summary>
    [Test]
    public void SensitiveAdminPagesAndArchiveRequireAdministratorPolicy()
    {
        Type[] adminOnlyTypes =
        [
            typeof(Arena),
            typeof(S9Events),
            typeof(S9Systems),
            typeof(NetworkAnalyzer),
            typeof(ServerControl),
            typeof(CashShopCatalog),
            typeof(NetworkArchiveController),
        ];

        foreach (var type in adminOnlyTypes)
        {
            var authorize = type.GetCustomAttribute<AuthorizeAttribute>(inherit: true);
            Assert.That(authorize?.Policy, Is.EqualTo(AdminPolicies.Administrator), $"Expected Administrator policy on {type.Name}.");
        }
    }
}
