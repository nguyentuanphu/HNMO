// <copyright file="Batch68AccountWatchEndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using HNMO.GameLogic.AccountWatch;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>End-to-end tests for Batch #68 Topic 4 owner-only no-store account watch endpoints.</summary>
[TestFixture]
internal sealed class Batch68AccountWatchEndpointTests
{
    /// <summary>Verifies default-off 503 with no-store, owner-only 403, and owner 200 status/action responses with no-store.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountWatchEndpointsEnforceNoStorePolicyAndOwnerOnlyAsync()
    {
        var service = new AccountWatchService();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(service);
        builder.Services.AddAdminPanel(builder.Configuration);
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, AccountHeaderAuthHandler>("Batch68WatchAuth", _ => { });
        builder.Services.PostConfigure<AuthenticationOptions>(o =>
        {
            o.DefaultAuthenticateScheme = "Batch68WatchAuth";
            o.DefaultChallengeScheme = AdminAuthenticationDefaults.AuthenticationScheme;
        });

        await using var app = builder.Build();
        app.MapAdminPanel();
        await app.StartAsync().ConfigureAwait(false);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? user, object? body = null)
            {
                using var req = new HttpRequestMessage(method, url);
                if (user is not null)
                {
                    req.Headers.Add("X-Test-User", user);
                }

                if (body is not null)
                {
                    req.Content = JsonContent.Create(body);
                }

                return await client.SendAsync(req).ConfigureAwait(false);
            }

            // Off by default -> 503 + no-store.
            using var offRes = await SendAsync(HttpMethod.Get, $"{HnmoWebRoutes.AccountWatchStatus}?account=alice", "alice").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(offRes.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                Assert.That(offRes.Headers.CacheControl?.NoStore, Is.True);
            });

            // Enable + allow policy -> non-owner gets 403 + no-store; owner gets 200 + no-store.
            service.Enabled = true;
            service.HostPolicyAllowed = true;
            using var otherRes = await SendAsync(HttpMethod.Get, $"{HnmoWebRoutes.AccountWatchStatus}?account=alice", "bob").ConfigureAwait(false);
            using var ownerRes = await SendAsync(HttpMethod.Get, $"{HnmoWebRoutes.AccountWatchStatus}?account=alice", "alice").ConfigureAwait(false);
            using var actionRes = await SendAsync(
                HttpMethod.Post,
                HnmoWebRoutes.AccountWatchAction,
                "alice",
                new { account = "alice", action = AccountWatchActionKind.ToggleAutoPlay }).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(otherRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(otherRes.Headers.CacheControl?.NoStore, Is.True);
                Assert.That(ownerRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(ownerRes.Headers.CacheControl?.NoStore, Is.True);
                Assert.That(actionRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(actionRes.Headers.CacheControl?.NoStore, Is.True);
            });
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }
    }

    private sealed class AccountHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!this.Request.Headers.TryGetValue("X-Test-User", out var user) || string.IsNullOrWhiteSpace(user))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, user.ToString())], this.Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), this.Scheme.Name)));
        }
    }
}
