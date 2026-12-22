// <copyright file="NameRulesPortalTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Failing-first tests for website portal registration name rules (<c>/portal/register</c>).
/// </summary>
[TestFixture]
public class NameRulesPortalTests
{
    /// <summary>
    /// Rejects non-ASCII and symbol account names before calling the API (<c>^[A-Za-z0-9]{3,10}$</c>),
    /// and forwards backend 400 validation errors for reserved names without mentioning symbols.
    /// </summary>
    /// <param name="loginName">Candidate account login name.</param>
    [TestCase("user_1")]
    [TestCase("test!1")]
    [TestCase("foo-bar")]
    [TestCase("ădmin")]
    [TestCase("аdmin")]
    [TestCase("björn")]
    public async Task PortalRegisterRejectsNonAsciiAndSymbolsBeforeBackendAsync(string loginName)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-portal-names-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"{Uri.UriSchemeHttp}{Uri.SchemeDelimiter}127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new RecordingBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = $"{Uri.UriSchemeHttp}{Uri.SchemeDelimiter}api.test/", ApiKeyFile = "key" }, folder, api, NullLogger<Portal>.Instance));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            var response = await client.PostAsJsonAsync("/portal/register", new { loginName, password = "secret1" });
            var body = await response.Content.ReadAsStringAsync();

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), body);
            Assert.That(backend.AccountPostCalls, Is.EqualTo(0), "Invalid/non-ASCII login names must be rejected before calling api/accounts.");
            Assert.That(body, Does.Not.Contain("symbols"));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// Accepts ASCII alphanumeric account names cleanly and forwards reserved-name 400 messages without stale symbol text.
    /// </summary>
    [Test]
    public async Task PortalRegisterAcceptsCleanAsciiAndForwardsReservedErrorAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-portal-names-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"{Uri.UriSchemeHttp}{Uri.SchemeDelimiter}127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new RecordingBackend { RejectNextWith = (HttpStatusCode.BadRequest, """{"error":"That account name is reserved."}""") };
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = $"{Uri.UriSchemeHttp}{Uri.SchemeDelimiter}api.test/", ApiKeyFile = "key" }, folder, api, NullLogger<Portal>.Instance));
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            var reserved = await client.PostAsJsonAsync("/portal/register", new { loginName = "Admin01", password = "secret1" });
            var reservedBody = await reserved.Content.ReadAsStringAsync();
            Assert.That(reserved.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(reservedBody, Does.Contain("reserved"));
            Assert.That(reservedBody, Does.Not.Contain("symbols"));

            backend.RejectNextWith = (HttpStatusCode.Locked, """{"error":"paused","code":"hostSignIn"}""");
            var paused = await client.PostAsJsonAsync("/portal/register", new { loginName = "Player01", password = "secret1" });
            Assert.That(paused.StatusCode, Is.EqualTo(HttpStatusCode.Locked), "new accounts wait for the host's sign-in");
            using (var answer = JsonDocument.Parse(await paused.Content.ReadAsStringAsync()))
            {
                Assert.That(answer.RootElement.GetProperty("error").GetString(), Is.EqualTo(HNMO.Integrity.HostLoginMessages.PausedEn));
                Assert.That(answer.RootElement.GetProperty("errorVi").GetString(), Is.EqualTo(HNMO.Integrity.HostLoginMessages.PausedVi));
            }

            backend.RejectNextWith = null;
            var ok = await client.PostAsJsonAsync("/portal/register", new { loginName = "Player01", password = "secret1" });
            Assert.That(ok.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
            Assert.That(doc.RootElement.GetProperty("created").GetBoolean(), Is.True);
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    private sealed class RecordingBackend : HttpMessageHandler
    {
        public int AccountPostCalls { get; private set; }

        public (HttpStatusCode Status, string Json)? RejectNextWith { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/api/accounts")
            {
                this.AccountPostCalls++;
                if (this.RejectNextWith is { } rejection)
                {
                    return Task.FromResult(new HttpResponseMessage(rejection.Status)
                    {
                        Content = new StringContent(rejection.Json, System.Text.Encoding.UTF8, "application/json"),
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent("""{"loginName":"Player01"}""", System.Text.Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }
}
