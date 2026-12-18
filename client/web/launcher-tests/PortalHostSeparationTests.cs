// <copyright file="PortalHostSeparationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Proves that the website player portal (<see cref="Portal"/>: <c>/portal/google</c>, <c>/portal/google-ticket</c>,
/// <c>/portal/session</c>, <c>/portal/login-ticket</c>, <c>/portal/desktop-ticket</c>) cleanly refuses HNMO Hub admin
/// relay assertions (<c>purpose: "admin"</c>), signed host-link receipts, and Hub host account tokens.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PortalHostSeparationTests
{
    private const string PlayerGoogleClientId = "player-only-client-id.apps.googleusercontent.com";
    private const string PersistedHostHubToken = "hub_host_session_secret_portal_test";

    private string _folder = null!;
    private string? _previousMachine;

    /// <summary>Creates an isolated save directory with a valid API key and host Hub receipt/token.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Path.Combine(Path.GetTempPath(), "hnmo-portal-sep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._folder);
        File.WriteAllText(Path.Combine(this._folder, "api-key.txt"), "operator-key");
        this._previousMachine = null;

        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var w = new StringWriter();
        new PemWriter(w).WriteObject(kp.Public);
        var pubPem = Encoding.UTF8.GetBytes(w.ToString());

        var claims = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_host_1",
            ["maskedEmail"] = "h***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = HostMachineIdentity.MachineId,
            ["rev"] = 1,
            ["issuedAtUtc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        }.ToJsonString());
        var prefix = Encoding.UTF8.GetBytes("HNMO-HOST-LINK-V1\n");
        var signed = new byte[prefix.Length + claims.Length];
        prefix.CopyTo(signed, 0);
        claims.CopyTo(signed, prefix.Length);
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)kp.Private);
        signer.BlockUpdate(signed, 0, signed.Length);

        var ok = HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            Path.Combine(this._folder, HubFolderLimits.StateFileName),
            Convert.ToBase64String(claims),
            Convert.ToBase64String(signer.GenerateSignature()),
            null,
            PersistedHostHubToken,
            HostMachineIdentity.MachineId,
            HostMachineIdentity.LegacyMachineId,
            null,
            DateTimeOffset.UtcNow,
            pubPem,
            out _);
        Assert.That(ok, Is.True);
        _ = this._previousMachine;
    }

    /// <summary>Deletes temporary test folder.</summary>
    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(this._folder))
            {
                Directory.Delete(this._folder, recursive: true);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// <c>/portal/google</c>, <c>/portal/google-ticket</c>, and password/ticket endpoints reject Hub admin relay
    /// assertions (<c>purpose: "admin"</c>), receipts, and Hub tokens cleanly while allowing normal player Google tokens.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task PortalGoogleAndTicketEndpointsRejectAdminRelayAssertionsAndHubTokensAsync()
    {
        var tokenInfoCalls = 0;
        var returnAdminPurposeFromUpstream = false;

        var upstreamHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/tokeninfo")
            {
                tokenInfoCalls++;
                var exp = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds().ToString();
                if (returnAdminPurposeFromUpstream)
                {
                    return JsonResp(HttpStatusCode.OK, new JsonObject
                    {
                        ["aud"] = PlayerGoogleClientId,
                        ["iss"] = "https://accounts.google.com",
                        ["email_verified"] = "true",
                        ["email"] = "admin@gmail.com",
                        ["purpose"] = "admin",
                        ["exp"] = exp,
                    });
                }

                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["aud"] = PlayerGoogleClientId,
                    ["iss"] = "https://accounts.google.com",
                    ["email_verified"] = "true",
                    ["email"] = "player@gmail.com",
                    ["exp"] = exp,
                });
            }

            if (path == "/api/website/settings/public")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["googleClientId"] = PlayerGoogleClientId,
                    ["requireWebsiteLogin"] = false,
                    ["websiteName"] = "TestMU",
                });
            }

            if (path == "/api/accounts/by-email")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject { ["loginName"] = "player1" });
            }

            if (path == "/api/website/login-ticket/verified")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject { ["loginName"] = "player1", ["ticket"] = "player-web-ticket", ["expiresInSeconds"] = 60 });
            }

            if (path == "/api/website/login-ticket")
            {
                _ = await req.Content!.ReadAsStringAsync(ct);
                return JsonResp(HttpStatusCode.Unauthorized, new JsonObject { ["error"] = "login" });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(opts => opts.AddFixedWindowLimiter("per-visitor", lim =>
        {
            lim.PermitLimit = 1000;
            lim.Window = TimeSpan.FromMinutes(1);
        }));
        await using var app = builder.Build();
        app.UseRouting();
        app.UseRateLimiter();

        using var upstreamHttp = new HttpClient(upstreamHandler);
        var portalOptions = new PortalOptions
        {
            ApiBaseUrl = "http://api.test/",
            ApiKeyFile = "api-key.txt",
            GoogleTokenInfoUrl = "http://google.test/tokeninfo",
        };
        Portal.Map(app, new Portal(portalOptions, this._folder, upstreamHttp, NullLogger<Portal>.Instance));
        await app.StartAsync();

        try
        {
            var addr = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var browser = new HttpClient { BaseAddress = new Uri(addr) };
            browser.DefaultRequestHeaders.Add("Origin", addr);
            browser.DefaultRequestHeaders.Add("X-HNMO-Session", "1");

            var relayJwt = CreateBase64UrlJwt(new JsonObject
            {
                ["typ"] = "hnmo-admin-oidc-v1",
                ["purpose"] = "admin",
                ["iss"] = "https://hub.example",
                ["sub"] = "admin-google-1",
                ["email"] = "admin@gmail.com",
                ["emailVerified"] = true,
            });
            var hubHmacAccountToken = Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"accountId\":\"acc_1\",\"authMethods\":[\"google\"]}")).TrimEnd('=') + ".hmacsig";

            // 1. /portal/google & /portal/google-ticket MUST refuse relay assertions and Hub tokens without contacting Google tokeninfo.
            var beforeCalls = tokenInfoCalls;
            Assert.That((await browser.PostAsJsonAsync("/portal/google", new { credential = relayJwt })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await browser.PostAsJsonAsync("/portal/google-ticket", new { credential = relayJwt })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await browser.PostAsJsonAsync("/portal/google", new { credential = PersistedHostHubToken })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await browser.PostAsJsonAsync("/portal/google-ticket", new { credential = hubHmacAccountToken })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(tokenInfoCalls, Is.EqualTo(beforeCalls), "Hub admin credentials must be rejected locally before tokeninfo lookup.");

            // 2. Even if an upstream tokeninfo endpoint echoes purpose="admin", /portal/google & /portal/google-ticket STILL refuse it!
            returnAdminPurposeFromUpstream = true;
            Assert.That((await browser.PostAsJsonAsync("/portal/google", new { credential = "opaque-admin-token" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await browser.PostAsJsonAsync("/portal/google-ticket", new { credential = "opaque-admin-token" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            returnAdminPurposeFromUpstream = false;

            // 3. Password / session / desktop ticket endpoints refuse persisted Hub tokens & relay assertions.
            Assert.That((await browser.PostAsJsonAsync("/portal/session", new { loginName = "player1", password = PersistedHostHubToken })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await browser.PostAsJsonAsync("/portal/login-ticket", new { loginName = "player1", password = PersistedHostHubToken })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await browser.PostAsJsonAsync("/portal/desktop-ticket/redeem", new { loginName = "player1", ticket = relayJwt, serverId = "s1", season = "s6" })).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            // 4. Legitimate player Google ID token still succeeds cleanly!
            var okGoogle = await browser.PostAsJsonAsync("/portal/google", new { credential = "valid-player-google-id-token" });
            Assert.That(okGoogle.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var okTicket = await browser.PostAsJsonAsync("/portal/google-ticket", new { credential = "valid-player-google-id-token" });
            Assert.That(okTicket.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static string CreateBase64UrlJwt(JsonObject claims)
    {
        static string B64Url(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        return $"{B64Url("{\"alg\":\"EdDSA\",\"typ\":\"JWT\"}")}.{B64Url(claims.ToJsonString())}.sig";
    }

    private static HttpResponseMessage JsonResp(HttpStatusCode code, JsonNode node)
        => new(code) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request, cancellationToken);
    }
}
